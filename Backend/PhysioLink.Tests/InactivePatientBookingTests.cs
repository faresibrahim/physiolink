using Microsoft.AspNetCore.Identity;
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

// A patient switched to inactive in the admin panel is paused: no slots, no new
// booking from the app or the panel, while the record and login stay. Switching
// them back on reopens booking. Runs against the local dev Postgres
// (TEST_DB_PASSWORD). The fixture brings its own clinic-1 therapist, patient and
// 2099 slot, and removes them afterwards.
public class InactivePatientBookingTests : IAsyncLifetime
{
    private static readonly Guid Clinic1Id = new("11111111-1111-1111-1111-111111111111");
    private const string TestPrefix = "inactive.patient.test.";
    private static readonly DateTime SlotTime = new(2099, 5, 1, 9, 0, 0, DateTimeKind.Utc);

    private Guid _therapistId;
    private Guid _userId;
    private Guid _patientId;
    private Guid _slotId;

    private static PhysioLinkDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(Clinic1Id));
    }

    private static PatientSlotService PatientService(PhysioLinkDbContext db) =>
        new(db, new SlotExpiryService(db));

    private static AdminAppointmentService AdminService(PhysioLinkDbContext db) =>
        new(db, new FakeClinicService(Clinic1Id), new SlotExpiryService(db),
            new NoopPushSender(), NullLogger<AdminAppointmentService>.Instance);

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await CleanupAsync(db); // leftovers from an aborted run

        var therapist = new Therapist(Clinic1Id, "Inactive", "Fixture",
            $"{TestPrefix}{Guid.NewGuid():N}@example.test", "+970599000001", "Test", isActive: true);
        var user = new ApplicationUser("Inactive", "Patient", $"{TestPrefix}{Guid.NewGuid():N}@example.test",
            "not-a-real-hash", "Patient", Clinic1Id)
        {
            Username = $"{TestPrefix}{Guid.NewGuid().ToString("N")[..12]}"
        };
        var patient = new Patient("Inactive", "Patient", "+970599000002", user.ApplicationUserId,
            user.Username, user.Email, "Test fixture")
        {
            ClinicId = Clinic1Id,
            TherapistId = therapist.TherapistId,
            IsActive = false
        };
        var slot = new AppointmentSlot
        {
            ClinicId = Clinic1Id,
            TherapistId = therapist.TherapistId,
            ScheduledAt = SlotTime,
            Status = SlotStatus.Available
        };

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
        await CleanupAsync(db);
    }

    private static AdminPatientService PatientAdmin(PhysioLinkDbContext db) =>
        new(db, new FakeClinicService(Clinic1Id), new PasswordHasher<ApplicationUser>());

    [Fact]
    public async Task Inactive_Patient_Sees_No_Slots()
    {
        await using var db = CreateContext();
        var slots = await PatientService(db).GetMySlotsAsync(_userId, SlotTime.AddDays(-1), SlotTime.AddDays(1));
        Assert.Empty(slots);
    }

    [Fact]
    public async Task Inactive_Patient_Cannot_Request_A_Slot()
    {
        await using var db = CreateContext();
        var result = await PatientService(db).RequestSlotAsync(_userId, new RequestSlotDto { SlotId = _slotId });

        Assert.Null(result.Appointment);

        await using var check = CreateContext();
        Assert.Equal(SlotStatus.Available, (await check.AppointmentSlots.FindAsync(_slotId))!.Status);
    }

    [Fact]
    public async Task Admin_Cannot_Book_An_Inactive_Patient()
    {
        await using var db = CreateContext();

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
    public async Task Switching_Back_On_Keeps_The_Record_And_Reopens_Booking()
    {
        await using (var db = CreateContext())
            Assert.True(await PatientAdmin(db).SetActiveAsync(_patientId, true));

        await using var check = CreateContext();
        var patient = (await check.Patients.FindAsync(_patientId))!;
        Assert.True(patient.IsActive);
        Assert.Equal(_therapistId, patient.TherapistId);
        Assert.Equal("Test fixture", patient.Diagnosis);

        await using var booking = CreateContext();
        var result = await PatientService(booking).RequestSlotAsync(_userId, new RequestSlotDto { SlotId = _slotId });

        Assert.NotNull(result.Appointment);
    }

    private static async Task CleanupAsync(PhysioLinkDbContext db)
    {
        var therapistIds = await db.Therapists.IgnoreQueryFilters()
            .Where(t => t.Email.StartsWith(TestPrefix))
            .Select(t => t.TherapistId)
            .ToListAsync();
        var patients = await db.Patients.IgnoreQueryFilters()
            .Where(p => p.Username.StartsWith(TestPrefix))
            .ToListAsync();
        var patientIds = patients.Select(p => p.PatientId).ToList();

        var appointments = await db.Appointments.IgnoreQueryFilters()
            .Where(a => therapistIds.Contains(a.TherapistId) || patientIds.Contains(a.PatientId))
            .ToListAsync();
        foreach (var a in appointments) a.RescheduleOfAppointmentId = null;
        await db.SaveChangesAsync();
        db.Appointments.RemoveRange(appointments);
        await db.SaveChangesAsync();

        db.AppointmentSlots.RemoveRange(await db.AppointmentSlots.IgnoreQueryFilters()
            .Where(s => therapistIds.Contains(s.TherapistId)).ToListAsync());
        db.Patients.RemoveRange(patients);
        await db.SaveChangesAsync();

        db.Users.RemoveRange(await db.Users.IgnoreQueryFilters()
            .Where(u => u.Username != null && u.Username.StartsWith(TestPrefix)).ToListAsync());
        db.Therapists.RemoveRange(await db.Therapists.IgnoreQueryFilters()
            .Where(t => therapistIds.Contains(t.TherapistId)).ToListAsync());
        await db.SaveChangesAsync();
    }

    private sealed class NoopPushSender : IPushNotificationSender
    {
        public Task SendAsync(string deviceToken, string title, string body,
            IDictionary<string, string> data, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
