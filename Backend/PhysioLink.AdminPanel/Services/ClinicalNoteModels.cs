using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// Clinical notes (initial assessments and SOAP notes). Plain strings for the API's
// enums (NoteType: "InitialAssessment" | "SoapNote"; Status: "Draft" | "Signed").
// Note content is clinical data: never log it or put it in TempData.

public static class ClinicalNoteTypes
{
    public const string InitialAssessment = "InitialAssessment";
    public const string SoapNote = "SoapNote";

    public static bool IsKnown(string? type) => type is InitialAssessment or SoapNote;
}

public static class ClinicalNoteStatuses
{
    public const string Draft = "Draft";
    public const string Signed = "Signed";
}

// What a clinical-notes API call returned. Keeps the status code and the
// ProblemDetails body, because 400 (field errors) and 409 (locked / stale /
// duplicate) each need a different answer in the panel.
public class ClinicalNoteApiResult<T>
{
    public int StatusCode { get; init; }
    public T? Value { get; init; }
    public ClinicalNoteProblem? Problem { get; init; }

    public bool Succeeded => StatusCode is >= 200 and < 300;
    public bool IsNotFound => StatusCode == 404;
    public bool IsValidationError => StatusCode == 400;
    public bool IsConflict => StatusCode == 409;
}

public class ClinicalNoteProblem
{
    public string? Title { get; init; }

    // 409s: "note_locked", "version_conflict", "appointment_has_note", "note_not_signed".
    public string? Code { get; init; }

    // 409 appointment_has_note: the note the appointment already has.
    public Guid? NoteId { get; init; }

    // 400s: field-keyed messages ("subjective.pain_today", "therapistId", ...).
    public Dictionary<string, string[]> Errors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

// ── Responses ────────────────────────────────────────────────────────────────

public class ClinicalNoteSummaryResponse
{
    [JsonPropertyName("clinicalNoteId")] public Guid ClinicalNoteId { get; set; }
    [JsonPropertyName("noteType")] public string NoteType { get; set; } = string.Empty;
    [JsonPropertyName("visitDate")] public DateOnly VisitDate { get; set; }
    [JsonPropertyName("therapistId")] public Guid TherapistId { get; set; }
    [JsonPropertyName("therapistName")] public string TherapistName { get; set; } = string.Empty;
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("painScore")] public int? PainScore { get; set; }
    [JsonPropertyName("signedAtUtc")] public DateTime? SignedAtUtc { get; set; }
    [JsonPropertyName("addendaCount")] public int AddendaCount { get; set; }
    [JsonPropertyName("appointmentId")] public Guid? AppointmentId { get; set; }
}

public class ClinicalNoteResponse
{
    [JsonPropertyName("clinicalNoteId")] public Guid ClinicalNoteId { get; set; }
    [JsonPropertyName("patientId")] public Guid PatientId { get; set; }
    [JsonPropertyName("therapistId")] public Guid TherapistId { get; set; }
    [JsonPropertyName("therapistName")] public string TherapistName { get; set; } = string.Empty;
    [JsonPropertyName("appointmentId")] public Guid? AppointmentId { get; set; }
    [JsonPropertyName("noteType")] public string NoteType { get; set; } = string.Empty;
    [JsonPropertyName("templateKey")] public string TemplateKey { get; set; } = string.Empty;
    [JsonPropertyName("templateVersion")] public int TemplateVersion { get; set; }
    [JsonPropertyName("visitDate")] public DateOnly VisitDate { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = string.Empty;
    [JsonPropertyName("content")] public JsonElement Content { get; set; }
    [JsonPropertyName("painScore")] public int? PainScore { get; set; }
    [JsonPropertyName("signedAtUtc")] public DateTime? SignedAtUtc { get; set; }
    [JsonPropertyName("signedByTherapistId")] public Guid? SignedByTherapistId { get; set; }
    [JsonPropertyName("signedByTherapistName")] public string? SignedByTherapistName { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; }
    [JsonPropertyName("version")] public uint Version { get; set; }
    [JsonPropertyName("addenda")] public List<ClinicalNoteAddendumResponse> Addenda { get; set; } = [];
    // Who writes on the note now: its therapist while active, else the patient's
    // current therapist; null when nobody can (assign an active therapist).
    [JsonPropertyName("actingTherapistId")] public Guid? ActingTherapistId { get; set; }
    [JsonPropertyName("actingTherapistName")] public string? ActingTherapistName { get; set; }

    public bool IsSigned => Status == ClinicalNoteStatuses.Signed;
}

public class ClinicalNoteAddendumResponse
{
    [JsonPropertyName("clinicalNoteAddendumId")] public Guid ClinicalNoteAddendumId { get; set; }
    [JsonPropertyName("therapistId")] public Guid TherapistId { get; set; }
    [JsonPropertyName("therapistName")] public string TherapistName { get; set; } = string.Empty;
    [JsonPropertyName("text")] public string Text { get; set; } = string.Empty;
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }
}

