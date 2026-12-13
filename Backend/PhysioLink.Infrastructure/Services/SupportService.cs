using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhysioLink.Application.DTOs.Support;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // Support calls carry no clinic, so the clinic query filter would hide every
    // profile. Queries here ignore the filters and name the clinic or profile they
    // want; listing all clinics is the only exception.
    //
    // Logs ids and the action only: never a name, a password or its hash.
    public class SupportService : ISupportService
    {
        private readonly PhysioLinkDbContext _db;
        private readonly ISecretHasher _hasher;
        private readonly ILogger<SupportService> _logger;

        public SupportService(PhysioLinkDbContext db, ISecretHasher hasher, ILogger<SupportService> logger)
        {
            _db = db;
            _hasher = hasher;
            _logger = logger;
        }

        // Owners only, so a therapist's profile can never be reached from here.
        private IQueryable<ClinicProfile> Owners =>
            _db.ClinicProfiles.IgnoreQueryFilters()
                .Where(p => !p.IsDeleted && p.Role == ProfileRoles.Owner);

        public async Task<List<SupportClinicDto>> GetClinicsAsync(CancellationToken ct = default)
        {
            var clinics = await _db.Clinics.AsNoTracking()
                .OrderBy(c => c.Name)
                .ThenBy(c => c.ClinicId)
                .Select(c => new SupportClinicDto { ClinicId = c.ClinicId, Name = c.Name, IsActive = c.IsActive })
                .ToListAsync(ct);
            var owners = (await Owners.AsNoTracking().OrderBy(p => p.DisplayName).ToListAsync(ct))
                .ToLookup(p => p.ClinicId);

            foreach (var clinic in clinics)
                clinic.Owners = owners[clinic.ClinicId].Select(ToDto).ToList();

            _logger.LogInformation("Support listed {ClinicCount} clinics", clinics.Count);
            return clinics;
        }

        public async Task<SupportResult> CreateOwnerAsync(Guid clinicId, CreateOwnerDto dto, CancellationToken ct = default)
        {
            if (!await _db.Clinics.AnyAsync(c => c.ClinicId == clinicId, ct))
                return Refused("create owner", SupportOutcome.NotFound, clinicId, null);

            var owner = ClinicProfile.ForOwner(clinicId, dto.DisplayName);

            // A repeated request would otherwise leave two owners.
            var name = owner.DisplayName.ToLowerInvariant();
            if (await Owners.AnyAsync(p => p.ClinicId == clinicId && p.IsActive && p.DisplayName.ToLower() == name, ct))
                return Refused("create owner", SupportOutcome.Conflict, clinicId, null);

            owner.SetSecret(_hasher.Hash(owner, dto.TemporaryPassword), mustChange: true);
            _db.ClinicProfiles.Add(owner);
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation("Support created owner profile {ProfileId} in clinic {ClinicId}",
                owner.ClinicProfileId, clinicId);
            return new SupportResult(SupportOutcome.Ok, ToDto(owner));
        }

        public async Task<SupportResult> ResetOwnerPasswordAsync(Guid profileId, ResetOwnerPasswordDto dto, CancellationToken ct = default)
        {
            var owner = await Owners.SingleOrDefaultAsync(p => p.ClinicProfileId == profileId, ct);
            if (owner == null)
                return Refused("reset owner password", SupportOutcome.NotFound, null, profileId);
            if (!owner.IsActive)
                return Refused("reset owner password", SupportOutcome.Conflict, owner.ClinicId, profileId);

            // Also clears a lockout and ends the owner's open sessions.
            owner.SetSecret(_hasher.Hash(owner, dto.TemporaryPassword), mustChange: true);
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation("Support reset the password of owner profile {ProfileId} in clinic {ClinicId}",
                profileId, owner.ClinicId);
            return new SupportResult(SupportOutcome.Ok, ToDto(owner));
        }

        private SupportResult Refused(string action, SupportOutcome outcome, Guid? clinicId, Guid? profileId)
        {
            _logger.LogInformation("Support {Action} refused ({Outcome}) for clinic {ClinicId} profile {ProfileId}",
                action, outcome, clinicId, profileId);
            return new SupportResult(outcome);
        }

        private static SupportOwnerDto ToDto(ClinicProfile owner) => new()
        {
            ProfileId = owner.ClinicProfileId,
            DisplayName = owner.DisplayName,
            IsActive = owner.IsActive,
            IsLocked = owner.LockedUntilUtc > DateTime.UtcNow,
            MustChangePassword = owner.MustChangeSecret
        };
    }
}
