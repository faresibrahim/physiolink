using PhysioLink.Application.DTOs.Support;

namespace PhysioLink.Application.Interfaces
{
    // What PhysioLink support can do for any clinic: there is no current clinic here.
    public interface ISupportService
    {
        Task<List<SupportClinicDto>> GetClinicsAsync(CancellationToken ct = default);

        // NotFound: no such clinic. Conflict: it already has an active owner with this name.
        Task<SupportResult> CreateOwnerAsync(Guid clinicId, CreateOwnerDto dto, CancellationToken ct = default);

        // NotFound: not an owner's profile. Conflict: the owner is inactive.
        Task<SupportResult> ResetOwnerPasswordAsync(Guid profileId, ResetOwnerPasswordDto dto, CancellationToken ct = default);
    }
}
