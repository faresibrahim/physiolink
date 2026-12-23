using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.API.Controllers.Admin;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.DTOs.Assignments;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// An admin of clinic A who knows ids from clinic B gets 404 for them and changes
// nothing. Covers the records the clinic query filter doesn't protect by itself:
// exercise assignments (no ClinicId), and ids sent in a request body.
// Runs against a real Postgres (TestDb). Brings its own two clinics and removes
// every row afterwards; needs at least one exercise in the catalogue.
public class CrossClinicWriteTests : IAsyncLifetime
{
    private static readonly DateTime SlotTime = new(2099, 5, 4, 9, 0, 0, DateTimeKind.Utc);

    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();
    private Guid _exercise;
    private Guid _therapistA;
    private Guid _otherTherapistA;
    private Guid _therapistB;
    private Guid _patientA;
    private Guid _patientB;
    private Guid _assignmentA;
    private Guid _assignmentB;
    private Guid _slotA;

    // ── exercise assignments ─────────────────────────────────────────────────

    [Fact]
    public async Task Assignments_OfAnotherClinicsPatient_CannotBeListed()
    {
        await using var db = Context(_clinicA);
        Assert.IsType<NotFoundResult>(await Assignments(db).GetAllByPatient(_patientB));
    }

    [Fact]
    public async Task Assignment_OfAnotherClinic_CannotBeRead()
    {
        await using var db = Context(_clinicA);
        Assert.IsType<NotFoundResult>(await Assignments(db).GetById(_assignmentB));
    }

    [Fact]
    public async Task Assignment_CannotBeCreated_ForAnotherClinicsPatient()
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundResult>(await Assignments(db).Create(_patientB, NewAssignmentRequest()));

