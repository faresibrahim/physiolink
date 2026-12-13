using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Exercises;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Repositories;

namespace PhysioLink.Tests;

// Daily exercise log: every feedback submission records one row per assignment
// per clinic day, so the same exercise can be done again tomorrow while
// yesterday's log is kept.
public class ExerciseCompletionTests
{
    // Clinic-local wall-clock time on a plain winter day (clear of DST switches).
    private static DateTime ClinicUtc(int day, int hour) =>
        ClinicTime.ToUtc(new DateTime(2026, 3, day, hour, 0, 0));

    // ---- Service: day window -----------------------------------------------------

    [Theory]
    [InlineData(7, "2026-03-04")]
    [InlineData(1, "2026-03-10")]
    [InlineData(0, "2026-03-10")]      // clamped up to 1
    [InlineData(10_000, "2025-03-10")] // clamped down to 366
    public async Task GetCompletions_Starts_The_Window_On_The_Clinic_Day(int days, string expectedFrom)
    {
        var repo = new RecordingRepository();
        // 23:00 UTC on the 9th is already the 10th in the clinic zone.
        var service = new ExerciseService(repo, new FixedTime(new DateTime(2026, 3, 9, 23, 0, 0, DateTimeKind.Utc)));

        await service.GetCompletionsAsync(Guid.NewGuid(), days);

        Assert.Equal(DateOnly.Parse(expectedFrom), repo.LastFromDay);
    }

    // ---- Repository against the local dev Postgres (see TestDb) -----------------

