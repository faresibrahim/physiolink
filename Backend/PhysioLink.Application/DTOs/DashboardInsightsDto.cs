namespace PhysioLink.Application.DTOs
{
    // The charts on the admin dashboard. Separate from DashboardDto so the headline
    // numbers never depend on these heavier queries.
    public class DashboardInsightsDto
    {
        // Last 14 clinic days, oldest first, with a zero entry for quiet days.
        public List<DashboardActivityDayDto> Activity { get; set; } = [];

        // Active patients with at least one active exercise, and how many of those
        // logged an exercise in the last 7 days.
        public int PatientsWithExercises { get; set; }
        public int PatientsExercising { get; set; }

        // Average effort rating (1-10) over the last 7 days; null when nothing was logged.
        public double? AverageEffort { get; set; }

        // Today and the 6 clinic days after it.
        public List<DashboardWeekDayDto> Week { get; set; } = [];

        // Active therapists with their workload over the same 7 days.
        public List<DashboardTherapistDto> Therapists { get; set; } = [];
    }

    public class DashboardActivityDayDto
    {
        public DateOnly Day { get; set; }
        public int ExercisesLogged { get; set; }
    }

    public class DashboardWeekDayDto
    {
        public DateOnly Day { get; set; }
        public int Booked { get; set; }
        public int Open { get; set; }
    }

    public class DashboardTherapistDto
    {
        public Guid TherapistId { get; set; }
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string Speciality { get; set; } = string.Empty;
        public int PatientCount { get; set; }
        public int Booked { get; set; }
        public int Open { get; set; }
    }
}
