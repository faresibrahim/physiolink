using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.ViewModels;

// The list inside the patient page's "Clinical notes" card. Rendered with the page,
// then re-rendered by ClinicalNoteController.List when the filter or page changes.
public class ClinicalNotesListViewModel
{
    public const int PageSize = 10;

    public Guid PatientId { get; set; }

    // null = all types; otherwise a ClinicalNoteTypes value.
    public string? NoteType { get; set; }

    public int Page { get; set; } = 1;
    public int TotalPages { get; set; }
    public int TotalCount { get; set; }
    public List<ClinicalNoteSummaryResponse> Notes { get; set; } = [];

    // The API call failed: show a retry message instead of "no notes".
    public bool LoadFailed { get; set; }
}

// The "New assessment" / "New SOAP note" dialog on the patient page.
public class CreateClinicalNoteModalViewModel
{
    public Guid PatientId { get; set; }
    public string PatientFirstName { get; set; } = string.Empty;

    // The patient's assigned therapist writes the note; nobody else can be chosen.
    // On the appointment pages these come from NewNoteDefaults instead.
    public Guid? AssignedTherapistId { get; set; }
    public string? AssignedTherapistName { get; set; }
    public bool AssignedTherapistActive { get; set; }

    // Clinic-local today (Asia/Hebron), yyyy-MM-dd.
    public string Today { get; set; } = string.Empty;

    // The newest signed SOAP note, offered as "Start from previous note" when
    // starting a SOAP note. Only SOAP fields are marked copy-forward, so the
    // assessment dialog doesn't offer it.
    public ClinicalNoteSummaryResponse? LatestSignedSoap { get; set; }
}

// Body of POST /ClinicalNote/Create (JSON, from the create dialog).
public class CreateClinicalNoteForm
{
    public Guid PatientId { get; set; }
    public string? NoteType { get; set; }
    public Guid? TherapistId { get; set; }
    public string? VisitDate { get; set; }
    public Guid? CopyFromNoteId { get; set; }

    // Set when the note is written from an appointment (one note per appointment).
    public Guid? AppointmentId { get; set; }
}

// The draft editor: the note rendered with its own template version.
public class ClinicalNoteEditorViewModel
{
    public ClinicalNoteResponse Note { get; set; } = null!;
    public ClinicalNoteTemplateResponse Template { get; set; } = null!;
    public Guid PatientId { get; set; }
    public string PatientName { get; set; } = string.Empty;

    // Side panel.
    public List<AssignmentSummaryResponse> Exercises { get; set; } = [];
    public ClinicalNoteResponse? LastSigned { get; set; }
    public ClinicalNoteTemplateResponse? LastSignedTemplate { get; set; }
}

// Read-only note (signed notes, and the editor's "last signed note" panel).
public class ClinicalNoteDisplayViewModel
{
    public ClinicalNoteResponse Note { get; set; } = null!;
    public ClinicalNoteTemplateResponse Template { get; set; } = null!;
    public Guid PatientId { get; set; }
    public string PatientName { get; set; } = string.Empty;
}

// The signed note page: the note and its addenda. Addenda are written by the
// note's own therapist (Note.TherapistId).
public class ClinicalNoteDetailsViewModel : ClinicalNoteDisplayViewModel
{
}

// The printable report (signed notes and drafts).
public class ClinicalNotePrintViewModel : ClinicalNoteDisplayViewModel
{
    public string PatientPhone { get; set; } = string.Empty;
    public string ClinicName { get; set; } = string.Empty;
    public string ClinicAddress { get; set; } = string.Empty;
    public string ClinicPhone { get; set; } = string.Empty;
    public string ClinicEmail { get; set; } = string.Empty;

    // The clinic's logo (Settings page) as a data: URI, so it prints without a
    // second authenticated request. Null when the clinic has no logo.
    public string? ClinicLogoDataUri { get; set; }
}

// Body of POST /ClinicalNote/AddAddendum/{id}.
public class TemplateFeedbackForm
{
    public string? TemplateKey { get; set; }
    public int? TemplateVersion { get; set; }
    public string? SectionKey { get; set; }
    public string? Message { get; set; }
}

public class AddClinicalNoteAddendumForm
{
    public Guid? TherapistId { get; set; }
    public string? Text { get; set; }
}

// One field of a template, with its stored value, for the editor and display partials.
public class ClinicalNoteFieldViewModel
{
    public required string SectionKey { get; init; }
    public required ClinicalNoteFieldResponse Field { get; init; }

    // The stored value; ValueKind Undefined when the field is empty.
    public System.Text.Json.JsonElement Value { get; init; }

    public string Key => Field.Key;
    public string ErrorKey => $"{SectionKey}.{Field.Key}";
    public string InputId => $"cnf_{Field.Key}";
    public string Label => ClinicalNoteText.Pick(Field.LabelEn, Field.LabelAr);
    public string? Help => ClinicalNoteText.PickOptional(Field.HelpEn, Field.HelpAr);
    public string? Unit => ClinicalNoteText.PickOptional(Field.UnitEn, Field.UnitAr);

    public bool HasValue => !ClinicalNoteText.IsEmpty(Value);
}

// Body of POST /ClinicalNote/Save/{id} (JSON, from the editor).
public class SaveClinicalNoteForm
{
    public Guid? TherapistId { get; set; }
    public string? VisitDate { get; set; }
    public System.Text.Json.JsonElement Content { get; set; }
    public uint? Version { get; set; }
}

// Body of POST /ClinicalNote/Delete/{id}: the draft version the editor last saw.
public class DeleteClinicalNoteForm
{
    public uint? Version { get; set; }
}

// Body of POST /ClinicalNote/Sign/{id}.
public class SignClinicalNoteForm
{
    public Guid? TherapistId { get; set; }
    public uint? Version { get; set; }
}