        await using var check = Context(_clinicB);
        Assert.Equal(1, await check.ExerciseAssignments.CountAsync(a => a.PatientId == _patientB));
    }

    [Fact]
    public async Task Assignment_OfAnotherClinic_CannotBeUpdated()
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundResult>(await Assignments(db).Update(_assignmentB, UpdateAssignmentRequest()));

        await using var check = Context(_clinicB);
        Assert.Equal(3, (await check.ExerciseAssignments.SingleAsync(a => a.ExerciseAssignmentId == _assignmentB)).Sets);
    }

    [Fact]
    public async Task Assignment_OfAnotherClinic_CannotBeDeleted()
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundResult>(await Assignments(db).Delete(_assignmentB));

        await using var check = Context(_clinicB);
        Assert.True(await check.ExerciseAssignments.AnyAsync(a => a.ExerciseAssignmentId == _assignmentB));
    }

    [Fact]
    public async Task Assignments_OfTheOwnClinic_StillWork()
    {
        await using (var db = Context(_clinicA))
        {
            var controller = Assignments(db);

            var list = Assert.IsType<OkObjectResult>(await controller.GetAllByPatient(_patientA));
            Assert.Single(Assert.IsType<PagedResult<AssignmentDto>>(list.Value).Items);
            Assert.IsType<OkObjectResult>(await controller.GetById(_assignmentA));
            Assert.IsType<CreatedAtActionResult>(await controller.Create(_patientA, NewAssignmentRequest()));
            Assert.IsType<OkObjectResult>(await controller.Update(_assignmentA, UpdateAssignmentRequest()));
        }

        await using (var db = Context(_clinicA))
            Assert.Equal(9, (await db.ExerciseAssignments.SingleAsync(a => a.ExerciseAssignmentId == _assignmentA)).Sets);

        await using (var db = Context(_clinicA))
            Assert.IsType<NoContentResult>(await Assignments(db).Delete(_assignmentA));

        await using var check = Context(_clinicA);
        Assert.False(await check.ExerciseAssignments.AnyAsync(a => a.ExerciseAssignmentId == _assignmentA));
    }

    // ── appointments ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(true)]  // booked into an open slot
    [InlineData(false)] // the older free-time path
    public async Task Appointment_CannotBeCreated_ForAnotherClinicsPatient(bool withSlot)
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundResult>(await Appointments(db).Create(NewAppointmentRequest(_patientB, withSlot)));

        await using var check = Context(_clinicA);
        Assert.False(await check.Appointments.IgnoreQueryFilters().AnyAsync(a => a.PatientId == _patientB));
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.SingleAsync(s => s.Id == _slotA)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Appointment_ForTheOwnClinicsPatient_StillWorks(bool withSlot)
    {
        await using var db = Context(_clinicA);
        Assert.IsType<CreatedAtActionResult>(await Appointments(db).Create(NewAppointmentRequest(_patientA, withSlot)));
    }

    // ── a patient's therapist ────────────────────────────────────────────────

    [Fact]
    public async Task Patient_CannotBeCreated_WithAnotherClinicsTherapist()
    {
        var request = NewPatientRequest(_therapistB);
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundObjectResult>(await Patients(db).Create(request));

        await using var check = Context(_clinicA);
        Assert.False(await check.Users.AnyAsync(u => u.Username == request.Username));
        Assert.False(await check.Patients.AnyAsync(p => p.Username == request.Username));
    }

    [Fact]
    public async Task Patient_CannotBeReassigned_ToAnotherClinicsTherapist()
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<NotFoundObjectResult>(await Patients(db).Update(_patientA, await EditRequestAsync(db, _therapistB)));

        await using var check = Context(_clinicA);
        var patient = await check.Patients.SingleAsync(p => p.PatientId == _patientA);
        Assert.Equal(_therapistA, patient.TherapistId);
        Assert.Equal("Lina", patient.FirstName); // nothing else was saved either
    }

    [Fact]
    public async Task Patient_InTheOwnClinic_CanBeCreatedReassignedAndUnassigned()
    {
        await using (var db = Context(_clinicA))
            Assert.IsType<CreatedAtActionResult>(await Patients(db).Create(NewPatientRequest(_therapistA)));

        await using (var db = Context(_clinicA))
            Assert.IsType<CreatedAtActionResult>(await Patients(db).Create(NewPatientRequest(null)));

        foreach (var therapistId in new Guid?[] { _otherTherapistA, null })
        {
            await using (var db = Context(_clinicA))
                Assert.IsType<OkObjectResult>(await Patients(db).Update(_patientA, await EditRequestAsync(db, therapistId)));

            await using var check = Context(_clinicA);
            Assert.Equal(therapistId, (await check.Patients.SingleAsync(p => p.PatientId == _patientA)).TherapistId);
        }
    }

    // The therapist is only checked when it changes: a patient still pointing at a
    // therapist who was removed can be edited.
    [Fact]
    public async Task Patient_OfARemovedTherapist_CanStillBeEdited()
    {
        await using (var db = Context(_clinicA))
        {
            (await db.Therapists.SingleAsync(t => t.TherapistId == _therapistA)).IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using var edit = Context(_clinicA);
        Assert.IsType<OkObjectResult>(await Patients(edit).Update(_patientA, await EditRequestAsync(edit, _therapistA)));
    }

    // ── fixture ──────────────────────────────────────────────────────────────

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    // Every controller acts as clinic A's admin.
    private static AdminAssignmentsController Assignments(PhysioLinkDbContext db) =>
        new(new AdminAssignmentService(db, new NoopPushSender(), NullLogger<AdminAssignmentService>.Instance));

    private AdminAppointmentsController Appointments(PhysioLinkDbContext db) =>
        new(new AdminAppointmentService(db, new FakeClinicService(_clinicA), new SlotExpiryService(db),
            new NoopPushSender(), NullLogger<AdminAppointmentService>.Instance));

    private AdminPatientsController Patients(PhysioLinkDbContext db) =>
        new(new AdminPatientService(db, new FakeClinicService(_clinicA), new PasswordHasher<ApplicationUser>()),
            null!, null!, null!); // attachments, progress and reminders aren't used here

    private CreateAssignmentDto NewAssignmentRequest() => new()
    {
        TherapistName = "Test", ExerciseId = _exercise, Sets = 2, Reps = 10, DurationMinutes = 5, FrequencyPerWeek = 3
    };

    private static UpdateAssignmentDto UpdateAssignmentRequest() => new()
    {
        TherapistName = "Test", Sets = 9, Reps = 10, DurationMinutes = 5, FrequencyPerWeek = 3, Status = AssignmentStatus.Active
    };

    private CreateAppointmentDto NewAppointmentRequest(Guid patientId, bool withSlot) => new()
    {
        Title = "Follow-up",
        PatientId = patientId,
        TherapistName = "Dana Saleh",
        AppointmentTime = SlotTime,
        SlotId = withSlot ? _slotA : null
    };

    private static CreatePatientDto NewPatientRequest(Guid? therapistId) => new()
    {
        FirstName = "New", LastName = "Patient", Diagnosis = "Test fixture", PhoneNumber = "+970599200009",
        Username = NewUsername(), TherapistId = therapistId
    };

    private async Task<UpdatePatientDto> EditRequestAsync(PhysioLinkDbContext db, Guid? therapistId)
    {
        var patient = await db.Patients.AsNoTracking().SingleAsync(p => p.PatientId == _patientA);
        return new UpdatePatientDto
        {
            FirstName = "Edited", LastName = patient.LastName, Username = patient.Username, Email = patient.Email,
            PhoneNumber = patient.PhoneNumber, Diagnosis = patient.Diagnosis, IsActive = true, TherapistId = therapistId
        };
    }

    private static string NewUsername() => $"crossclinic.{Guid.NewGuid().ToString("N")[..12]}";

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);

        _exercise = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();

        foreach (var (id, name) in new[] { (_clinicA, "Cross-clinic Test A"), (_clinicB, "Cross-clinic Test B") })
            db.Clinics.Add(new Clinic(name, "Addr", "+970599200001", $"{id:N}@example.test", true) { ClinicId = id });

        var therapistA = NewTherapist(_clinicA, "Dana", "Saleh");
        var otherTherapistA = NewTherapist(_clinicA, "Omar", "Nasser");
        var therapistB = NewTherapist(_clinicB, "Other", "Clinic");
        var patientA = AddPatient(db, _clinicA, "Lina", therapistA);
        var patientB = AddPatient(db, _clinicB, "Rami", therapistB);
        var assignmentA = NewAssignment(patientA.PatientId);
        var assignmentB = NewAssignment(patientB.PatientId);
        var slotA = new AppointmentSlot { ClinicId = _clinicA, TherapistId = therapistA.TherapistId, ScheduledAt = SlotTime };

        db.Therapists.AddRange(therapistA, otherTherapistA, therapistB);
        db.ExerciseAssignments.AddRange(assignmentA, assignmentB);
        db.AppointmentSlots.Add(slotA);
        await db.SaveChangesAsync();

        _therapistA = therapistA.TherapistId;
        _otherTherapistA = otherTherapistA.TherapistId;
        _therapistB = therapistB.TherapistId;
        _patientA = patientA.PatientId;
        _patientB = patientB.PatientId;
        _assignmentA = assignmentA.ExerciseAssignmentId;
        _assignmentB = assignmentB.ExerciseAssignmentId;
        _slotA = slotA.Id;
    }

    public async Task DisposeAsync()
    {
        // Raw SQL so soft-deleted rows (hidden by the query filter) go too.
        await using var db = Context(_clinicA);
        var ids = new object[] { _clinicA, _clinicB };
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"ExerciseAssignments\" WHERE \"PatientId\" IN (SELECT \"PatientId\" FROM \"Patients\" WHERE \"ClinicId\" IN ({0}, {1}))", ids);
        foreach (var table in new[] { "Appointments", "AppointmentSlots", "Patients", "Users", "Therapists", "Clinics" })
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\" WHERE \"ClinicId\" IN ({{0}}, {{1}})", ids);
    }

    private static Therapist NewTherapist(Guid clinicId, string firstName, string lastName) =>
        new(clinicId, firstName, lastName, $"{Guid.NewGuid():N}@example.test", "+970599200002", "Test", isActive: true);

    private static Patient AddPatient(PhysioLinkDbContext db, Guid clinicId, string firstName, Therapist therapist)
    {
        var user = new ApplicationUser(firstName, "Patient", null, "not-a-real-hash", "Patient", clinicId) { Username = NewUsername() };
        var patient = new Patient(firstName, "Patient", "+970599200003", user.ApplicationUserId, user.Username, null, "Test fixture")
        {
            ClinicId = clinicId,
            TherapistId = therapist.TherapistId
        };
        db.Users.Add(user);
        db.Patients.Add(patient);
        return patient;
    }

    private ExerciseAssignment NewAssignment(Guid patientId) =>
        new("Test", patientId, _exercise, sets: 3, reps: 10, durationMinutes: 5, frequencyPerWeek: 3, frequencyPerDay: null, DateTime.UtcNow);

    private sealed class NoopPushSender : IPushNotificationSender
    {
        public Task SendAsync(string deviceToken, string title, string body,
            IDictionary<string, string> data, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
