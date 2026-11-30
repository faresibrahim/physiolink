using Microsoft.EntityFrameworkCore;
using Npgsql;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Domain.Entities;
using PhysioLink.Application.DTOs.Exercises;
using PhysioLink.Application.Interfaces;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Repositories
{
    public class ExerciseRepository : IExerciseRepository
    {
       private readonly PhysioLinkDbContext _dbContext;
       private readonly TimeProvider _timeProvider;

       // TimeProvider is optional so DI needs no extra registration; tests pass a fixed one.
       public ExerciseRepository(PhysioLinkDbContext dbContext, TimeProvider? timeProvider = null)
        {
            _dbContext = dbContext;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task<PagedResult<AssignedExerciseDto>> GetPatientExercisesAsync(int pageSize, int page, Guid patientId)
        {

            var totalCount = await _dbContext.ExerciseAssignments
            .Where(p => p.PatientId == patientId)
            .CountAsync();

            var items = await _dbContext.ExerciseAssignments.Where(p=>p.PatientId == patientId)
            .Include(p=>p.Exercise)
            .AsNoTracking()
            .Select(ea => new AssignedExerciseDto
            {
                ExerciseName = ea.Exercise.Name,
                ExerciseId = ea.ExerciseId,
                ExerciseAssignmentId = ea.ExerciseAssignmentId,
                Sets = ea.Sets,
                Reps = ea.Reps,
                DurationMinutes = ea.DurationMinutes,
                Description = ea.Exercise.Description,
                DescriptionAr = ea.Exercise.DescriptionAr,
                VideoUrl = ea.Exercise.VideoUrl,
                Difficulty = ea.Exercise.Difficulty,
                Feedback = ea.Feedback,
                CompletedAt = ea.CompletedAt,
                AssignedAt = ea.AssignedAt,

            })
            .Skip((page-1) * pageSize)
            .Take(pageSize).ToListAsync();

            return new PagedResult<AssignedExerciseDto>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalRecordCount = totalCount,
                TotalPages = (int)Math.Ceiling((double)totalCount / pageSize)
            };
        }

        public async Task<bool> SubmitFeedbackAsync(Guid id, SubmitFeedbackDto request, Guid callerPatientId)
        {
            // Scope the lookup to the caller's own assignment: a valid assignment id
            // that belongs to another patient returns null here (treated as not found),
            // so feedback can only be written to the caller's own exercises.
            var assignment = await  _dbContext.ExerciseAssignments
                .FirstOrDefaultAsync(p => p.ExerciseAssignmentId == id && p.PatientId == callerPatientId);
            if (assignment == null)
                return false;

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var day = DateOnly.FromDateTime(ClinicTime.ToLocal(now));

            // The assignment keeps the latest log (admin panel, reminders); the
            // completion row is the per-day history. Rating twice in one clinic
            // day updates that day's row.
            assignment.Feedback = request.Rating;
            assignment.CompletedAt = now;

            var completion = await _dbContext.ExerciseCompletions
                .FirstOrDefaultAsync(c => c.ExerciseAssignmentId == id && c.Day == day);
            if (completion == null)
            {
                _dbContext.ExerciseCompletions.Add(
                    new ExerciseCompletion(id, callerPatientId, day, request.Rating, now));
            }
            else
            {
                completion.Rating = request.Rating;
                completion.CompletedAt = now;
            }

            try
            {
                await _dbContext.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent submit (e.g. a double tap) inserted today's row
                // first. Fold this rating into it rather than failing the request.
                _dbContext.ChangeTracker.Clear();
                await _dbContext.ExerciseCompletions
                    .Where(c => c.ExerciseAssignmentId == id && c.Day == day)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.Rating, request.Rating)
                        .SetProperty(c => c.CompletedAt, now));
                await _dbContext.ExerciseAssignments
                    .Where(a => a.ExerciseAssignmentId == id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(a => a.Feedback, request.Rating)
                        .SetProperty(a => a.CompletedAt, now)
                        .SetProperty(a => a.UpdatedAt, now));
            }
            return true;
        }

        public Task<List<ExerciseCompletionDto>> GetCompletionsAsync(Guid patientId, DateOnly fromDay) =>
            _dbContext.ExerciseCompletions
                .AsNoTracking()
                .Where(c => c.PatientId == patientId && c.Day >= fromDay)
                .OrderBy(c => c.Day).ThenBy(c => c.CompletedAt)
                .Select(c => new ExerciseCompletionDto
                {
                    ExerciseAssignmentId = c.ExerciseAssignmentId,
                    Day = c.Day,
                    Rating = c.Rating,
                    CompletedAt = c.CompletedAt,
                })
                .ToListAsync();

      
    }
}