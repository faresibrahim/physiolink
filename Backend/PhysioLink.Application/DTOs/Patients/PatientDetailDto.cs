using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.DTOs.Patients
{
    public class PatientDetailDto
    {
        public Guid PatientId { get; set; }
        public required string FirstName { get; set; }
        public required string LastName { get; set; }
        public required string Username { get; set; }
        public string? Email { get; set; }
        public required string PhoneNumber { get; set; }
        public string? Address { get; set; }
        public Guid? TherapistId { get; set; }
        public string? TherapistName { get; set; }
        public string ClinicName { get; set; } = string.Empty;
        public required string Diagnosis { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public Gender? Gender { get; set; }
        public required List<AssignmentSummaryDto> Exercises { get; set; }
        public required List<AppointmentSummaryDto> Appointments { get; set; }
        public List<TherapistChangeDto> TherapistHistory { get; set; } = [];
        public bool IsActive { get; set; }

        // Clinic-local date of the last reminder their therapist sent (one a day).
        public DateOnly? TherapistReminderSentOn { get; set; }
    }
}