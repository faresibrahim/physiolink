using PhysioLink.Domain.Enums;

namespace PhysioLink.Application.DTOs.Patients
{
    public class UpdatePatientDto
    {
        public required string FirstName { get; set; }
        public required string LastName { get; set; }
        public required string Username { get; set; }
        public string? Email { get; set; }
        public required string PhoneNumber { get; set; }
        public string? Address { get; set; }
        public required string Diagnosis { get; set; }
        public DateOnly? DateOfBirth { get; set; }
        public Gender? Gender { get; set; }
        public Guid? TherapistId { get; set; }
        public bool IsActive { get; set; }
    }
}