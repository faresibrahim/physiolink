using FluentValidation;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Profiles;

namespace PhysioLink.Application.Validators.Profiles
{
    // A temporary PIN, chosen by the owner for a therapist. Only its shape is checked: the
    // therapist has to replace it anyway, and their own one is held to more.
    public class CreateTherapistValidator : AbstractValidator<CreateTherapistDto>
    {
        public CreateTherapistValidator()
        {
            RuleFor(x => x.TemporaryPin).Pin();
        }
    }

    public class ResetPinValidator : AbstractValidator<ResetPinDto>
    {
        public ResetPinValidator()
        {
            RuleFor(x => x.TemporaryPin).Pin();
        }
    }

    internal static class PinRule
    {
        // The message never repeats the PIN.
        public static void Pin<T>(this IRuleBuilder<T, string> rule) =>
            rule.Must(ProfileSecretRules.IsValidPin)
                .WithMessage($"The PIN must be {ProfileSecretRules.PinLength} digits.");
    }
}
