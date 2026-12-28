using System.ComponentModel.DataAnnotations;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels.Shared;

namespace PhysioLink.AdminPanel.ViewModels;

public class PatientListViewModel
{
    public List<PatientResponse> Patients { get; set; } = [];
    public List<TherapistResponse> Therapists { get; set; } = [];
    public int TotalCount { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
    public int PageSize { get; set; }
    public string? SearchQuery { get; set; }
    public Guid? SelectedTherapistId { get; set; }
    public PaginationViewModel Pagination { get; set; } = new();
}

public class PatientDetailViewModel
{
    public PatientDetailResponse Patient { get; set; } = null!;
    public List<TherapistResponse> Therapists { get; set; } = [];
    public List<ExerciseResponse> Exercises { get; set; } = [];
    public List<PatientAttachmentResponse> Attachments { get; set; } = [];

    // "Dec 17, 14:30 · Sara Ahmad · Confirmed": what changing the therapist leaves booked.
    public List<string> UpcomingVisits { get; set; } = [];

    // "Clinical notes" card: first page of notes, and the newest signed SOAP note
    // for the create dialog's "Start from previous note".
    public ClinicalNotesListViewModel ClinicalNotes { get; set; } = new();
    public ClinicalNoteSummaryResponse? LatestSignedSoap { get; set; }
}

public class PatientProgressViewModel
{
    public PatientDetailResponse Patient { get; set; } = null!;
    public PatientProgressResponse Progress { get; set; } = null!;

    public int WeekPercent => Percent(Progress.WeekDone, Progress.WeekDue);

    public static int Percent(int done, int due) =>
        due == 0 ? 0 : (int)Math.Round(100.0 * Math.Min(done, due) / due);

    // Same effort bands as the Feedback column on Patient Detail.
    public static string EffortBand(double rating) =>
        rating <= 3 ? "easy" : rating <= 6 ? "moderate" : "hard";

    public static string EffortLabel(int rating) => rating switch
    {
        1 => "Very Easy", 2 => "Easy", 3 => "Fairly Easy",
        4 => "Somewhat Easy", 5 => "Moderate", 6 => "Somewhat Hard",
        7 => "Fairly Hard", 8 => "Hard", 9 => "Very Hard",
        10 => "Maximum Effort", _ => "Level {0}",
    };
}

public class PatientFormViewModel
{
    [Required(ErrorMessage = "First name is required.")]
    [StringLength(100, ErrorMessage = "First name cannot exceed 100 characters.")]
    public string FirstName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Last name is required.")]
    [StringLength(100, ErrorMessage = "Last name cannot exceed 100 characters.")]
    public string LastName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Username is required.")]
    [StringLength(50, ErrorMessage = "Username cannot exceed 50 characters.")]
    public string Username { get; set; } = string.Empty;

    [StringLength(100, ErrorMessage = "Email cannot exceed 100 characters.")]
    public string? Email { get; set; }

    [Required(ErrorMessage = "Phone number is required.")]
    [StringLength(100, ErrorMessage = "Phone number cannot exceed 100 characters.")]
    public string PhoneNumber { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Address cannot exceed 500 characters.")]
    public string? Address { get; set; }

    [Required(ErrorMessage = "Diagnosis is required.")]
    [StringLength(500, ErrorMessage = "Diagnosis cannot exceed 500 characters.")]
    public string Diagnosis { get; set; } = string.Empty;

    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }

    public Guid? PatientId { get; set; }
    public Guid? TherapistId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsEdit { get; set; }
    public List<TherapistResponse> Therapists { get; set; } = [];
    public List<string> UpcomingVisits { get; set; } = [];
}

public class CreatePatientResultViewModel
{
    public string FullName { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string TemporaryPassword { get; set; } = string.Empty;
}

// The optional date of birth and gender fields, shared by every patient form.
// IdPrefix keeps the element ids apart where a page has two dialogs.
public class PatientDemographicsViewModel
{
    public string IdPrefix { get; set; } = string.Empty;
    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }
}

// The warning under the therapist field when the owner picks another therapist.
public class TherapistChangeViewModel
{
    // The id of the therapist <select> it watches.
    public string SelectId { get; set; } = string.Empty;
    public Guid? CurrentTherapistId { get; set; }
    public List<string> UpcomingVisits { get; set; } = [];
}

// Drives the shared "New Patient" dialog (_CreatePatientModal), so patient
// creation is a dialog everywhere it appears (Patients list, Therapist detail).
public class CreatePatientModalViewModel
{
    public List<TherapistResponse> Therapists { get; set; } = [];
    public Guid? PreselectedTherapistId { get; set; }
}
