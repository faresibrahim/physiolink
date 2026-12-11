using System.Text.Json;
using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.DTOs.ClinicalNotes
{
    // POST /api/v1/admin/patients/{patientId}/clinical-notes
    public class CreateClinicalNoteDto
    {
        public ClinicalNoteType? NoteType { get; set; }
        public Guid TherapistId { get; set; }
        public DateOnly? VisitDate { get; set; }
        public Guid? AppointmentId { get; set; }

        // "Start from previous note": a signed note of the same patient. Only the new
        // template's CopyForward fields are copied.
        public Guid? CopyFromNoteId { get; set; }
    }

    // POST /api/v1/admin/clinical-notes/{id}/sign
    public class SignClinicalNoteDto
    {
        public Guid TherapistId { get; set; }

        // The version the client last saw; signing a stale view is refused.
        public uint? Version { get; set; }
    }

    // POST /api/v1/admin/clinical-notes/{id}/addenda
    public class AddClinicalNoteAddendumDto
    {
        public Guid TherapistId { get; set; }
        public string? Text { get; set; }
    }

    // PUT /api/v1/admin/clinical-notes/{id}: save a draft (manual save or autosave).
    public class SaveClinicalNoteDraftDto
    {
        public Guid TherapistId { get; set; }
        public DateOnly? VisitDate { get; set; }

        // { "fieldKey": value, ... } — validated against the note's own template version.
        public JsonElement Content { get; set; }

        // The version the client last saw. A stale value means another tab saved first.
        public uint? Version { get; set; }
    }

    public class SaveClinicalNoteDraftResultDto
    {
        public uint Version { get; set; }
        public int? PainScore { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    // A row in the patient's notes list. No content.
    // The current clinic's details for the printed note's letterhead.
    public class ClinicLetterheadDto
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;

        // Whether the clinic has set a logo (Settings page); the panel then fetches it.
        public bool HasLogo { get; set; }
    }

    public class ClinicalNoteSummaryDto
    {
        public Guid ClinicalNoteId { get; set; }
        public ClinicalNoteType NoteType { get; set; }
        public DateOnly VisitDate { get; set; }
        public Guid TherapistId { get; set; }
        public required string TherapistName { get; set; }
        public ClinicalNoteStatus Status { get; set; }
        public int? PainScore { get; set; }
        public DateTime? SignedAtUtc { get; set; }
        public int AddendaCount { get; set; }
        public Guid? AppointmentId { get; set; }
    }

    // The full note, for the editor and the signed view.
    public class ClinicalNoteDto
    {
        public Guid ClinicalNoteId { get; set; }
        public Guid PatientId { get; set; }
        public Guid TherapistId { get; set; }
        public required string TherapistName { get; set; }
        public Guid? AppointmentId { get; set; }
        public ClinicalNoteType NoteType { get; set; }
        public required string TemplateKey { get; set; }
        public int TemplateVersion { get; set; }
        public DateOnly VisitDate { get; set; }
        public ClinicalNoteStatus Status { get; set; }
        public JsonElement Content { get; set; }
        public int? PainScore { get; set; }
        public DateTime? SignedAtUtc { get; set; }
        public Guid? SignedByTherapistId { get; set; }
        public string? SignedByTherapistName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public uint Version { get; set; }
        public List<ClinicalNoteAddendumDto> Addenda { get; set; } = [];

        // Who writes on this note now (saves, signs, addenda): its own therapist while
        // active; once they're deactivated or removed, the patient's current assigned
        // therapist. Null when neither is available (assign an active therapist).
        public Guid? ActingTherapistId { get; set; }
        public string? ActingTherapistName { get; set; }
    }

    public class ClinicalNoteAddendumDto
    {
        public Guid ClinicalNoteAddendumId { get; set; }
        public Guid TherapistId { get; set; }
        public required string TherapistName { get; set; }
        public required string Text { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
