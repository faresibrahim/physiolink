using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Who did it: records say which profile made them, filled from the token and never
// from a request.
public class ProfileAttributionTests
{
    private static PhysioLinkDbContext DbAs(SignInFixture clinic, Guid? profileId, Guid? therapistId = null)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinic.ClinicId, therapistId, profileId: profileId));
    }

    // ── the automatic part ───────────────────────────────────────────────────

    [Fact]
    public async Task AnAssignment_RemembersWhoMadeItAndWhoLastChangedIt()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var ada = Guid.NewGuid();
        var ben = Guid.NewGuid();
        Guid assignmentId;

        await using (var db = DbAs(clinic, ada, clinic.Therapist.TherapistId))
        {
            var exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
            var assignment = new ExerciseAssignment("Lina Saleh", clinic.Patient.PatientId, exerciseId, 3, 10, 5, 3, null, DateTime.UtcNow);
            db.ExerciseAssignments.Add(assignment);
            await db.SaveChangesAsync();
            assignmentId = assignment.ExerciseAssignmentId;
        }
        await using (var db = DbAs(clinic, ben))
        {
            var assignment = await db.ExerciseAssignments.SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
            assignment.Sets = 4;
            await db.SaveChangesAsync();
        }

        await using var read = DbAs(clinic, null);
        var stored = await read.ExerciseAssignments.AsNoTracking().SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
        Assert.Equal(ada, stored.CreatedByProfileId);
        Assert.Equal(ben, stored.UpdatedByProfileId);
    }

    [Fact]
    public async Task APatientsChange_LeavesTheStaffNamesAlone()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var ada = Guid.NewGuid();
        Guid assignmentId;

        await using (var db = DbAs(clinic, ada))
        {
            var exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
            var assignment = new ExerciseAssignment("Lina Saleh", clinic.Patient.PatientId, exerciseId, 3, 10, 5, 3, null, DateTime.UtcNow);
            db.ExerciseAssignments.Add(assignment);
            await db.SaveChangesAsync();
            assignmentId = assignment.ExerciseAssignmentId;
        }
        // A patient's token has no profile.
        await using (var db = DbAs(clinic, null))
        {
            var assignment = await db.ExerciseAssignments.SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
            assignment.Feedback = 4;
            await db.SaveChangesAsync();
        }

        await using var read = DbAs(clinic, null);
        var stored = await read.ExerciseAssignments.AsNoTracking().SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
        Assert.Equal(ada, stored.CreatedByProfileId);
        Assert.Equal(ada, stored.UpdatedByProfileId);
        Assert.Equal(4, stored.Feedback);
    }

    [Fact]
    public async Task ANote_RemembersTheProfileThatStartedItAndTheOneThatEditedIt()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var ada = Guid.NewGuid();
        var ben = Guid.NewGuid();
        Guid noteId;

        await using (var db = DbAs(clinic, ada, clinic.Therapist.TherapistId))
        {
            var note = new ClinicalNote(clinic.Patient.PatientId, clinic.Therapist.TherapistId, "Lina Saleh", null,
                ClinicalNoteType.SoapNote, "soap", 1, new DateOnly(2026, 12, 1)) { ClinicId = clinic.ClinicId };
            db.ClinicalNotes.Add(note);
            await db.SaveChangesAsync();
            noteId = note.ClinicalNoteId;
        }
        await using (var db = DbAs(clinic, ben, clinic.Therapist.TherapistId))
        {
            var note = await db.ClinicalNotes.SingleAsync(n => n.ClinicalNoteId == noteId);
            note.UpdateDraft(clinic.Therapist.TherapistId, "Lina Saleh", new DateOnly(2026, 12, 1), "{\"a\":1}", null);
            await db.SaveChangesAsync();
        }

        await using var read = DbAs(clinic, null);
        var stored = await read.ClinicalNotes.AsNoTracking().SingleAsync(n => n.ClinicalNoteId == noteId);
        Assert.Equal(ada, stored.CreatedByProfileId);
        Assert.Equal(ben, stored.UpdatedByProfileId);
    }

    // ── what the admin endpoints record ──────────────────────────────────────

    [Fact]
    public async Task AcceptingAnAppointment_RecordsWhoDidIt()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var appointment = new Appointment
        {
            Status = AppointmentStatus.Requested,
            AppointmentTime = clinic.Slot.ScheduledAt,
            PatientId = clinic.Patient.PatientId,
            TherapistId = clinic.Therapist.TherapistId,
            TherapistName = "Lina Saleh",
            AppointmentSlotId = clinic.Slot.Id,
            ClinicId = clinic.ClinicId
        };
        await using (var db = clinic.Db())
        {
            db.Appointments.Add(appointment);
            await db.SaveChangesAsync();
        }
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        var response = await clinic.Client(session.AccessToken)
            .PutAsync($"api/v1/admin/appointments/{appointment.AppointmentId}/accept", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var read = clinic.Db();
        var stored = await read.Appointments.AsNoTracking().SingleAsync(a => a.AppointmentId == appointment.AppointmentId);
        Assert.Equal(clinic.TherapistProfile.ClinicProfileId, stored.DecidedByProfileId);
        Assert.NotNull(stored.DecidedAtUtc);
    }

    [Fact]
    public async Task MovingAPatient_KeepsARecordOfWhoMovedThemAndBetweenWhom()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var other = new Therapist(clinic.ClinicId, "Omar", "Khalil", $"omar.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(other);
            await db.SaveChangesAsync();
        }
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        var response = await clinic.Client(owner.AccessToken).PutAsJsonAsync(
            $"api/v1/admin/patients/{clinic.Patient.PatientId}",
            new
            {
                firstName = "Sign", lastName = "In", username = clinic.PatientUser.Username,
                phoneNumber = "+970599400002", diagnosis = "Test fixture", isActive = true,
                therapistId = other.TherapistId
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var read = clinic.Db();
        var change = await read.PatientAssignmentHistory.AsNoTracking().SingleAsync(h => h.PatientId == clinic.Patient.PatientId);
        Assert.Equal(clinic.Therapist.TherapistId, change.FromTherapistId);
        Assert.Equal("Lina Saleh", change.FromTherapistName);
        Assert.Equal(other.TherapistId, change.ToTherapistId);
        Assert.Equal("Omar Khalil", change.ToTherapistName);
        Assert.Equal(clinic.Owner.ClinicProfileId, change.ReassignedByProfileId);
    }

    [Fact]
    public async Task SavingAPatientWithoutMovingThem_AddsNothingToTheHistory()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        var response = await clinic.Client(owner.AccessToken).PutAsJsonAsync(
            $"api/v1/admin/patients/{clinic.Patient.PatientId}",
            new
            {
                firstName = "Sign", lastName = "In", username = clinic.PatientUser.Username,
                phoneNumber = "+970599400002", diagnosis = "Changed", isActive = true,
                therapistId = clinic.Therapist.TherapistId
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var read = clinic.Db();
        Assert.Empty(await read.PatientAssignmentHistory.AsNoTracking().ToListAsync());
    }
}
