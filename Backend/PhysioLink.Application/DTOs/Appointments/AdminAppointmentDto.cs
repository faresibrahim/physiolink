using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.DTOs.Appointments
{
    public class AdminAppointmentDto
    {
        public Guid AppointmentId { get; set; }
        public required string Title { get; set; }
        public string? Notes { get; set; }
        public Guid PatientId { get; set; }
        public required string PatientName { get; set; }
        public Guid? TherapistId { get; set; }
        public string? TherapistName { get; set; }
        public DateTime AppointmentTime { get; set; }
        public AppointmentStatus Status { get; set; }

        // The profile that accepted, declined or cancelled it. Filled by the list reads;
        // null when the patient or an expiry decided it, and for older appointments.
        public string? DecidedByName { get; set; }

        // The appointment's clinical note, when one exists (at most one per
        // appointment). Filled by the list/detail reads; null elsewhere.
        public Guid? ClinicalNoteId { get; set; }
        public ClinicalNoteStatus? ClinicalNoteStatus { get; set; }
    }
}
