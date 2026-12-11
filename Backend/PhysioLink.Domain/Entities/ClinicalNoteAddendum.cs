namespace PhysioLink.Domain.Entities
{
    // A correction or addition to a signed clinical note. Append-only: there is no
    // way to edit or delete one. Created only through ClinicalNote.AddAddendum. The
    // base CreatedAt is its timestamp.
    //
    // Sensitive health data: never log Text.
    public class ClinicalNoteAddendum : ClinicScopedEntity
    {
        public const int MaxTextLength = 4000;

        public Guid ClinicalNoteAddendumId { get; private set; }

        public Guid ClinicalNoteId { get; private set; }
        public ClinicalNote? ClinicalNote { get; private set; }

        // Name snapshot, as on ClinicalNote (no Therapist navigation, same reason).
        public Guid TherapistId { get; private set; }
        public string TherapistName { get; private set; } = string.Empty;

        public string Text { get; private set; } = string.Empty;

        // For EF.
        private ClinicalNoteAddendum() { }

        internal ClinicalNoteAddendum(Guid clinicalNoteId, Guid therapistId, string therapistName, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Addendum text is required.", nameof(text));
            if (text.Length > MaxTextLength)
                throw new ArgumentException($"Addendum text must be at most {MaxTextLength} characters.", nameof(text));

            ClinicalNoteAddendumId = Guid.NewGuid();
            ClinicalNoteId = clinicalNoteId;
            TherapistId = therapistId;
            TherapistName = therapistName;
            Text = text;
        }
    }
}
