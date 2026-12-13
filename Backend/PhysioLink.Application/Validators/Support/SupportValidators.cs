using FluentValidation;
using PhysioLink.Application.DTOs.Support;
using PhysioLink.Application.Profiles;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Validators.Support
{
    public class CreateOwnerValidator : AbstractValidator<CreateOwnerDto>
    {
        public CreateOwnerValidator()
        {
            RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(ClinicProfile.MaxDisplayNameLength);
            RuleFor(x => x.TemporaryPassword).OwnerPassword();
        }
    }

    public class ResetOwnerPasswordValidator : AbstractValidator<ResetOwnerPasswordDto>
    {
        public ResetOwnerPasswordValidator()
        {
            RuleFor(x => x.TemporaryPassword).OwnerPassword();
        }
    }

    internal static class OwnerPasswordRule
    {
        // The message never repeats the password.
        public static void OwnerPassword<T>(this IRuleBuilder<T, string> rule) =>
            rule.Must(ProfileSecretRules.IsValidOwnerPassword)
                .WithMessage($"The password must be {ProfileSecretRules.OwnerPasswordMinLength} to " +
                             $"{ProfileSecretRules.OwnerPasswordMaxLength} characters.");
    }
}
