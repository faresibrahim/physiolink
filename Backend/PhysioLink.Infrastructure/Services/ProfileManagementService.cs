using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // The clinic filter keeps every query to the owner's own clinic.
    // Logs ids only: never a PIN or a name.
    public class ProfileManagementService : IProfileManagementService
    {
        private readonly PhysioLinkDbContext _db;
        private readonly ISecretHasher _hasher;
        private readonly ILogger<ProfileManagementService> _logger;

        public ProfileManagementService(PhysioLinkDbContext db, ISecretHasher hasher, ILogger<ProfileManagementService> logger)
        {
            _db = db;
            _hasher = hasher;
            _logger = logger;
        }

        private IQueryable<ClinicProfile> Therapists =>
            _db.ClinicProfiles.AsNoTracking()
                .Where(p => p.IsActive && p.Role == ProfileRoles.Therapist);

        public async Task<List<TherapistPinDto>> GetTherapistPinsAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            return await Therapists
                .OrderBy(p => p.DisplayName)
                .ThenBy(p => p.ClinicProfileId)
                .Select(p => new TherapistPinDto
                {
                    ProfileId = p.ClinicProfileId,
                    DisplayName = p.DisplayName,
                    HasSecret = p.SecretHash != null,
                    MustChangeSecret = p.MustChangeSecret,
                    IsLocked = p.LockedUntilUtc > now
                })
                .ToListAsync(ct);
        }

        public async Task<TherapistPinDto?> ResetPinAsync(Guid profileId, string temporaryPin, CancellationToken ct = default)
        {
            var profile = await Therapists.FirstOrDefaultAsync(p => p.ClinicProfileId == profileId, ct);
            if (profile == null)
                return null;

            profile.SetSecret(_hasher.Hash(profile, temporaryPin), mustChange: true);
            var now = DateTime.UtcNow;
            var saved = await Therapists
                .Where(p => p.ClinicProfileId == profileId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(p => p.SecretHash, profile.SecretHash)
                    .SetProperty(p => p.MustChangeSecret, profile.MustChangeSecret)
                    .SetProperty(p => p.FailedAttempts, profile.FailedAttempts)
                    .SetProperty(p => p.LockedUntilUtc, profile.LockedUntilUtc)
                    // Raised in the database: a PIN change saved since the read above must
                    // not end up on the same version, or its session would outlive this.
                    .SetProperty(p => p.SecretVersion, p => p.SecretVersion + 1)
                    .SetProperty(p => p.UpdatedAt, now), ct);
            if (saved == 0)
                return null;

            _logger.LogInformation("PIN reset for profile {ProfileId}", profileId);
            return ToDto(profile);
        }

        public async Task<TherapistPinDto?> UnlockAccountAsync(Guid profileId, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var saved = await Therapists
                .Where(p => p.ClinicProfileId == profileId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(p => p.FailedAttempts, 0)
                    .SetProperty(p => p.LockedUntilUtc, (DateTime?)null)
                    .SetProperty(p => p.UpdatedAt, now), ct);
            if (saved == 0)
                return null;

            _logger.LogInformation("Lockout cleared for profile {ProfileId}", profileId);
            return ToDto(await Therapists.FirstAsync(p => p.ClinicProfileId == profileId, ct));
        }

        public async Task<RemoveOwnerOutcome> RemoveOwnerAsync(Guid actingProfileId, Guid profileId, CancellationToken ct = default)
        {
            if (actingProfileId == profileId)
                return RemoveOwnerOutcome.Yourself;

            await using var transaction = await _db.Database.BeginTransactionAsync(ct);

            var owner = await _db.ClinicProfiles
                .FirstOrDefaultAsync(p => p.ClinicProfileId == profileId && p.IsActive && p.Role == ProfileRoles.Owner, ct);
            if (owner == null)
                return RemoveOwnerOutcome.NotFound;

            // One removal at a time in a clinic, or two owners removing each other at
            // once would each still see the other and leave none.
            await _db.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "Clinics" WHERE "ClinicId" = {owner.ClinicId} FOR UPDATE""", ct);

            var others = await _db.ClinicProfiles
                .AnyAsync(p => p.ClinicProfileId != profileId && p.IsActive && p.Role == ProfileRoles.Owner, ct);
            if (!others)
                return RemoveOwnerOutcome.LastOwner;

            owner.Deactivate();
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            _logger.LogInformation("Owner profile {ProfileId} removed by {ActingProfileId}", profileId, actingProfileId);
            return RemoveOwnerOutcome.Ok;
        }

        private static TherapistPinDto ToDto(ClinicProfile profile) => new()
        {
            ProfileId = profile.ClinicProfileId,
            DisplayName = profile.DisplayName,
            HasSecret = profile.SecretHash != null,
            MustChangeSecret = profile.MustChangeSecret,
            IsLocked = profile.IsLockedAt(DateTime.UtcNow)
        };
    }
}
