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

    // Active therapists only: the API refuses inactive ones as authors.
    public List<TherapistResponse> Therapists { get; set; } = [];

    // Preselected: the patient's assigned therapist, when active.
    public Guid? DefaultTherapistId { get; set; }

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
}

// Placeholder page until the editor (task 6) exists.
public class ClinicalNoteEditViewModel
{
    public ClinicalNoteResponse Note { get; set; } = null!;
}
