namespace PhysioLink.AdminPanel.Services;

// Mirrors the API's PatientProgressDto (GET api/v1/admin/patients/{id}/progress).
// ReadFromJsonAsync uses web defaults (camelCase, case-insensitive), so property
// names line up without attributes. Days are clinic-local calendar dates.
public class PatientProgressResponse
{
    public Guid PatientId { get; set; }
    public DateOnly Today { get; set; }
    public DateOnly WeekStart { get; set; }
    public int WeekOffset { get; set; }
    public int OldestWeekOffset { get; set; }
    public int WeekDone { get; set; }
    public int WeekDue { get; set; }
    public int WeekActiveDays { get; set; }
    public double? WeekAverageRating { get; set; }
    public double? PreviousWeekAverageRating { get; set; }
    public int CurrentStreak { get; set; }
    public int LongestStreak { get; set; }
    public int TotalActiveDays { get; set; }
    public DateOnly? LastLoggedOn { get; set; }
    public List<ProgressDayResponse> Days { get; set; } = [];
    public List<ProgressExerciseResponse> Exercises { get; set; } = [];
    public List<ProgressWeekResponse> Weeks { get; set; } = [];
    public List<ProgressLogResponse> RecentLogs { get; set; } = [];
}

public class ProgressDayResponse
{
    public DateOnly Day { get; set; }
    public int Done { get; set; }
    public int Due { get; set; }
    public bool IsToday { get; set; }
    public bool IsFuture { get; set; }
}

public class ProgressExerciseResponse
{
    public Guid ExerciseAssignmentId { get; set; }
    public string ExerciseName { get; set; } = string.Empty;
    public int Sets { get; set; }
    public int Reps { get; set; }
    public int DurationMinutes { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsRemoved { get; set; }
    public int WeekDone { get; set; }
    public int WeekDue { get; set; }
    public List<ProgressCellResponse> Cells { get; set; } = [];
}

public class ProgressCellResponse
{
    public DateOnly Day { get; set; }
    public string State { get; set; } = string.Empty;
    public int? Rating { get; set; }
}

public class ProgressWeekResponse
{
    public DateOnly WeekStart { get; set; }
    public int WeekOffset { get; set; }
    public int Done { get; set; }
    public int Due { get; set; }
}

public class ProgressLogResponse
{
    public string ExerciseName { get; set; } = string.Empty;
    public DateOnly Day { get; set; }
    public int Rating { get; set; }
    public DateTime CompletedAt { get; set; }
}
