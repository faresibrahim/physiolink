namespace PhysioLink.Application.DTOs.ClinicalNotes
{
    // POST /api/v1/admin/clinical-note-templates/feedback
    public class CreateTemplateFeedbackDto
    {
        public string? TemplateKey { get; set; }
        public int? TemplateVersion { get; set; }

        // Optional: the section the suggestion is about.
        public string? SectionKey { get; set; }

        public string? Message { get; set; }
    }

    // What was stored. Doesn't echo the message back.
    public class TemplateFeedbackDto
    {
        public Guid TemplateFeedbackId { get; set; }
        public string TemplateKey { get; set; } = string.Empty;
        public int TemplateVersion { get; set; }
        public string? SectionKey { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
