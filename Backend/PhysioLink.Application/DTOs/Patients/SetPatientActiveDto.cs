using System.ComponentModel.DataAnnotations;

namespace PhysioLink.Application.DTOs.Patients
{
    public class SetPatientActiveDto
    {
        // Nullable + Required so an empty body is rejected instead of silently
        // deactivating the patient.
        [Required]
        public bool? IsActive { get; set; }
    }
}
