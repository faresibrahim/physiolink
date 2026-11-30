using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Exercises;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Application.Services
{
   
    public class ExerciseService : IExerciseService
    {
         public const int MaxCompletionDays = 366;

         private readonly IExerciseRepository _exerciseRepository;
         private readonly TimeProvider _timeProvider;

         // TimeProvider is optional so DI needs no extra registration (falls back
         // to the system clock); tests pass a fixed one.
         public ExerciseService (IExerciseRepository exerciseRepository, TimeProvider? timeProvider = null)
        {
            _exerciseRepository = exerciseRepository;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }


        public async Task<PagedResult<AssignedExerciseDto>> GetPatientExercisesAsync(Guid patientId, int page, int pageSize)
        {
            return await _exerciseRepository.GetPatientExercisesAsync(pageSize, page,  patientId);
        }

        public async Task<bool> SubmitFeedbackAsync (Guid id, SubmitFeedbackDto level, Guid callerPatientId)
        {
            return await _exerciseRepository.SubmitFeedbackAsync(id, level, callerPatientId);
        }

        public Task<List<ExerciseCompletionDto>> GetCompletionsAsync(Guid patientId, int days)
        {
            days = Math.Clamp(days, 1, MaxCompletionDays);
            var today = DateOnly.FromDateTime(ClinicTime.ToLocal(_timeProvider.GetUtcNow().UtcDateTime));
            return _exerciseRepository.GetCompletionsAsync(patientId, today.AddDays(-(days - 1)));
        }
    }
}