using FluentValidation;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Profiles;

namespace PhysioLink.Application.Validators.Profiles
{
    public class UnlockProfileValidator : AbstractValidator<UnlockProfileDto>
    {
        public UnlockProfileValidator()
        {
            // The message never repeats the secret.
            RuleFor(x => x.Secret).NotEmpty().MaximumLength(ProfileSecretRules.OwnerPasswordMaxLength);
        }
    }
}
