using PhysioLink.Application.DTOs.ClinicalNotes;

namespace PhysioLink.Application.Interfaces
{
    // Pilot feedback on the clinical note forms, stored for the current clinic.
    public interface ITemplateFeedbackService
    {
        // ValidationFailed (field-keyed) when the template version or section
        // doesn't exist.
        Task<ClinicalNoteResult<TemplateFeedbackDto>> SubmitAsync(
            CreateTemplateFeedbackDto request, CancellationToken ct = default);
    }
}
