using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.DTOs;

namespace PhysioLink.Application.Interfaces
{
    public interface IAdminPatientService
    {
        Task<PagedResult<PatientDto>> GetAllAsync(int page, int pageSize, Guid? therapistId, string? search = null);

        // Patients whose name matches what someone typed or said, Arabic and English
        // spellings included (NameMatching). Only the patients the current profile may see.
        Task<PatientNameSearchResult> SearchByNameAsync(string query, int max, CancellationToken ct = default);
        Task<PatientDetailDto?> GetByIdAsync(Guid id);
        Task<PatientDto> CreateAsync(CreatePatientDto createPatientDto);
        Task<PatientDto?> UpdateAsync(Guid id, UpdatePatientDto updatePatientDto);
        Task<bool> DeleteAsync(Guid id);

        // Pauses or resumes a patient without touching anything else. Unlike
        // DeleteAsync, the record, login and progress all stay.
        Task<bool> SetActiveAsync(Guid id, bool isActive);
    }
}