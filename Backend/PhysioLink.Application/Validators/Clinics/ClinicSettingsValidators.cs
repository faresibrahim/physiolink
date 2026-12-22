using FluentValidation;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Clinics;

namespace PhysioLink.Application.Validators.Clinics
{
    // Lengths match the Clinics columns (ClinicConfiguration).
    public class UpdateClinicSettingsValidator : AbstractValidator<UpdateClinicSettingsDto>
    {
        public UpdateClinicSettingsValidator()
        {
            RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
            RuleFor(x => x.Address).NotEmpty().MaximumLength(500);
            RuleFor(x => x.PhoneNumber).NotEmpty().MaximumLength(20);
            RuleFor(x => x.Email).NotEmpty().MaximumLength(200).EmailAddress();
        }
    }

    public class UpdateAssistantSettingsValidator : AbstractValidator<UpdateAssistantSettingsDto>
    {
        public UpdateAssistantSettingsValidator()
        {
            RuleFor(x => x.Enabled).NotNull();
        }
    }

    public class UpdateWorkingHoursValidator : AbstractValidator<UpdateWorkingHoursDto>
    {
        public UpdateWorkingHoursValidator()
        {
            RuleFor(x => x.OpenHour)
                .InclusiveBetween(ClinicOperatingHours.MinOpenHour, ClinicOperatingHours.MaxCloseHour - 1);
            RuleFor(x => x.CloseHour)
                .InclusiveBetween(ClinicOperatingHours.MinOpenHour + 1, ClinicOperatingHours.MaxCloseHour);
            RuleFor(x => x.CloseHour)
                .GreaterThan(x => x.OpenHour)
                .WithMessage("The clinic must close after it opens.");
        }
    }

    public class ChangeAdminPasswordValidator: AbstractValidator<ChangeAdminPasswordDto>
    {
        public const int MinLength = 8;

        public ChangeAdminPasswordValidator()
        {
            RuleFor(x => x.CurrentPassword).NotEmpty();
            RuleFor(x => x.NewPassword).NotEmpty().MinimumLength(MinLength).MaximumLength(128);
            RuleFor(x => x.NewPassword)
                .NotEqual(x => x.CurrentPassword)
                .When(x => !string.IsNullOrEmpty(x.CurrentPassword))
                .WithMessage("The new password must be different from the current one.");
        }
    }
}
