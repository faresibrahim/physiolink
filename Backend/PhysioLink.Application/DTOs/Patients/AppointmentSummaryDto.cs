using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.DTOs.Patients
{
    public class AppointmentSummaryDto
    {
        public Guid AppointmentId { get; set; }
        public required string Title { get; set; }
        public DateTime AppointmentTime { get; set; }
        public AppointmentStatus Status { get; set; }
        public string? Notes { get; set; }
        public Guid PatientId { get; set; }
        public string TherapistName { get; set; } = string.Empty;
        public string PatientName { get; set; } = string.Empty;

        // The profile that accepted, declined or cancelled it, and when. Null when the
        // patient or an expiry decided it, and for older appointments.
        public string? DecidedByName { get; set; }
        public DateTime? DecidedAtUtc { get; set; }
    }
}
