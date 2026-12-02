using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.Application.Common;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The dashboard charts read ExerciseCompletions, which has no clinic column and no
// query filter. These tests pin that the numbers cover one clinic only, including
// when both clinics share one memory cache (as they do in the running API).
// Read-only against the local dev database.
public class DashboardInsightsIsolationTests
{
    private static readonly Guid Clinic1Id = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Clinic2Id = new("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task Insights_Cover_Only_The_Current_Clinic()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .Options;
        using var sharedCache = new MemoryCache(new MemoryCacheOptions());

        foreach (var clinicId in new[] { Clinic1Id, Clinic2Id })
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
