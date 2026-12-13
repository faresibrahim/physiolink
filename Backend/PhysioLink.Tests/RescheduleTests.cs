using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Patient rescheduling (POST /patients/me/appointments/{id}/reschedule), how the
// clinic's accept / reject settle it, and patient cancellation (.../{id}/cancel). Runs against the local dev Postgres like the
// other DB tests (needs TEST_DB_PASSWORD and the AddAppointmentRescheduleLink
// migration applied). Each test brings its own clinic, therapist and patient, books
// in 2099, and removes all of it afterwards.
public class RescheduleTests : IAsyncLifetime
{
    private readonly Guid _clinicId = Guid.NewGuid();

    private static readonly DateTime SlotA = new(2099, 3, 1, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SlotB = new(2099, 3, 2, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SlotC = new(2099, 3, 3, 9, 0, 0, DateTimeKind.Utc);

    private Guid _therapistId;
    private Guid _userId;
    private Guid _patientId;

    private PhysioLinkDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(_clinicId));
    }

    private static PatientSlotService PatientService(PhysioLinkDbContext db) =>
        new(db, new SlotExpiryService(db));

    private AdminAppointmentService AdminService(PhysioLinkDbContext db) =>
        new(db, new FakeClinicService(_clinicId), new SlotExpiryService(db),
            new NoopPushSender(), NullLogger<AdminAppointmentService>.Instance);

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();

        var therapist = new Therapist(_clinicId, "Reschedule", "Therapist",
            $"{Guid.NewGuid():N}@example.test", "+970599000001", "Test", isActive: true);
        var user = new ApplicationUser("Reschedule", "Test", $"reschedule.{Guid.NewGuid():N}@example.test",
            "not-a-real-hash", "Patient", _clinicId)
        {
            Username = $"reschedule.{Guid.NewGuid():N}"
        };
        var patient = new Patient("Reschedule", "Test", "+970599000000", user.ApplicationUserId,
            user.Username, user.Email, "Test fixture")
        {
            ClinicId = _clinicId,
            TherapistId = therapist.TherapistId
        };

        db.Clinics.Add(TestClinic.New(_clinicId, "Reschedule test"));
        db.Therapists.Add(therapist);
        db.Users.Add(user);
        db.Patients.Add(patient);
        await db.SaveChangesAsync();