    [Fact]
    public async Task Submitting_On_Two_Days_Keeps_Both_Logs()
    {
        await using var db = await CompletionDb.OpenAsync();
        var (patientId, assignmentId) = await db.AddAssignmentAsync();

        Assert.True(await db.Repo(ClinicUtc(9, 10)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 2 }, patientId));
        Assert.True(await db.Repo(ClinicUtc(10, 10)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 4 }, patientId));

        var logs = await db.Repo(ClinicUtc(10, 12)).GetCompletionsAsync(patientId, new DateOnly(2026, 3, 1));
        Assert.Equal(new[] { new DateOnly(2026, 3, 9), new DateOnly(2026, 3, 10) }, logs.Select(l => l.Day));
        Assert.Equal(new[] { 2, 4 }, logs.Select(l => l.Rating));

        // The assignment still carries the latest log for the admin panel and reminders.
        var assignment = await db.Context.ExerciseAssignments.AsNoTracking().SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
        Assert.Equal(4, assignment.Feedback);
        Assert.Equal(ClinicUtc(10, 10), assignment.CompletedAt);
    }

    [Fact]
    public async Task Submitting_Twice_On_One_Day_Updates_That_Days_Log()
    {
        await using var db = await CompletionDb.OpenAsync();
        var (patientId, assignmentId) = await db.AddAssignmentAsync();

        await db.Repo(ClinicUtc(10, 8)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 1 }, patientId);
        await db.Repo(ClinicUtc(10, 20)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 5 }, patientId);

        var log = Assert.Single(await db.Repo(ClinicUtc(10, 21)).GetCompletionsAsync(patientId, new DateOnly(2026, 3, 1)));
        Assert.Equal(5, log.Rating);
        Assert.Equal(ClinicUtc(10, 20), log.CompletedAt);
    }

    [Fact]
    public async Task Another_Patients_Assignment_Gets_No_Log()
    {
        await using var db = await CompletionDb.OpenAsync();
        var (ownerId, assignmentId) = await db.AddAssignmentAsync();
        var (attackerId, _) = await db.AddAssignmentAsync();

        Assert.False(await db.Repo(ClinicUtc(10, 10)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 3 }, attackerId));

        Assert.Empty(await db.Repo(ClinicUtc(10, 11)).GetCompletionsAsync(ownerId, new DateOnly(2026, 3, 1)));
        Assert.Empty(await db.Repo(ClinicUtc(10, 11)).GetCompletionsAsync(attackerId, new DateOnly(2026, 3, 1)));
    }

    [Fact]
    public async Task History_Survives_The_Assignment_Being_Removed()
    {
        await using var db = await CompletionDb.OpenAsync();
        var (patientId, assignmentId) = await db.AddAssignmentAsync();
        await db.Repo(ClinicUtc(10, 10)).SubmitFeedbackAsync(assignmentId, new SubmitFeedbackDto { Rating = 3 }, patientId);

        var assignment = await db.Context.ExerciseAssignments.SingleAsync(a => a.ExerciseAssignmentId == assignmentId);
        assignment.IsDeleted = true;
        await db.Context.SaveChangesAsync();

        Assert.Single(await db.Repo(ClinicUtc(10, 11)).GetCompletionsAsync(patientId, new DateOnly(2026, 3, 1)));
    }

    // ---- Helpers -------------------------------------------------------------------

    private sealed class CompletionDb : IAsyncDisposable
    {
        private readonly IDbContextTransaction _transaction;
        private readonly Guid _clinicId = Guid.NewGuid();
        public PhysioLinkDbContext Context { get; }

        private CompletionDb(PhysioLinkDbContext context, IDbContextTransaction transaction)
        {
            Context = context;
            _transaction = transaction;
        }

        public static async Task<CompletionDb> OpenAsync()
        {
            var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
                .UseNpgsql(TestDb.ConnectionString)
                .EnableServiceProviderCaching(false)
                .Options;
            var context = new PhysioLinkDbContext(options, new FakeClinicService(Guid.Empty));
            var transaction = await context.Database.BeginTransactionAsync();
            var db = new CompletionDb(context, transaction);
            // Its own clinic: "the first clinic in the table" can be one that another
            // test class is about to delete.
            context.Clinics.Add(TestClinic.New(db._clinicId, "Completion test"));
            await context.SaveChangesAsync();
            return db;
        }

        public ExerciseRepository Repo(DateTime utcNow)
        {
            Context.ChangeTracker.Clear();
            return new ExerciseRepository(Context, new FixedTime(utcNow));
        }

        public async Task<(Guid PatientId, Guid AssignmentId)> AddAssignmentAsync()
        {
            var exerciseId = await Context.Exercises.IgnoreQueryFilters().Select(e => e.ExerciseId).FirstAsync();
            var suffix = Guid.NewGuid().ToString("N");

            var user = new ApplicationUser("Completion", "Test", null, "not-a-real-hash", "Patient", _clinicId)
            {
                Username = $"cmp-{suffix}",
            };
            var patient = new Patient("Completion", "Test", "0000000000", user.ApplicationUserId, $"cmp-{suffix}", null, "test")
            {
                ClinicId = _clinicId,
            };
            var assignment = new ExerciseAssignment("Test", patient.PatientId, exerciseId, 3, 10, 5, 7, null, DateTime.UtcNow);

            Context.Users.Add(user);
            Context.Patients.Add(patient);
            Context.ExerciseAssignments.Add(assignment);
            await Context.SaveChangesAsync();
            return (patient.PatientId, assignment.ExerciseAssignmentId);
        }

        public async ValueTask DisposeAsync()
        {
            await _transaction.RollbackAsync();
            await _transaction.DisposeAsync();
            await Context.DisposeAsync();
        }
    }

    private sealed class FixedTime : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;
        public FixedTime(DateTime utcNow) => _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class RecordingRepository : IExerciseRepository
    {
        public DateOnly? LastFromDay { get; private set; }

        public Task<PagedResult<AssignedExerciseDto>> GetPatientExercisesAsync(int pageSize, int page, Guid patientId) =>
            Task.FromResult(new PagedResult<AssignedExerciseDto>());

        public Task<bool> SubmitFeedbackAsync(Guid id, SubmitFeedbackDto request, Guid callerPatientId) =>
            Task.FromResult(true);

        public Task<List<ExerciseCompletionDto>> GetCompletionsAsync(Guid patientId, DateOnly fromDay)
        {
            LastFromDay = fromDay;
            return Task.FromResult(new List<ExerciseCompletionDto>());
        }
    }
}
