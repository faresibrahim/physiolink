using PhysioLink.Application.DTOs.Profiles;

namespace PhysioLink.Application.Interfaces
{
    // Picking, unlocking and leaving a profile. The clinic comes from the token.
    public interface IProfileAccessService
    {
        // False once the clinic password has changed since this clinic token was issued.
        Task<bool> IsClinicSessionCurrentAsync(Guid clinicUserId, string? passwordStamp, CancellationToken ct = default);

        // The clinic's active profiles.
        Task<List<ProfileSummaryDto>> GetProfilesAsync(CancellationToken ct = default);

        Task<UnlockResult> UnlockAsync(Guid clinicUserId, Guid profileId, UnlockProfileDto request, CancellationToken ct = default);

        // Null when the session is over: expired, or the profile is locked, inactive, or
        // has a new PIN or password.
        Task<ProfileSessionDto?> RefreshAsync(string refreshToken, CancellationToken ct = default);

        // Leaves the profile on this device only.
        Task SwitchAsync(Guid profileId, string refreshToken, CancellationToken ct = default);

        // Replaces the signed-in profile's own PIN or password. This device gets a new
        // session; the profile's other devices can't refresh any more.
        Task<ChangeSecretResult> ChangeSecretAsync(Guid profileId, ChangeSecretDto request, CancellationToken ct = default);

        // Asks for the signed-in profile's own secret again, before a destructive action.
        // Wrong answers count towards the lockout.
        Task<bool> VerifySecretAsync(Guid profileId, string secret, CancellationToken ct = default);
    }
}
