using PhysioLink.Application.DTOs.Patients;

namespace PhysioLink.Application.Interfaces
{
    public interface IPatientProgressService
    {
        // Null when the patient doesn't exist in the caller's clinic.
        Task<PatientAdherenceDto?> GetAsync(Guid patientId, int weekOffset);
    }
}
