using Microsoft.Extensions.Logging;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // Stores a therapist's suggestion about a clinical note form. ClinicId comes from
    // the JWT. The message may mention a patient, so it is never logged.
    public class TemplateFeedbackService : ITemplateFeedbackService
    {
        private readonly PhysioLinkDbContext _db;
        private readonly ICurrentClinicService _currentClinic;
        private readonly IClinicalNoteTemplateRegistry _templates;
        private readonly ILogger<TemplateFeedbackService> _logger;

        public TemplateFeedbackService(
            PhysioLinkDbContext db,
            ICurrentClinicService currentClinic,
            IClinicalNoteTemplateRegistry templates,
            ILogger<TemplateFeedbackService> logger)
        {
            _db = db;
            _currentClinic = currentClinic;
            _templates = templates;
            _logger = logger;
        }

        public async Task<ClinicalNoteResult<TemplateFeedbackDto>> SubmitAsync(
            CreateTemplateFeedbackDto request, CancellationToken ct = default)
        {
            var clinicId = _currentClinic.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            var key = request.TemplateKey?.Trim() ?? string.Empty;
            var version = request.TemplateVersion ?? 0;
            var template = _templates.Get(key, version);
            if (template == null)
                return ClinicalNoteResult<TemplateFeedbackDto>.Invalid("templateKey", "This form doesn't exist.");

            var sectionKey = string.IsNullOrWhiteSpace(request.SectionKey) ? null : request.SectionKey.Trim();
            if (sectionKey != null && template.Sections.All(s => s.Key != sectionKey))
                return ClinicalNoteResult<TemplateFeedbackDto>.Invalid("sectionKey", "This section isn't part of the form.");

            var message = request.Message?.Trim() ?? string.Empty;
            if (message.Length == 0)
                return ClinicalNoteResult<TemplateFeedbackDto>.Invalid("message", "Write your suggestion.");
            if (message.Length > TemplateFeedback.MaxMessageLength)
                return ClinicalNoteResult<TemplateFeedbackDto>.Invalid(
                    "message", $"Must be at most {TemplateFeedback.MaxMessageLength} characters.");

            var feedback = new TemplateFeedback(clinicId, template.Key, template.Version, sectionKey, message);
            _db.TemplateFeedback.Add(feedback);
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Template feedback {TemplateFeedbackId} on {TemplateKey} v{TemplateVersion} section {SectionKey} in clinic {ClinicId}",
                feedback.TemplateFeedbackId, template.Key, template.Version, sectionKey, clinicId);

            return ClinicalNoteResult<TemplateFeedbackDto>.Ok(new TemplateFeedbackDto
            {
                TemplateFeedbackId = feedback.TemplateFeedbackId,
                TemplateKey = feedback.TemplateKey,
                TemplateVersion = feedback.TemplateVersion,
                SectionKey = feedback.SectionKey,
                CreatedAt = feedback.CreatedAt
            });
        }
    }
}
