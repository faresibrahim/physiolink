namespace PhysioLink.Domain.Entities
{
    // A therapist's suggestion for changing a clinical note form, sent from the note
    // editor during the pilot. Read in pgAdmin; there is no screen that lists them.
    // The base CreatedAt is when it was sent (UTC).
    //
    // Therapists may mention a patient in Message: treat it like note content and
    // never log it.
    public class TemplateFeedback : ClinicScopedEntity
    {
        public const int MaxMessageLength = 2000;
        public const int MaxKeyLength = 50;

        public Guid TemplateFeedbackId { get; private set; }

        public string TemplateKey { get; private set; } = string.Empty;
        public int TemplateVersion { get; private set; }

        // The section the suggestion is about; null for the form as a whole.
        public string? SectionKey { get; private set; }

        public string Message { get; private set; } = string.Empty;

        // For EF.
        private TemplateFeedback() { }

        public TemplateFeedback(Guid clinicId, string templateKey, int templateVersion, string? sectionKey, string message)
        {
            if (string.IsNullOrWhiteSpace(templateKey))
                throw new ArgumentException("Template key is required.", nameof(templateKey));
            if (templateVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(templateVersion), "Template version must be at least 1.");
            if (string.IsNullOrWhiteSpace(message))
                throw new ArgumentException("Message is required.", nameof(message));
            if (message.Length > MaxMessageLength)
                throw new ArgumentException($"Message must be at most {MaxMessageLength} characters.", nameof(message));

            TemplateFeedbackId = Guid.NewGuid();
            ClinicId = clinicId;
            TemplateKey = templateKey;
            TemplateVersion = templateVersion;
            SectionKey = string.IsNullOrWhiteSpace(sectionKey) ? null : sectionKey;
            Message = message;
        }
    }
}
