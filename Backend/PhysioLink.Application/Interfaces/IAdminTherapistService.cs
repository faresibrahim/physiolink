using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.DTOs;

namespace PhysioLink.Application.Interfaces
{
    public interface IAdminTherapistService
    {
        Task<PagedResult<TherapistDto>> GetAllAsync(int page, int pageSize);
        Task<TherapistDto?> GetByIdAsync(Guid id);
        Task<TherapistDto> CreateAsync(CreateTherapistDto createTherapistDto);
        Task<TherapistDto?> UpdateAsync(Guid id, UpdateTherapistDto updateTherapistDto);
        // Removes the therapist. Their patients move to moveToTherapistId, or become
        // unassigned (owner-only) when it is null; each change is written to the assignment history.
        Task<DeleteTherapistResult> DeleteAsync(Guid id, Guid? moveToTherapistId = null);
 
    }
}