namespace PhysioLink.Application.DTOs
{
    // One line of the dashboard's live feed: something a patient just did in the app.
    public class DashboardActivityItemDto
    {
        // Exercise, Request, Reschedule or Cancellation.
        public string Type { get; set; } = string.Empty;
        public Guid PatientId { get; set; }
        public string PatientName { get; set; } = string.Empty;

        // Exercise only.
        public string? ExerciseName { get; set; }
        public int? Rating { get; set; }

        // Appointment types only: the session's time, UTC.
        public DateTime? AppointmentTime { get; set; }

        public DateTime OccurredAt { get; set; }
    }
}
