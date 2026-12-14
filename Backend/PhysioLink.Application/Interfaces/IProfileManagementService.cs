using PhysioLink.Application.DTOs.Profiles;

namespace PhysioLink.Application.Interfaces
{
    // What the owner does to other people's profiles. The clinic comes from the token, so
    // another clinic's profile is simply not found.
    public interface IProfileManagementService
    {
        // The clinic's therapists who have a profile that can still be used.
        Task<List<TherapistPinDto>> GetTherapistPinsAsync(CancellationToken ct = default);

        // A temporary PIN: clears a lockout, and ends the therapist's sessions. Null when
        // there is no such therapist profile.
        Task<TherapistPinDto?> ResetPinAsync(Guid profileId, string temporaryPin, CancellationToken ct = default);

        // Lets a locked therapist try their PIN again. Null when there is no such
        // therapist profile.
        Task<TherapistPinDto?> UnlockAccountAsync(Guid profileId, CancellationToken ct = default);

        // Deactivates an owner profile: never your own, never the last one.
        Task<RemoveOwnerOutcome> RemoveOwnerAsync(Guid actingProfileId, Guid profileId, CancellationToken ct = default);
    }
}
