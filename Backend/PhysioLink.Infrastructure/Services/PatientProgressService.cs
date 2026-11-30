using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Services;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    public class PatientProgressService : IPatientProgressService
    {
        private readonly PhysioLinkDbContext _dbContext;
        private readonly TimeProvider _timeProvider;

        // TimeProvider is optional so DI needs no extra registration; tests pass a fixed one.
        public PatientProgressService(PhysioLinkDbContext dbContext, TimeProvider? timeProvider = null)
        {
            _dbContext = dbContext;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public async Task<PatientAdherenceDto?> GetAsync(Guid patientId, int weekOffset)
        {
            // Patients are clinic-scoped by the global query filter, so this is the
            // clinic isolation check: another clinic's patient is "not found". The
            // queries below can then read the patient's rows without that filter.
            if (!await _dbContext.Patients.AnyAsync(p => p.PatientId == patientId))
                return null;

            var today = DateOnly.FromDateTime(ClinicTime.ToLocal(_timeProvider.GetUtcNow().UtcDateTime));

            // Removed (soft-deleted) assignments are included: they were due on the
            // days before their removal, and their logs are still history.
            var assignmentRows = await _dbContext.ExerciseAssignments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(a => a.PatientId == patientId)
                .Select(a => new
                {
                    a.ExerciseAssignmentId,
                    ExerciseName = a.Exercise.Name,
                    a.Sets,
                    a.Reps,
                    a.DurationMinutes,
                    a.Status,
                    a.AssignedAt,
                    a.IsDeleted,
                    a.UpdatedAt,
                })
                .ToListAsync();

            var assignments = assignmentRows
                .Select(a => new PatientProgressCalculator.AssignmentInput(
                    a.ExerciseAssignmentId,
                    a.ExerciseName,
                    a.Sets,
                    a.Reps,
                    a.DurationMinutes,
                    a.Status.ToString(),
                    ClinicDay(a.AssignedAt),
                    // Soft delete stamps UpdatedAt, so that is when it was removed.
                    a.IsDeleted ? ClinicDay(a.UpdatedAt) : null))
                .ToList();

            var completions = await _dbContext.ExerciseCompletions
                .AsNoTracking()
                .Where(c => c.PatientId == patientId)
                .Select(c => new PatientProgressCalculator.CompletionInput(
                    c.ExerciseAssignmentId, c.Day, c.Rating, c.CompletedAt))
                .ToListAsync();

            return PatientProgressCalculator.Build(patientId, today, weekOffset, assignments, completions);
        }

        private static DateOnly ClinicDay(DateTime utc) => DateOnly.FromDateTime(ClinicTime.ToLocal(utc));
    }
}
