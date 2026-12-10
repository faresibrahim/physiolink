using FluentValidation;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Application.Validators.ClinicalNotes
{
    // Shared rule: a visit can be today in the clinic or earlier. One day of slack
    // covers a browser in a different time zone around midnight.
    internal static class VisitDateRules
    {
        public static readonly DateOnly Earliest = new(2000, 1, 1);

        public static bool NotTooFarAhead(DateOnly? date) =>
            date is not { } d || d <= DateOnly.FromDateTime(ClinicTime.Today).AddDays(1);

        public static bool NotTooOld(DateOnly? date) =>
            date is not { } d || d >= Earliest;
    }

    public class CreateClinicalNoteValidator : AbstractValidator<CreateClinicalNoteDto>
    {
        public CreateClinicalNoteValidator()
        {
            RuleFor(x => x.NoteType)
                .NotNull().WithMessage("Choose a note type.")
                .IsInEnum();

            RuleFor(x => x.TherapistId)
                .NotEmpty().WithMessage("Choose a therapist.");

            RuleFor(x => x.VisitDate)
                .NotNull().WithMessage("Visit date is required.")
                .Must(VisitDateRules.NotTooFarAhead).WithMessage("Visit date can't be in the future.")
                .Must(VisitDateRules.NotTooOld).WithMessage("Visit date is too far in the past.");

            RuleFor(x => x.AppointmentId)
                .NotEqual(Guid.Empty).When(x => x.AppointmentId.HasValue);

            RuleFor(x => x.CopyFromNoteId)
                .NotEqual(Guid.Empty).When(x => x.CopyFromNoteId.HasValue);
        }
    }

    public class SignClinicalNoteValidator : AbstractValidator<SignClinicalNoteDto>
    {
        public SignClinicalNoteValidator()
        {
            RuleFor(x => x.TherapistId)
                .NotEmpty().WithMessage("Choose the therapist who signs the note.");

            RuleFor(x => x.Version)
                .NotNull().WithMessage("Version is required.");
        }
    }

    public class AddClinicalNoteAddendumValidator : AbstractValidator<AddClinicalNoteAddendumDto>
    {
        public AddClinicalNoteAddendumValidator()
        {
            RuleFor(x => x.TherapistId)
                .NotEmpty().WithMessage("Choose a therapist.");

            // The message never echoes the text: it's clinical content.
            RuleFor(x => x.Text)
                .NotEmpty().WithMessage("Addendum text is required.")
                .MaximumLength(ClinicalNoteAddendum.MaxTextLength)
                .WithMessage($"Addendum text must be at most {ClinicalNoteAddendum.MaxTextLength} characters.");
        }
    }

    public class SaveClinicalNoteDraftValidator : AbstractValidator<SaveClinicalNoteDraftDto>
    {
        public SaveClinicalNoteDraftValidator()
        {
            RuleFor(x => x.TherapistId)
                .NotEmpty().WithMessage("Choose a therapist.");

            RuleFor(x => x.VisitDate)
                .NotNull().WithMessage("Visit date is required.")
                .Must(VisitDateRules.NotTooFarAhead).WithMessage("Visit date can't be in the future.")
                .Must(VisitDateRules.NotTooOld).WithMessage("Visit date is too far in the past.");

            RuleFor(x => x.Version)
                .NotNull().WithMessage("Version is required.");

            // Field-level content checks need the note's template, so they run in the
            // service. Here we only make sure something object-shaped was sent.
            RuleFor(x => x.Content.ValueKind)
                .Equal(System.Text.Json.JsonValueKind.Object)
                .OverridePropertyName("content")
                .WithMessage("Content must be a JSON object.");
        }
    }
}
