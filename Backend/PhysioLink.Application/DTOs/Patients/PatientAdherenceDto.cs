namespace PhysioLink.Application.DTOs.Patients
{
    // Everything the admin panel's patient progress page shows, already worked
    // out: one selected week in detail plus a trend of recent weeks. All days are
    // clinic-local calendar days (see ClinicTime).
    public class PatientAdherenceDto
    {
        public Guid PatientId { get; set; }
        public DateOnly Today { get; set; }

        // Monday of the week shown in detail, and its offset from this week
        // (0 = this week, -1 = last week, ...).
        public DateOnly WeekStart { get; set; }
        public int WeekOffset { get; set; }
        public int OldestWeekOffset { get; set; }

        // Selected week totals. "Due" only counts days up to today.
        public int WeekDone { get; set; }
        public int WeekDue { get; set; }
        public int WeekActiveDays { get; set; }
        public double? WeekAverageRating { get; set; }
        public double? PreviousWeekAverageRating { get; set; }

        public int CurrentStreak { get; set; }
        public int LongestStreak { get; set; }
        public int TotalActiveDays { get; set; }
        public DateOnly? LastLoggedOn { get; set; }

        public List<ProgressDayDto> Days { get; set; } = [];
        public List<ProgressExerciseDto> Exercises { get; set; } = [];
        public List<ProgressWeekDto> Weeks { get; set; } = [];
        public List<ProgressLogDto> RecentLogs { get; set; } = [];
    }

    public class ProgressDayDto
    {
        public DateOnly Day { get; set; }
        public int Done { get; set; }
        public int Due { get; set; }
        public bool IsToday { get; set; }
        public bool IsFuture { get; set; }
    }

    public class ProgressExerciseDto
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

        // Seven cells, Monday to Sunday.
        public List<ProgressCellDto> Cells { get; set; } = [];
    }

    public class ProgressCellDto
    {
        public DateOnly Day { get; set; }

        // Done, Missed, Upcoming (due later this week) or NotDue (not assigned,
        // paused, or removed that day).
        public string State { get; set; } = string.Empty;
        public int? Rating { get; set; }
    }

    public class ProgressWeekDto
    {
        public DateOnly WeekStart { get; set; }
        public int WeekOffset { get; set; }
        public int Done { get; set; }
        public int Due { get; set; }
    }

    public class ProgressLogDto
    {
        public string ExerciseName { get; set; } = string.Empty;
        public DateOnly Day { get; set; }
        public int Rating { get; set; }
        public DateTime CompletedAt { get; set; }
    }

    public static class ProgressCellState
    {
        public const string Done = "Done";
        public const string Missed = "Missed";
        public const string Upcoming = "Upcoming";
        public const string NotDue = "NotDue";
    }
}
