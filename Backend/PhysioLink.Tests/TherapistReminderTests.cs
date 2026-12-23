using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The "Send reminder" button: one push per patient per clinic day. Who may press it is in
// EndpointAccessTests and TherapistScopingTests.
public class TherapistReminderTests : IAsyncLifetime
{
    private readonly Guid _clinicId = Guid.NewGuid();
    private readonly ExerciseReminderTests.FakePushSender _push = new();

    private static DateTime ClinicUtc(int day, int hour, int minute = 0) =>
        ClinicTime.ToUtc(new DateTime(2026, 3, day, hour, minute, 0));

    public async Task InitializeAsync()
    {
        await using var db = Db();
        db.Clinics.Add(TestClinic.New(_clinicId, "Therapist reminder test"));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Db();
        await TestClinic.RemoveAsync(db, _clinicId);
    }

    [Fact]
    public async Task Sends_Once_A_Day_And_Again_The_Next_Clinic_Day()
    {
        var patient = await AddPatientAsync();

        Assert.Equal(TherapistReminderResult.Sent, await SendAsync(patient, ClinicUtc(10, 9)));
        Assert.Equal(TherapistReminderResult.AlreadySentToday, await SendAsync(patient, ClinicUtc(10, 23, 59)));
        // Just after midnight in the clinic, still the day before in UTC.
        Assert.Equal(TherapistReminderResult.Sent, await SendAsync(patient, ClinicUtc(11, 0, 1)));

        var sends = _push.SendsTo(patient.DeviceToken!);
        Assert.Equal(2, sends.Count);
        Assert.Equal(ReminderMessages.FromTherapist, new ReminderMessage(sends[0].Title, sends[0].Body));
        Assert.Equal("exercise", sends[0].Data["type"]);
    }

    [Fact]
    public async Task Clicks_At_The_Same_Moment_Send_One()
    {
        var patient = await AddPatientAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendAsync(patient, ClinicUtc(10, 9))));

        Assert.Single(results, TherapistReminderResult.Sent);
        Assert.Equal(4, results.Count(r => r == TherapistReminderResult.AlreadySentToday));
        Assert.Single(_push.SendsTo(patient.DeviceToken!));
    }

    [Fact]
    public async Task A_Failed_Send_Does_Not_Use_Up_The_Day()
    {
        var patient = await AddPatientAsync();
        _push.FailFor(patient.DeviceToken!);

        Assert.Equal(TherapistReminderResult.SendFailed, await SendAsync(patient, ClinicUtc(10, 9)));

        Assert.Null((await ReloadAsync(patient)).TherapistReminderSentOn);
    }

    [Fact]
    public async Task The_Patients_Own_Daily_Reminder_Is_Separate()
    {
        var today = new DateOnly(2026, 3, 10);
        var patient = await AddPatientAsync(p => p.LastReminderSentOn = today);

        Assert.Equal(TherapistReminderResult.Sent, await SendAsync(patient, ClinicUtc(10, 19)));

        var saved = await ReloadAsync(patient);
        Assert.Equal((today, today), (saved.LastReminderSentOn, saved.TherapistReminderSentOn));

        var other = await AddPatientAsync();
        await SendAsync(other, ClinicUtc(10, 9));
        Assert.Null((await ReloadAsync(other)).LastReminderSentOn);
    }

    [Fact]
    public async Task Says_Why_When_There_Is_Nothing_To_Send_Or_Nobody_To_Send_It_To()
    {
        var noPhone = await AddPatientAsync(p => p.DeviceToken = null);
        var inactive = await AddPatientAsync(p => p.IsActive = false);
        var paused = await AddPatientAsync(status: AssignmentStatus.Paused);
        var now = ClinicUtc(10, 9);

        Assert.Equal(TherapistReminderResult.NoDevice, await SendAsync(noPhone, now));
        Assert.Equal(TherapistReminderResult.PatientInactive, await SendAsync(inactive, now));
        Assert.Equal(TherapistReminderResult.NoActiveExercises, await SendAsync(paused, now));

        foreach (var patient in new[] { noPhone, inactive, paused })
            Assert.Null((await ReloadAsync(patient)).TherapistReminderSentOn);
        Assert.Empty(_push.SendsTo(inactive.DeviceToken!));
        Assert.Empty(_push.SendsTo(paused.DeviceToken!));
    }

    [Fact]
    public async Task Another_Clinics_Patient_Is_Not_Found()
    {
        var patient = await AddPatientAsync();
        await using var elsewhere = Db(Guid.NewGuid());

        Assert.Equal(TherapistReminderResult.PatientNotFound,
            await Service(elsewhere, ClinicUtc(10, 9)).SendAsync(patient.PatientId));
        Assert.Empty(_push.SendsTo(patient.DeviceToken!));
    }

    // Its own DbContext, as every request has.
    private async Task<TherapistReminderResult> SendAsync(Patient patient, DateTime utcNow)
    {
        await using var db = Db();
        return await Service(db, utcNow).SendAsync(patient.PatientId);
    }

    private TherapistReminderService Service(PhysioLinkDbContext db, DateTime utcNow) =>
        new(db, _push, new FixedTime(utcNow), NullLogger<TherapistReminderService>.Instance);

    private PhysioLinkDbContext Db(Guid? clinicId = null) =>
        new(new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options,
            new FakeClinicService(clinicId ?? _clinicId));

    private async Task<Patient> ReloadAsync(Patient patient)
    {
        await using var db = Db();
        return await db.Patients.AsNoTracking().SingleAsync(p => p.PatientId == patient.PatientId);
    }

    private async Task<Patient> AddPatientAsync(Action<Patient>? configure = null, AssignmentStatus status = AssignmentStatus.Active)
    {
        await using var db = Db();
        var exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
        var suffix = Guid.NewGuid().ToString("N");
        var user = new ApplicationUser("Reminder", "Test", null, "not-a-real-hash", UserRoles.Patient, _clinicId) { Username = $"trem-{suffix}" };
        var patient = new Patient("Reminder", "Test", "0000000000", user.ApplicationUserId, user.Username, null, "test")
        {
            ClinicId = _clinicId,
            DeviceToken = $"test-therapist-reminder-{suffix}"
        };
        configure?.Invoke(patient);

        db.Users.Add(user);
        db.Patients.Add(patient);
        db.ExerciseAssignments.Add(
            new ExerciseAssignment("Test", patient.PatientId, exerciseId, 3, 10, 5, 3, null, DateTime.UtcNow) { Status = status });
        await db.SaveChangesAsync();
        return patient;
    }

    private sealed class FixedTime(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }
}
