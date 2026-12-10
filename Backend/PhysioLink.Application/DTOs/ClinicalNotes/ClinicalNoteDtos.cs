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
