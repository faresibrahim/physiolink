using FluentValidation;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Assignments;

namespace PhysioLink.Application.Validators.Assignments
{
    // POST admin/patients/{id}/assignments. Sina's propose_assignment runs this same
    // validator, so a card it shows is one the endpoint accepts.
    public class CreateAssignmentValidator : AbstractValidator<CreateAssignmentDto>
    {
        public CreateAssignmentValidator()
        {
            RuleFor(x => x.ExerciseId).NotEmpty();
            RuleFor(x => x.TherapistName).NotEmpty().MaximumLength(AssignmentLimits.MaxTherapistNameLength);
            RuleFor(x => x.Sets).InclusiveBetween(AssignmentLimits.MinSets, AssignmentLimits.MaxSets);
            RuleFor(x => x.Reps).InclusiveBetween(AssignmentLimits.MinReps, AssignmentLimits.MaxReps);
            RuleFor(x => x.DurationMinutes)
                .InclusiveBetween(AssignmentLimits.MinDurationMinutes, AssignmentLimits.MaxDurationMinutes);
            RuleFor(x => x.FrequencyPerWeek).InclusiveBetween(AssignmentLimits.MinPerWeek, AssignmentLimits.MaxPerWeek);
            RuleFor(x => x.FrequencyPerDay!.Value)
                .InclusiveBetween(AssignmentLimits.MinPerDay, AssignmentLimits.MaxPerDay)
                .When(x => x.FrequencyPerDay.HasValue)
                .OverridePropertyName(nameof(CreateAssignmentDto.FrequencyPerDay));
        }
    }

    // PUT admin/assignments/{id}: the same limits as assigning.
    public class UpdateAssignmentValidator : AbstractValidator<UpdateAssignmentDto>
    {
        public UpdateAssignmentValidator()
        {
            RuleFor(x => x.TherapistName).NotEmpty().MaximumLength(AssignmentLimits.MaxTherapistNameLength);
            RuleFor(x => x.Sets).InclusiveBetween(AssignmentLimits.MinSets, AssignmentLimits.MaxSets);
            RuleFor(x => x.Reps).InclusiveBetween(AssignmentLimits.MinReps, AssignmentLimits.MaxReps);
            RuleFor(x => x.DurationMinutes)
                .InclusiveBetween(AssignmentLimits.MinDurationMinutes, AssignmentLimits.MaxDurationMinutes);
            RuleFor(x => x.FrequencyPerWeek).InclusiveBetween(AssignmentLimits.MinPerWeek, AssignmentLimits.MaxPerWeek);
            RuleFor(x => x.FrequencyPerDay!.Value)
                .InclusiveBetween(AssignmentLimits.MinPerDay, AssignmentLimits.MaxPerDay)
                .When(x => x.FrequencyPerDay.HasValue)
                .OverridePropertyName(nameof(UpdateAssignmentDto.FrequencyPerDay));
            RuleFor(x => x.Status).IsInEnum();
        }
    }
}
