using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Profiles;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // Logs ids and outcomes only: never a PIN, a password, a token or a name.
    public class ProfileAccessService : IProfileAccessService
    {
        // Checked when there is no such profile, so that takes as long as a wrong PIN.
        private static ClinicProfile? _nobody;

        private readonly PhysioLinkDbContext _db;
        private readonly ISecretHasher _hasher;
        private readonly IAuthSessionService _sessions;
        private readonly ITokenService _tokens;
        private readonly ILogger<ProfileAccessService> _logger;

        public ProfileAccessService(PhysioLinkDbContext db, ISecretHasher hasher, IAuthSessionService sessions,
            ITokenService tokens, ILogger<ProfileAccessService> logger)
        {
            _db = db;
            _hasher = hasher;
            _sessions = sessions;
            _tokens = tokens;
            _logger = logger;
        }

        public async Task<bool> IsClinicSessionCurrentAsync(Guid clinicUserId, string? passwordStamp, CancellationToken ct = default)
        {
            var hash = await _db.Users.AsNoTracking()
                .Where(u => u.ApplicationUserId == clinicUserId)
                .Select(u => u.PasswordHash)
                .FirstOrDefaultAsync(ct);
            return hash != null && passwordStamp == ClinicPasswordStamp.Of(hash);
        }

        public async Task<List<ProfileSummaryDto>> GetProfilesAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            return await _db.ClinicProfiles.AsNoTracking()
                .Where(p => p.IsActive)
                .OrderBy(p => p.DisplayName)
                .ThenBy(p => p.ClinicProfileId)
                .Select(p => new ProfileSummaryDto
                {
                    ProfileId = p.ClinicProfileId,
                    DisplayName = p.DisplayName,
                    Role = p.Role,
                    HasSecret = p.SecretHash != null,
                    IsLocked = p.LockedUntilUtc > now,
                    Speciality = _db.Therapists
                        .Where(t => t.TherapistId == p.TherapistId)
                        .Select(t => t.Speciality)
                        .FirstOrDefault(),
                    // Never the bytes.
                    PhotoUpdatedAt = _db.ProfilePhotos
                        .Where(ph => ph.ClinicProfileId == p.ClinicProfileId)
                        .Select(ph => (DateTime?)ph.UpdatedAt)
                        .FirstOrDefault()
                })
                .ToListAsync(ct);
        }

        public async Task<UnlockResult> UnlockAsync(Guid clinicUserId, Guid profileId, UnlockProfileDto request, CancellationToken ct = default)
        {
            // The clinic filter hides other clinics' profiles.
            var profile = await ActiveProfileAsync(profileId, ct);
            var clinicUser = await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ApplicationUserId == clinicUserId, ct);

            if (profile == null || clinicUser == null)
            {
                VerifyAgainstNobody(request.Secret);
                _logger.LogInformation("Unlock refused: no profile {ProfileId} in this clinic", profileId);
                return new UnlockResult(UnlockOutcome.WrongSecret);
            }

            var outcome = await TrySecretAsync(profile, request.Secret, ct);
            _logger.LogInformation("Unlock of profile {ProfileId}: {Outcome}", profileId, outcome);
            if (outcome != UnlockOutcome.Ok)
                return new UnlockResult(outcome);

            var now = DateTime.UtcNow;
            await _db.ClinicProfiles
                .Where(p => p.ClinicProfileId == profileId)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastUnlockedAtUtc, now), ct);

            var refreshToken = await _sessions.StartProfileSessionAsync(clinicUserId, profile, request.KeepSignedIn, ct);
            return new UnlockResult(UnlockOutcome.Ok, ToDto(profile, clinicUser, refreshToken, request.KeepSignedIn));
        }

        public async Task<ProfileSessionDto?> RefreshAsync(string refreshToken, CancellationToken ct = default)
        {
            var session = await _sessions.FindProfileSessionAsync(refreshToken, ct);
            if (session == null)
                return null;

            // A refresh carries no clinic, so the clinic filter would hide the profile.
            // The session says exactly which one to read.
            var profile = await _db.ClinicProfiles.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(p => p.ClinicProfileId == session.ClinicProfileId && !p.IsDeleted, ct);
            var clinicUser = await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ApplicationUserId == session.ApplicationUserId, ct);

            if (profile == null || clinicUser == null
                || !profile.IsActive
                || profile.SecretVersion != session.SecretVersion
                || profile.ClinicId != clinicUser.ClinicId)
            {
                await _sessions.EndAsync(session, ct);
                _logger.LogInformation("Session of profile {ProfileId} ended: the profile changed", session.ClinicProfileId);
                return null;
            }

            // Refused but not ended: an owner's lockout passes.
            if (profile.IsLockedAt(DateTime.UtcNow))
                return null;

            var next = await _sessions.RotateAsync(session, refreshToken, ct);
            return next == null ? null : ToDto(profile, clinicUser, next, session.KeepSignedIn);
        }

        public async Task SwitchAsync(Guid profileId, string refreshToken, CancellationToken ct = default)
        {
            var session = await _sessions.FindProfileSessionAsync(refreshToken, ct);
            if (session != null && session.ClinicProfileId == profileId)
                await _sessions.EndAsync(session, ct);
        }

        public async Task<ChangeSecretResult> ChangeSecretAsync(Guid profileId, ChangeSecretDto request, CancellationToken ct = default)
        {
            var result = await TryChangeSecretAsync(profileId, request, ct);
            _logger.LogInformation("Secret change for profile {ProfileId}: {Outcome}", profileId, result.Outcome);
            return result;
        }

        private async Task<ChangeSecretResult> TryChangeSecretAsync(Guid profileId, ChangeSecretDto request, CancellationToken ct)
        {
            // An access token outlives a sign-out by some minutes: it must not be
            // able to start a new session.
            var session = await _sessions.FindProfileSessionAsync(request.RefreshToken, ct);
            var profile = await ActiveProfileAsync(profileId, ct);
            if (profile == null || session?.ClinicProfileId != profileId || session.SecretVersion != profile.SecretVersion)
                return new ChangeSecretResult(ChangeSecretOutcome.SessionOver);

            var clinicUser = await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.ApplicationUserId == session.ApplicationUserId, ct);
            if (clinicUser == null)
                return new ChangeSecretResult(ChangeSecretOutcome.SessionOver);

            // The new one first, so choosing a bad one never costs an attempt.
            if (Refuse(profile, request) is { } refused)
                return new ChangeSecretResult(refused);

            switch (await TrySecretAsync(profile, request.CurrentSecret, ct))
            {
                case UnlockOutcome.Ok: break;
                case UnlockOutcome.Locked: return new ChangeSecretResult(ChangeSecretOutcome.Locked);
                default: return new ChangeSecretResult(ChangeSecretOutcome.WrongSecret);
            }

            // Saved only over the secret that was just checked: a manager's reset, or the
            // same change sent twice, may have come first.
            var checkedVersion = profile.SecretVersion;
            profile.SetSecret(_hasher.Hash(profile, request.NewSecret), mustChange: false);
            var now = DateTime.UtcNow;
            var saved = await _db.ClinicProfiles
                .Where(p => p.ClinicProfileId == profileId && p.IsActive && p.SecretVersion == checkedVersion)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(p => p.SecretHash, profile.SecretHash)
                    .SetProperty(p => p.MustChangeSecret, profile.MustChangeSecret)
                    .SetProperty(p => p.FailedAttempts, profile.FailedAttempts)
                    .SetProperty(p => p.LockedUntilUtc, profile.LockedUntilUtc)
                    .SetProperty(p => p.SecretVersion, profile.SecretVersion)
                    .SetProperty(p => p.UpdatedAt, now), ct);
            if (saved == 0)
                return new ChangeSecretResult(ChangeSecretOutcome.SessionOver);

            await _sessions.EndAsync(session, ct);
            var refreshToken = await _sessions.StartProfileSessionAsync(session.ApplicationUserId, profile, session.KeepSignedIn, ct);
            return new ChangeSecretResult(ChangeSecretOutcome.Ok, ToDto(profile, clinicUser, refreshToken, session.KeepSignedIn));
        }

        // Why the new PIN or password can't be used, or null when it can.
        private static ChangeSecretOutcome? Refuse(ClinicProfile profile, ChangeSecretDto request)
        {
            var isPin = profile.Role == ProfileRoles.Therapist;
            if (!(isPin ? ProfileSecretRules.IsValidPin(request.NewSecret) : ProfileSecretRules.IsValidOwnerPassword(request.NewSecret)))
                return ChangeSecretOutcome.InvalidSecret;
            if (isPin && ProfileSecretRules.IsWeakPin(request.NewSecret))
                return ChangeSecretOutcome.WeakSecret;
            return request.NewSecret == request.CurrentSecret ? ChangeSecretOutcome.SameSecret : null;
        }

        public async Task<bool> VerifySecretAsync(Guid profileId, string secret, CancellationToken ct = default)
        {
            // An empty box isn't a guess.
            if (string.IsNullOrWhiteSpace(secret))
                return false;

            var profile = await ActiveProfileAsync(profileId, ct);
            if (profile == null)
                return false;

            var outcome = await TrySecretAsync(profile, secret, ct);
            _logger.LogInformation("Secret check for profile {ProfileId}: {Outcome}", profileId, outcome);
            return outcome == UnlockOutcome.Ok;
        }

        private Task<ClinicProfile?> ActiveProfileAsync(Guid profileId, CancellationToken ct) =>
            _db.ClinicProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.ClinicProfileId == profileId && p.IsActive, ct);

        private async Task<UnlockOutcome> TrySecretAsync(ClinicProfile profile, string secret, CancellationToken ct)
        {
            if (profile.SecretHash == null)
                return UnlockOutcome.NotSet;
            if (profile.IsLockedAt(DateTime.UtcNow))
                return UnlockOutcome.Locked;
            if (profile.Role == ProfileRoles.Therapist && !ProfileSecretRules.IsValidPin(secret))
                return UnlockOutcome.MalformedPin;

            // Counted before checking, not after: guesses sent in parallel would otherwise
            // all be checked before the first one locks the profile.
            if (!await CountAttemptAsync(profile, ct))
                return UnlockOutcome.Locked;

            if (_hasher.Verify(profile, secret))
            {
                // Nothing to clear means the secret changed, or the profile was
                // deactivated, while we were checking the old one.
                var cleared = await _db.ClinicProfiles
                    .Where(p => p.ClinicProfileId == profile.ClinicProfileId
                        && p.IsActive && p.SecretVersion == profile.SecretVersion)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(p => p.FailedAttempts, 0)
                        .SetProperty(p => p.LockedUntilUtc, (DateTime?)null), ct);
                return cleared == 1 ? UnlockOutcome.Ok : UnlockOutcome.WrongSecret;
            }

            // The last wrong attempt already says "locked".
            var now = DateTime.UtcNow;
            var locked = await _db.ClinicProfiles
                .AnyAsync(p => p.ClinicProfileId == profile.ClinicProfileId && p.LockedUntilUtc > now, ct);
            return locked ? UnlockOutcome.Locked : UnlockOutcome.WrongSecret;
        }

        // Counts one attempt, and locks the profile if it is the last one allowed. One
        // UPDATE, so parallel attempts queue for it. False when it is already locked.
        private async Task<bool> CountAttemptAsync(ClinicProfile profile, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            DateTime? lockUntil = profile.Role == ProfileRoles.Owner
                ? now + ClinicProfile.OwnerLockout
                : ClinicProfile.LockedUntilOwnerUnlocks;

            var counted = await _db.ClinicProfiles
                .Where(p => p.ClinicProfileId == profile.ClinicProfileId
                    && (p.LockedUntilUtc == null || p.LockedUntilUtc <= now))
                .ExecuteUpdateAsync(set => set
                    // A lock that has passed starts the count again.
                    .SetProperty(p => p.FailedAttempts, p => p.LockedUntilUtc != null ? 1 : p.FailedAttempts + 1)
                    .SetProperty(p => p.LockedUntilUtc, p =>
                        p.LockedUntilUtc == null && p.FailedAttempts + 1 >= ClinicProfile.MaxFailedAttempts
                            ? lockUntil
                            : null), ct);
            return counted == 1;
        }

        private void VerifyAgainstNobody(string secret)
        {
            if (_nobody == null)
            {
                var nobody = ClinicProfile.ForOwner(Guid.Empty, "Nobody");
                nobody.SetSecret(_hasher.Hash(nobody, Guid.NewGuid().ToString()), mustChange: false);
                _nobody = nobody;
            }
            _hasher.Verify(_nobody, secret);
        }

        private ProfileSessionDto ToDto(ClinicProfile profile, ApplicationUser clinicUser, string refreshToken, bool keepSignedIn) => new()
        {
            AccessToken = _tokens.GenerateProfileToken(profile, clinicUser),
            RefreshToken = refreshToken,
            KeepSignedIn = keepSignedIn,
            ProfileId = profile.ClinicProfileId,
            DisplayName = profile.DisplayName,
            Role = profile.Role,
            TherapistId = profile.TherapistId,
            MustChangeSecret = profile.MustChangeSecret
        };
    }
}