public class ClinicLetterheadResponse
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("address")] public string Address { get; set; } = string.Empty;
    [JsonPropertyName("phoneNumber")] public string PhoneNumber { get; set; } = string.Empty;
    [JsonPropertyName("email")] public string Email { get; set; } = string.Empty;
    [JsonPropertyName("hasLogo")] public bool HasLogo { get; set; }
}

public class SaveClinicalNoteDraftResponse
{
    [JsonPropertyName("version")] public uint Version { get; set; }
    [JsonPropertyName("painScore")] public int? PainScore { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; }
}

// ── Templates (the forms the editor renders) ─────────────────────────────────

public class ClinicalNoteTemplateResponse
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("noteType")] public string NoteType { get; set; } = string.Empty;
    [JsonPropertyName("titleEn")] public string TitleEn { get; set; } = string.Empty;
    [JsonPropertyName("titleAr")] public string TitleAr { get; set; } = string.Empty;
    [JsonPropertyName("sections")] public List<ClinicalNoteSectionResponse> Sections { get; set; } = [];
}

public class ClinicalNoteSectionResponse
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("titleEn")] public string TitleEn { get; set; } = string.Empty;
    [JsonPropertyName("titleAr")] public string TitleAr { get; set; } = string.Empty;
    [JsonPropertyName("fields")] public List<ClinicalNoteFieldResponse> Fields { get; set; } = [];
}

public class ClinicalNoteFieldResponse
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("labelEn")] public string LabelEn { get; set; } = string.Empty;
    [JsonPropertyName("labelAr")] public string LabelAr { get; set; } = string.Empty;
    [JsonPropertyName("helpEn")] public string? HelpEn { get; set; }
    [JsonPropertyName("helpAr")] public string? HelpAr { get; set; }
    [JsonPropertyName("requiredToSign")] public bool RequiredToSign { get; set; }
    [JsonPropertyName("copyForward")] public bool CopyForward { get; set; }
    [JsonPropertyName("options")] public List<ClinicalNoteFieldOptionResponse>? Options { get; set; }
    [JsonPropertyName("min")] public decimal? Min { get; set; }
    [JsonPropertyName("max")] public decimal? Max { get; set; }
    [JsonPropertyName("unitEn")] public string? UnitEn { get; set; }
    [JsonPropertyName("unitAr")] public string? UnitAr { get; set; }
    [JsonPropertyName("maxLength")] public int? MaxLength { get; set; }
    [JsonPropertyName("columns")] public List<ClinicalNoteTableColumnResponse>? Columns { get; set; }
}

public class ClinicalNoteFieldOptionResponse
{
    [JsonPropertyName("value")] public string Value { get; set; } = string.Empty;
    [JsonPropertyName("labelEn")] public string LabelEn { get; set; } = string.Empty;
    [JsonPropertyName("labelAr")] public string LabelAr { get; set; } = string.Empty;
}

public class ClinicalNoteTableColumnResponse
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("labelEn")] public string LabelEn { get; set; } = string.Empty;
    [JsonPropertyName("labelAr")] public string LabelAr { get; set; } = string.Empty;
    [JsonPropertyName("options")] public List<ClinicalNoteFieldOptionResponse>? Options { get; set; }
    [JsonPropertyName("min")] public decimal? Min { get; set; }
    [JsonPropertyName("max")] public decimal? Max { get; set; }
    [JsonPropertyName("unitEn")] public string? UnitEn { get; set; }
    [JsonPropertyName("unitAr")] public string? UnitAr { get; set; }
    [JsonPropertyName("maxLength")] public int? MaxLength { get; set; }
}

// ── Requests (no attributes needed: the API binds case-insensitively) ────────

public class CreateClinicalNoteRequest
{
    public required string NoteType { get; set; }
    public Guid TherapistId { get; set; }
    public DateOnly VisitDate { get; set; }
    public Guid? AppointmentId { get; set; }
    public Guid? CopyFromNoteId { get; set; }
}

public class SaveClinicalNoteDraftRequest
{
    public Guid TherapistId { get; set; }
    public DateOnly VisitDate { get; set; }
    public JsonElement Content { get; set; }
    public uint Version { get; set; }
}

public class SignClinicalNoteRequest
{
    public Guid TherapistId { get; set; }
    public uint Version { get; set; }
}

public class TemplateFeedbackRequest
{
    [JsonPropertyName("templateKey")] public required string TemplateKey { get; set; }
    [JsonPropertyName("templateVersion")] public int TemplateVersion { get; set; }
    [JsonPropertyName("sectionKey")] public string? SectionKey { get; set; }
    [JsonPropertyName("message")] public required string Message { get; set; }
}

public class TemplateFeedbackResponse
{
    [JsonPropertyName("templateFeedbackId")] public Guid TemplateFeedbackId { get; set; }
}

public class AddClinicalNoteAddendumRequest
{
    public Guid TherapistId { get; set; }
    public required string Text { get; set; }
}
