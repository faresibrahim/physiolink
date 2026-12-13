using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.Application.Common;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The dashboard charts read ExerciseCompletions, which has no clinic column and no
// query filter. These tests pin that the numbers cover one clinic only, including
// when both clinics share one memory cache (as they do in the running API).
// Runs against the local dev database with its own two clinics, which hold different
// numbers of therapists and exercise logs and are removed afterwards.
public class DashboardInsightsIsolationTests : IAsyncLifetime
{
    private readonly Guid _clinic1Id = Guid.NewGuid();
    private readonly Guid _clinic2Id = Guid.NewGuid();

    private PhysioLinkDbContext FixtureContext() =>
        new(new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options, new FakeClinicService(_clinic1Id));

    public async Task InitializeAsync()
    {
        await using var db = FixtureContext();
        var exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
        db.Clinics.AddRange(
            TestClinic.New(_clinic1Id, "Dashboard test 1"),
            TestClinic.New(_clinic2Id, "Dashboard test 2"));
        AddClinicData(db, _clinic1Id, exerciseId, activeTherapists: 2, loggedDays: 3);
        AddClinicData(db, _clinic2Id, exerciseId, activeTherapists: 1, loggedDays: 1);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = FixtureContext();
        await TestClinic.RemoveAsync(db, _clinic1Id, _clinic2Id);
    }

    // The active therapists, one inactive therapist, and a patient who logged an
    // exercise on each of the last loggedDays days.
    private static void AddClinicData(PhysioLinkDbContext db, Guid clinicId, Guid exerciseId, int activeTherapists, int loggedDays)
    {
        for (var i = 0; i <= activeTherapists; i++)
            db.Therapists.Add(new Therapist(clinicId, "Dashboard", $"Therapist {i}",
                $"{Guid.NewGuid():N}@example.test", "+970599000005", "Test", isActive: i < activeTherapists));

        var user = new ApplicationUser("Dashboard", "Patient", null, "not-a-real-hash", "Patient", clinicId)
        {
            Username = $"dashboard.{Guid.NewGuid():N}"
        };
        var patient = new Patient("Dashboard", "Patient", "+970599000006", user.ApplicationUserId,
            user.Username, null, "Test fixture")
        {
            ClinicId = clinicId
        };
        var assignment = new ExerciseAssignment("Test", patient.PatientId, exerciseId, 3, 10, 5, 7, null, DateTime.UtcNow);
        db.Users.Add(user);
        db.Patients.Add(patient);
        db.ExerciseAssignments.Add(assignment);

        var today = DateOnly.FromDateTime(ClinicTime.Today);
        for (var i = 0; i < loggedDays; i++)
            db.ExerciseCompletions.Add(new ExerciseCompletion(assignment.ExerciseAssignmentId, patient.PatientId,
                today.AddDays(-i), rating: 3, DateTime.UtcNow.AddDays(-i)));
    }

    [Fact]
    public async Task Insights_Cover_Only_The_Current_Clinic()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .Options;
        using var sharedCache = new MemoryCache(new MemoryCacheOptions());

        foreach (var (clinicId, therapistCount, loggedCount) in new[] { (_clinic1Id, 2, 3), (_clinic2Id, 1, 1) })
        {
            var clinic = new FakeClinicService(clinicId);
            await using var db = new PhysioLinkDbContext(options, clinic);
            var service = new AdminDashboardService(db, sharedCache, clinic);
            var insights = await service.GetInsightsAsync();
            var feed = await service.GetActivityAsync();

            // The same numbers worked out from the clinic id alone, without the filters.
            var patientIds = db.Patients.IgnoreQueryFilters()
                .Where(p => p.ClinicId == clinicId && !p.IsDeleted)
                .Select(p => p.PatientId);
            var firstDay = DateOnly.FromDateTime(ClinicTime.Today).AddDays(-13);
            var expectedLogged = await db.ExerciseCompletions
                .CountAsync(c => c.Day >= firstDay && patientIds.Contains(c.PatientId));
            var expectedTherapists = await db.Therapists.IgnoreQueryFilters()
                .Where(t => t.ClinicId == clinicId && !t.IsDeleted && t.IsActive)
                .Select(t => t.TherapistId)
                .ToListAsync();

            // What the fixture put in, so the comparisons below are never 0 against 0.
            Assert.Equal(loggedCount, expectedLogged);
            Assert.Equal(therapistCount, expectedTherapists.Count);

            Assert.Equal(expectedLogged, insights.Activity.Sum(d => d.ExercisesLogged));
            Assert.Equal(expectedTherapists.Order(), insights.Therapists.Select(t => t.TherapistId).Order());
            Assert.True(insights.PatientsExercising <= insights.PatientsWithExercises);
            Assert.Equal(14, insights.Activity.Count);

            var clinicPatientIds = await patientIds.ToListAsync();
            Assert.All(feed, item => Assert.Contains(item.PatientId, clinicPatientIds));
            Assert.Equal(feed.OrderByDescending(i => i.OccurredAt), feed);
            // The newest exercise log always makes the feed unless ten other events are newer.
            if (expectedLogged > 0 && feed.Count < 10)
                Assert.Contains(feed, i => i.Type == "Exercise");
            Assert.Equal(7, insights.Week.Count);
        }
    }
}
