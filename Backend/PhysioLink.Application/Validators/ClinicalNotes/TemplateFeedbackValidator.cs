using FluentValidation;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Validators.ClinicalNotes
{
    // Shape only. Whether the template version and section exist is checked in the
    // service against the template registry.
    public class CreateTemplateFeedbackValidator : AbstractValidator<CreateTemplateFeedbackDto>
    {
        public CreateTemplateFeedbackValidator()
        {
            RuleFor(x => x.TemplateKey)
                .NotEmpty().WithMessage("Template is required.")
                .MaximumLength(TemplateFeedback.MaxKeyLength);

            RuleFor(x => x.TemplateVersion)
                .NotNull().WithMessage("Template version is required.")
                .GreaterThan(0);

            RuleFor(x => x.SectionKey)
                .MaximumLength(TemplateFeedback.MaxKeyLength);

            // The message never appears in an error: it may mention a patient.
            RuleFor(x => x.Message)
                .Must(m => !string.IsNullOrWhiteSpace(m)).WithMessage("Write your suggestion.")
                .Must(m => m == null || m.Trim().Length <= TemplateFeedback.MaxMessageLength)
                .WithMessage($"Must be at most {TemplateFeedback.MaxMessageLength} characters.");
        }
    }
}
