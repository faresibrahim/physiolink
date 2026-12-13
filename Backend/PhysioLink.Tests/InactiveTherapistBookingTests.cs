using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// A therapist switched to inactive in the admin panel (vacation, leave) can't be
// booked by anyone: the patient sees no slots and can't claim one, and the admin's
// New Appointment flow is refused too. Switching them back on reopens booking.
// Runs against the local dev Postgres (TEST_DB_PASSWORD). The fixture brings its
// own clinic, therapist, patient and 2099 slot, and removes them afterwards.
public class InactiveTherapistBookingTests : IAsyncLifetime
{
    private readonly Guid _clinicId = Guid.NewGuid();
    private static readonly DateTime SlotTime = new(2099, 4, 1, 9, 0, 0, DateTimeKind.Utc);

    private Guid _therapistId;
    private Guid _userId;
    private Guid _patientId;
    private Guid _slotId;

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
        var therapist = new Therapist(_clinicId, "Inactive", "Fixture",
            $"inactive.{Guid.NewGuid():N}@example.test", "+970599000001", "Test", isActive: false);
        var user = new ApplicationUser("Inactive", "Patient", $"inactive.{Guid.NewGuid():N}@example.test",
            "not-a-real-hash", "Patient", _clinicId)
        {
            Username = $"inactive.{Guid.NewGuid().ToString("N")[..12]}"
        };
        var patient = new Patient("Inactive", "Patient", "+970599000002", user.ApplicationUserId,
            user.Username, user.Email, "Test fixture")
        {
            ClinicId = _clinicId,
            TherapistId = therapist.TherapistId
        };
        var slot = new AppointmentSlot
        {
            ClinicId = _clinicId,
            TherapistId = therapist.TherapistId,
            ScheduledAt = SlotTime,
            Status = SlotStatus.Available
        };

        db.Clinics.Add(TestClinic.New(_clinicId, "Inactive therapist test"));
        db.Therapists.Add(therapist);
        db.Users.Add(user);
        db.Patients.Add(patient);
        db.AppointmentSlots.Add(slot);
        await db.SaveChangesAsync();

        _therapistId = therapist.TherapistId;
        _userId = user.ApplicationUserId;
        _patientId = patient.PatientId;
        _slotId = slot.Id;
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext();
        await TestClinic.RemoveAsync(db, _clinicId);
    }

    [Fact]
    public async Task Patient_Sees_No_Slots_For_An_Inactive_Therapist()
    {
        await using var db = CreateContext();
        var slots = await PatientService(db).GetMySlotsAsync(_userId, SlotTime.AddDays(-1), SlotTime.AddDays(1));
        Assert.Empty(slots);
    }

    [Fact]
    public async Task Patient_Cannot_Request_A_Slot_With_An_Inactive_Therapist()
    {
        await using var db = CreateContext();
        var result = await PatientService(db).RequestSlotAsync(_userId, new RequestSlotDto { SlotId = _slotId });

        Assert.Null(result.Appointment);

        await using var check = CreateContext();
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(_slotId))!.Status);
    }

    [Fact]
    public async Task Admin_Cannot_Book_An_Inactive_Therapist()
    {
        await using var db = CreateContext();

        var options = await new AdminSlotService(db, new FakeClinicService(_clinicId))
            .GetAvailableSlotsAsync(_therapistId, SlotTime.AddDays(-1), SlotTime.AddDays(1));
        Assert.NotNull(options);
        Assert.Empty(options!);

        await Assert.ThrowsAsync<SlotConflictException>(() => AdminService(db).CreateAsync(new CreateAppointmentDto
        {
            PatientId = _patientId,
            SlotId = _slotId,
            AppointmentTime = SlotTime,
            Title = "Follow-up"
        }));

        await using var check = CreateContext();
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(_slotId))!.Status);
    }

    [Fact]
    public async Task Switching_Back_On_Reopens_Booking()
    {
        await using (var db = CreateContext())
        {
            var therapist = await db.Therapists.FirstAsync(t => t.TherapistId == _therapistId);
            therapist.IsActive = true;
            await db.SaveChangesAsync();
        }

        await using var booking = CreateContext();
        var result = await PatientService(booking).RequestSlotAsync(_userId, new RequestSlotDto { SlotId = _slotId });

        Assert.NotNull(result.Appointment);
    }

    private sealed class NoopPushSender : IPushNotificationSender
    {
        public Task SendAsync(string deviceToken, string title, string body,
            IDictionary<string, string> data, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
