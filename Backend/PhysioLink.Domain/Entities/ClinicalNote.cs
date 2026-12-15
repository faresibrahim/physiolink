using PhysioLink.Domain.Enums;
using PhysioLink.Domain.Exceptions;

namespace PhysioLink.Domain.Entities
{
    // A therapist's clinical note for one patient visit: an initial assessment or a
    // daily SOAP note. Content is JSON keyed by the template's field keys; it is
    // validated in the application layer against TemplateKey + TemplateVersion.
    //
    // The status rules live here so no caller can bypass them: drafts can be edited
    // and deleted, signed notes are locked, and corrections are addenda.
    //
    // Sensitive health data: never log Content or addendum text.
    public class ClinicalNote : ClinicScopedEntity, IProfileAttributed
    {
        // The profile that started and last changed the note (see IProfileAttributed).
        // The author is TherapistId; this is who was unlocked at the time.
        public Guid? CreatedByProfileId { get; private set; }
        public Guid? UpdatedByProfileId { get; private set; }

        public Guid ClinicalNoteId { get; private set; }

        public Guid PatientId { get; private set; }
        public Patient? Patient { get; private set; }

        // The author. Can change while the note is a draft. The name is a snapshot
        // (like Appointment.TherapistName) so a later rename or removal of the
        // therapist never rewrites the clinical record. There is deliberately no
        // Therapist navigation: joining the clinic-filtered Therapists table would
        // hide notes whose therapist was soft-deleted.
        public Guid TherapistId { get; private set; }
        public string TherapistName { get; private set; } = string.Empty;

        // Set when the note was started from an appointment. At most one non-deleted
        // note per appointment (filtered unique index).
        public Guid? AppointmentId { get; private set; }
        public Appointment? Appointment { get; private set; }

        public ClinicalNoteType NoteType { get; private set; }

        // The template version the note was written with. Never changes, so the note
        // always renders and validates against the form it was filled in on.
        public string TemplateKey { get; private set; } = string.Empty;
        public int TemplateVersion { get; private set; }

        // Calendar date of the visit in clinic local time (Asia/Hebron).
        public DateOnly VisitDate { get; private set; }

        public ClinicalNoteStatus Status { get; private set; }

        // Raw JSON object, stored as jsonb.
        public string Content { get; private set; } = EmptyContent;

        // Copied from the template's promoted field on every save, for lists and a
        // future pain-over-time chart.
        public int? PainScore { get; private set; }

        public DateTime? SignedAtUtc { get; private set; }
        public Guid? SignedByTherapistId { get; private set; }
        public string? SignedByTherapistName { get; private set; }

        // Mapped to Postgres xmin: changes on every update. A save carrying an old
        // value fails with a concurrency error (e.g. autosave from two tabs).
        public uint Version { get; private set; }

        private readonly List<ClinicalNoteAddendum> _addenda = [];
        public IReadOnlyCollection<ClinicalNoteAddendum> Addenda => _addenda;

        public const string EmptyContent = "{}";

        public bool IsSigned => Status == ClinicalNoteStatus.Signed;

        // For EF.
        private ClinicalNote() { }

        // A new draft. ClinicId is set by the service from the current clinic.
        public ClinicalNote(
            Guid patientId,
            Guid therapistId,
            string therapistName,
            Guid? appointmentId,
            ClinicalNoteType noteType,
            string templateKey,
            int templateVersion,
            DateOnly visitDate,
            string? content = null,
            int? painScore = null)
        {
            if (string.IsNullOrWhiteSpace(templateKey))
                throw new ArgumentException("Template key is required.", nameof(templateKey));
            if (templateVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(templateVersion), "Template version must be 1 or higher.");

            ClinicalNoteId = Guid.NewGuid();
            PatientId = patientId;
            TherapistId = therapistId;
            TherapistName = RequireName(therapistName);
            AppointmentId = appointmentId;
            NoteType = noteType;
            TemplateKey = templateKey;
            TemplateVersion = templateVersion;
            VisitDate = visitDate;
            Content = string.IsNullOrWhiteSpace(content) ? EmptyContent : content;
            PainScore = painScore;
            Status = ClinicalNoteStatus.Draft;
        }

        // Autosave / save draft. Content must already be validated.
        public void UpdateDraft(Guid therapistId, string therapistName, DateOnly visitDate, string content, int? painScore)
        {
            EnsureDraft("edited");

            TherapistId = therapistId;
            TherapistName = RequireName(therapistName);
            VisitDate = visitDate;
            Content = string.IsNullOrWhiteSpace(content) ? EmptyContent : content;
            PainScore = painScore;
        }

        // Locks the note. The signer is an attestation ("I confirm this note is
        // accurate"), not a legal e-signature.
        public void Sign(Guid therapistId, string therapistName, DateTime utcNow)
        {
            EnsureDraft("signed");

            Status = ClinicalNoteStatus.Signed;
            SignedByTherapistId = therapistId;
            SignedByTherapistName = RequireName(therapistName);
            SignedAtUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        }

        // The only way to correct a signed note. Append-only.
        public ClinicalNoteAddendum AddAddendum(Guid therapistId, string therapistName, string text)
        {
            if (!IsSigned)
                throw new ClinicalNoteStateException("Addenda can only be added to a signed note.");

            var addendum = new ClinicalNoteAddendum(ClinicalNoteId, therapistId, RequireName(therapistName), text)
            {
                ClinicId = ClinicId
            };
            _addenda.Add(addendum);
            return addendum;
        }

        // Soft delete. Signed notes are part of the clinical record and stay.
        public void DeleteDraft()
        {
            EnsureDraft("deleted");
            IsDeleted = true;
        }

        public const int MaxTherapistNameLength = 200;

        internal static string RequireName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Therapist name is required.", nameof(name));
            name = name.Trim();
            return name.Length <= MaxTherapistNameLength ? name : name[..MaxTherapistNameLength];
        }

        private void EnsureDraft(string action)
        {
            if (Status != ClinicalNoteStatus.Draft)
                throw new ClinicalNoteStateException($"A signed note cannot be {action}.");
        }
    }
}