        _therapistId = therapist.TherapistId;
        _userId = user.ApplicationUserId;
        _patientId = patient.PatientId;
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext();
        await TestClinic.RemoveAsync(db, _clinicId);
    }

    [Fact]
    public async Task Confirmed_Appointment_Gets_A_Linked_Request_And_Stays_Booked()
    {
        var (original, _) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);

        await using var db = CreateContext();
        var result = await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB });

        Assert.Equal(RescheduleOutcome.Requested, result.Outcome);
        Assert.Equal(original, result.Appointment!.RescheduleOfAppointmentId);
        Assert.Equal("Requested", result.Appointment.Status);

        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.Confirmed, (await check.Appointments.FindAsync(original))!.Status);
        Assert.Equal(SlotStatus.Requested, (await check.AppointmentSlots.FindAsync(slotB))!.Status);
    }

    [Fact]
    public async Task Second_Reschedule_While_One_Is_Pending_Is_Refused()
    {
        var (original, _) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);
        var slotC = await SeedSlotAsync(SlotC);

        await using (var db = CreateContext())
            await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB });

        await using var again = CreateContext();
        var result = await PatientService(again).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotC });

        Assert.Equal(RescheduleOutcome.NotReschedulable, result.Outcome);
    }

    [Fact]
    public async Task Pending_Request_Is_Moved_In_Place_And_Frees_Its_Old_Slot()
    {
        var (request, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Requested, SlotStatus.Requested);
        var slotB = await SeedSlotAsync(SlotB);

        await using var db = CreateContext();
        var result = await PatientService(db).RescheduleAsync(_userId, request, new RescheduleAppointmentDto { SlotId = slotB });

        Assert.Equal(RescheduleOutcome.Moved, result.Outcome);
        Assert.Equal(request, result.Appointment!.AppointmentId);
        Assert.Equal(SlotB, result.Appointment.ScheduledAt);

        await using var check = CreateContext();
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
        Assert.Equal(SlotStatus.Requested, (await check.AppointmentSlots.FindAsync(slotB))!.Status);
    }

    [Fact]
    public async Task Inside_The_Cutoff_Is_Refused()
    {
        var soon = DateTime.UtcNow.AddHours(6);
        var (original, _) = await SeedAppointmentAsync(soon, AppointmentStatus.Confirmed, slotStatus: null);
        var slotB = await SeedSlotAsync(SlotB);

        await using var db = CreateContext();
        var result = await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB });

        Assert.Equal(RescheduleOutcome.TooLate, result.Outcome);
    }

    [Fact]
    public async Task Taken_Slot_Is_Refused()
    {
        var (original, _) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB, SlotStatus.Booked);

        await using var db = CreateContext();
        var result = await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB });

        Assert.Equal(RescheduleOutcome.SlotUnavailable, result.Outcome);
    }

    [Fact]
    public async Task Another_Patients_Appointment_Reads_As_Not_Found()
    {
        var (original, _) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);

        await using var db = CreateContext();
        var result = await PatientService(db).RescheduleAsync(Guid.NewGuid(), original, new RescheduleAppointmentDto { SlotId = slotB });

        Assert.Equal(RescheduleOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Accepting_The_Request_Retires_The_Original_And_Frees_Its_Slot()
    {
        var (original, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);

        Guid requestId;
        await using (var db = CreateContext())
            requestId = (await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB }))
                .Appointment!.AppointmentId;

        await using (var admin = CreateContext())
            Assert.Equal(AppointmentActionOutcome.Ok, await AdminService(admin).AcceptAsync(requestId));

        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.Rescheduled, (await check.Appointments.FindAsync(original))!.Status);
        Assert.Equal(AppointmentStatus.Confirmed, (await check.Appointments.FindAsync(requestId))!.Status);
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
        Assert.Equal(SlotStatus.Booked, (await check.AppointmentSlots.FindAsync(slotB))!.Status);

        // The replaced appointment no longer shows in the patient's list.
        var mine = await PatientService(check).GetMyAppointmentsAsync(_userId);
        Assert.DoesNotContain(mine, a => a.AppointmentId == original);
        Assert.Contains(mine, a => a.AppointmentId == requestId);
    }

    [Fact]
    public async Task Rejecting_The_Request_Keeps_The_Original_Booked()
    {
        var (original, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);

        Guid requestId;
        await using (var db = CreateContext())
            requestId = (await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB }))
                .Appointment!.AppointmentId;

        await using (var admin = CreateContext())
            Assert.Equal(AppointmentActionOutcome.Ok, await AdminService(admin).RejectAsync(requestId));

        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.Confirmed, (await check.Appointments.FindAsync(original))!.Status);
        Assert.Equal(AppointmentStatus.Rejected, (await check.Appointments.FindAsync(requestId))!.Status);
        Assert.Equal(SlotStatus.Booked, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotB))!.Status);
    }

    [Fact]
    public async Task Cancelling_Frees_The_Slot_And_Shows_As_Cancelled_By_Patient()
    {
        var (id, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);

        await using var db = CreateContext();
        var result = await PatientService(db).CancelAsync(_userId, id);

        Assert.Equal(CancelOutcome.Cancelled, result.Outcome);
        Assert.Equal("CancelledByPatient", result.Appointment!.Status);

        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.CancelledByPatient, (await check.Appointments.FindAsync(id))!.Status);
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
        Assert.Contains(await PatientService(check).GetMyAppointmentsAsync(_userId), a => a.AppointmentId == id);
    }

    [Fact]
    public async Task Cancelling_Also_Drops_The_Pending_Reschedule_Request()
    {
        var (original, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);
        var slotB = await SeedSlotAsync(SlotB);

        Guid requestId;
        await using (var db = CreateContext())
            requestId = (await PatientService(db).RescheduleAsync(_userId, original, new RescheduleAppointmentDto { SlotId = slotB }))
                .Appointment!.AppointmentId;

        await using (var db = CreateContext())
            Assert.Equal(CancelOutcome.Cancelled, (await PatientService(db).CancelAsync(_userId, original)).Outcome);

        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.CancelledByPatient, (await check.Appointments.FindAsync(requestId))!.Status);
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(slotB))!.Status);
    }

    [Fact]
    public async Task Cancelling_Inside_The_Cutoff_Is_Refused()
    {
        var soon = DateTime.UtcNow.AddHours(6);
        var (id, _) = await SeedAppointmentAsync(soon, AppointmentStatus.Confirmed, slotStatus: null);

        await using var db = CreateContext();
        var result = await PatientService(db).CancelAsync(_userId, id);

        Assert.Equal(CancelOutcome.TooLate, result.Outcome);
        await using var check = CreateContext();
        Assert.Equal(AppointmentStatus.Confirmed, (await check.Appointments.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task Only_A_Confirmed_Appointment_Can_Be_Cancelled()
    {
        var (id, slotA) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Requested, SlotStatus.Requested);

        await using var db = CreateContext();
        var result = await PatientService(db).CancelAsync(_userId, id);

        Assert.Equal(CancelOutcome.NotCancellable, result.Outcome);
        await using var check = CreateContext();
        Assert.Equal(SlotStatus.Requested, (await check.AppointmentSlots.FindAsync(slotA))!.Status);
    }

    [Fact]
    public async Task Cancelling_Another_Patients_Appointment_Reads_As_Not_Found()
    {
        var (id, _) = await SeedAppointmentAsync(SlotA, AppointmentStatus.Confirmed, SlotStatus.Booked);

        await using var db = CreateContext();
        var result = await PatientService(db).CancelAsync(Guid.NewGuid(), id);

        Assert.Equal(CancelOutcome.NotFound, result.Outcome);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────

    private async Task<Guid> SeedSlotAsync(DateTime at, SlotStatus status = SlotStatus.Available)
    {
        await using var db = CreateContext();
        var slot = new AppointmentSlot { ClinicId = _clinicId, TherapistId = _therapistId, ScheduledAt = at, Status = status };
        db.AppointmentSlots.Add(slot);
        await db.SaveChangesAsync();
        return slot.Id;
    }

    private async Task<(Guid AppointmentId, Guid? SlotId)> SeedAppointmentAsync(
        DateTime at, AppointmentStatus status, SlotStatus? slotStatus)
    {
        Guid? slotId = slotStatus is { } s ? await SeedSlotAsync(at, s) : null;

        await using var db = CreateContext();
        var appointment = new Appointment
        {
            PatientId = _patientId,
            ClinicId = _clinicId,
            TherapistId = _therapistId,
            TherapistName = "Test Therapist",
            AppointmentSlotId = slotId,
            AppointmentTime = at,
            Title = "Follow-up",
            Status = status
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return (appointment.AppointmentId, slotId);
    }

    private sealed class NoopPushSender : IPushNotificationSender
    {
        public Task SendAsync(string deviceToken, string title, string body,
            IDictionary<string, string> data, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
