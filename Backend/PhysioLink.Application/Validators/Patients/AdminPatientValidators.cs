using FluentValidation;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Patients;

namespace PhysioLink.Application.Validators.Patients
{
    // Only the optional demographics and address. The messages never repeat the value.
    public class CreatePatientValidator : AbstractValidator<CreatePatientDto>
    {
        public CreatePatientValidator()
        {
            RuleFor(x => x.DateOfBirth).Must(BirthDate.IsPlausible).WithMessage(BirthDate.Message);
            RuleFor(x => x.Gender).IsInEnum();
            RuleFor(x => x.Address).MaximumLength(500).WithMessage("Address cannot exceed 500 characters.");
        }
    }

    public class UpdatePatientValidator : AbstractValidator<UpdatePatientDto>
    {
        public UpdatePatientValidator()
        {
            RuleFor(x => x.DateOfBirth).Must(BirthDate.IsPlausible).WithMessage(BirthDate.Message);
            RuleFor(x => x.Gender).IsInEnum();
            RuleFor(x => x.Address).MaximumLength(500).WithMessage("Address cannot exceed 500 characters.");
        }
    }

    internal static class BirthDate
    {
        public const string Message = "Date of birth must be between 1900 and today.";

        public static bool IsPlausible(DateOnly? date) =>
            date is not { } value
            || (value >= new DateOnly(1900, 1, 1) && value <= DateOnly.FromDateTime(ClinicTime.Today));
    }
}
