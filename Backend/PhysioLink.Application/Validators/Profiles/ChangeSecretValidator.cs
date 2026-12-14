using FluentValidation;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Profiles;

namespace PhysioLink.Application.Validators.Profiles
{
    // What makes a good PIN or password depends on the profile's role, so the service
    // checks that. The messages never repeat a secret.
    public class ChangeSecretValidator : AbstractValidator<ChangeSecretDto>
    {
        public ChangeSecretValidator()
        {
            RuleFor(x => x.CurrentSecret).NotEmpty().MaximumLength(ProfileSecretRules.OwnerPasswordMaxLength);
            RuleFor(x => x.NewSecret).NotEmpty();
            RuleFor(x => x.RefreshToken).NotEmpty();
        }
    }
}
