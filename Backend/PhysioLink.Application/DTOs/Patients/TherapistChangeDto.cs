namespace PhysioLink.Application.DTOs.Patients
{
    // One change of a patient's therapist, newest first on the patient page.
    public class TherapistChangeDto
    {
        public string? FromTherapistName { get; set; }
        public string? ToTherapistName { get; set; }
        public string? ChangedByName { get; set; }
        public DateTime ChangedAtUtc { get; set; }
    }
}
