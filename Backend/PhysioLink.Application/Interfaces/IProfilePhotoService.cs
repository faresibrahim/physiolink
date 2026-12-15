using PhysioLink.Application.DTOs.Profiles;

namespace PhysioLink.Application.Interfaces
{
    // Profile pictures. The clinic comes from the token. A profile sets and removes only
    // its own; the picker, which only has a clinic token, reads any profile's in its clinic.
    public interface IProfilePhotoService
    {
        // Null when the profile has no photo, or isn't in this clinic.
        Task<ProfilePhotoContentDto?> GetAsync(Guid profileId, CancellationToken ct = default);

        // Replaces the profile's photo. Throws ProfilePhotoValidationException for a file that
        // is empty, too big or not PNG/JPEG/WebP; false when the profile isn't in this clinic.
        Task<bool> SetAsync(Guid profileId, byte[] content, CancellationToken ct = default);

        // False when there was no photo.
        Task<bool> RemoveAsync(Guid profileId, CancellationToken ct = default);
    }
}
