using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services //should live in infrastructure because DbContext is directly called in the service
{
    public class AdminTherapistService : IAdminTherapistService
    {
        private readonly ICurrentClinicService _currentClinicService;
        private readonly PhysioLinkDbContext _dbContext;

        private readonly ISecretHasher _hasher;

        public AdminTherapistService (ICurrentClinicService currentClinicService, PhysioLinkDbContext dbContext, ISecretHasher hasher)
        {
            _dbContext = dbContext;
            _currentClinicService= currentClinicService;
            _hasher = hasher;
        }

        public async Task<PagedResult<TherapistDto>> GetAllAsync(int page, int pageSize)
        {
            // The owner lists everyone. A therapist gets only their own row.
            var therapists = _dbContext.Therapists.AsNoTracking();
            if (_currentClinicService.GetTherapistScope() is { } scope)
                therapists = therapists.Where(t => t.TherapistId == scope);

            var totalCount = await therapists.CountAsync();

            // Stable ordering is required for correct pagination (same as patients):
            // without it Postgres may return rows in any order, so a therapist can
            // show up on two pages or none.
            var result = await therapists
                .OrderBy(t => t.FirstName)
                .ThenBy(t => t.LastName)
                .ThenBy(t => t.TherapistId)
                .Select(ea => new TherapistDto
            {
                TherapistId = ea.TherapistId,
                FirstName = ea.FirstName,
                LastName = ea.LastName,
                Email = ea.Email,
                PhoneNumber = ea.PhoneNumber,
                Speciality = ea.Speciality,
                IsActive = ea.IsActive,
                // Counted over the whole clinic, so a therapist (who gets only their own
                // row) has the same colour the owner sees.
                ColorIndex = _dbContext.Therapists.Count(o =>
                    o.CreatedAt < ea.CreatedAt
                    || (o.CreatedAt == ea.CreatedAt && o.TherapistId.CompareTo(ea.TherapistId) < 0)),
            })
            .Skip((page - 1) * pageSize)
            .Take(pageSize).ToListAsync();
            
            return new PagedResult<TherapistDto>
            {
                Items = result,
                CurrentPage = page,
                PageSize = pageSize,
                TotalRecordCount = totalCount,
                TotalPages = (int)Math.Ceiling((double)totalCount / pageSize)
            };

        }

        public async Task<TherapistDto?> GetByIdAsync(Guid id)
        {
            if (!_currentClinicService.CanAccessTherapist(id)) return null;

            var therapist = await _dbContext.Therapists.AsNoTracking()
                .FirstOrDefaultAsync(t=>t.TherapistId == id);
            if (therapist == null)
            {
                return null;
            }
            return new TherapistDto
            {
                TherapistId = therapist.TherapistId,
                FirstName = therapist.FirstName,
                LastName = therapist.LastName,
                Email = therapist.Email,
                PhoneNumber = therapist.PhoneNumber,
                Speciality = therapist.Speciality,
                IsActive = therapist.IsActive,
            };
        } 

        public async Task<TherapistDto> CreateAsync(CreateTherapistDto createTherapistDto)
        {
            var clinicId = _currentClinicService.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            var therapist = new Therapist(
                clinicId,
                createTherapistDto.FirstName,
                createTherapistDto.LastName,
                createTherapistDto.Email,
                createTherapistDto.PhoneNumber,
                createTherapistDto.Speciality,
                isActive: true
            );

            _dbContext.Therapists.Add(therapist);
            // The owner chose the first PIN, so the therapist replaces it at first unlock.
            var profile = ClinicProfile.ForTherapist(therapist);
            profile.SetSecret(_hasher.Hash(profile, createTherapistDto.TemporaryPin), mustChange: true);
            _dbContext.ClinicProfiles.Add(profile);
            await _dbContext.SaveChangesAsync();

            return new TherapistDto
            {
                FirstName = therapist.FirstName,
                LastName = therapist.LastName,
                Email = therapist.Email,
                PhoneNumber = therapist.PhoneNumber,
                Speciality = therapist.Speciality,
                IsActive = therapist.IsActive,
                TherapistId = therapist.TherapistId
            };
        }

        public async Task<TherapistDto?> UpdateAsync(Guid id, UpdateTherapistDto updateTherapistDto)
        {
            var therapist = await _dbContext.Therapists.SingleOrDefaultAsync(t=>t.TherapistId == id);
            if (therapist == null)
            {
                return null;
            }

            therapist.FirstName = updateTherapistDto.FirstName;
            therapist.LastName = updateTherapistDto.LastName;
            therapist.Email = updateTherapistDto.Email.Trim().ToLowerInvariant();
            therapist.Speciality = updateTherapistDto.Speciality;
            therapist.IsActive = updateTherapistDto.IsActive;
            therapist.PhoneNumber = updateTherapistDto.PhoneNumber;

            // IsActive means on leave, so the profile keeps working either way.
            var profile = await GetProfileAsync(id);
            profile?.Rename(ClinicProfile.NameOf(therapist));

            await _dbContext.SaveChangesAsync();

            return new TherapistDto
            {
                TherapistId = therapist.TherapistId,
                FirstName  = therapist.FirstName,
                LastName = therapist.LastName,
                Email = therapist.Email,
                PhoneNumber = therapist.PhoneNumber,
                IsActive = therapist.IsActive,
                Speciality = therapist.Speciality
            };
        }

        public async Task<DeleteTherapistResult> DeleteAsync (Guid id, Guid? moveToTherapistId = null)
        {
            var therapist = await _dbContext.Therapists.FirstOrDefaultAsync(t => t.TherapistId == id);
            if (therapist == null)
            {
                return new DeleteTherapistResult(DeleteTherapistOutcome.NotFound);
            }

            // A filtered lookup, so another clinic's therapist is simply not found.
            string? targetName = null;
            if (moveToTherapistId is { } targetId)
            {
                var target = targetId == id
                    ? null
                    : await _dbContext.Therapists.AsNoTracking()
                        .Where(t => t.TherapistId == targetId)
                        .Select(t => new { Name = t.FirstName + " " + t.LastName })
                        .FirstOrDefaultAsync();
                if (target == null)
                {
                    return new DeleteTherapistResult(DeleteTherapistOutcome.TargetNotFound);
                }
                targetName = target.Name;
            }

            // Their patients are handed over, or left unassigned (only the owner sees those).
            // Deleted patients are filtered out; inactive ones are still theirs. Saved in the
            // same transaction as the removal.
            var patients = await _dbContext.Patients.Where(p => p.TherapistId == id).ToListAsync();
            if (patients.Count > 0)
            {
                var fromName = therapist.FirstName + " " + therapist.LastName;
                var byProfile = _currentClinicService.GetCurrentProfileId();
                var now = DateTime.UtcNow;
                foreach (var patient in patients)
                {
                    _dbContext.PatientAssignmentHistory.Add(new PatientAssignmentHistory
                    {
                        PatientAssignmentHistoryId = Guid.NewGuid(),
                        ClinicId = patient.ClinicId,
                        PatientId = patient.PatientId,
                        FromTherapistId = id,
                        FromTherapistName = fromName,
                        ToTherapistId = moveToTherapistId,
                        ToTherapistName = targetName,
                        ReassignedByProfileId = byProfile,
                        ReassignedAtUtc = now
                    });
                    patient.TherapistId = moveToTherapistId;
                }
            }

            therapist.IsDeleted = true;

            // Never deleted, only deactivated: records keep pointing at it.
            var profile = await GetProfileAsync(id);
            profile?.Deactivate();

            await _dbContext.SaveChangesAsync();
            return new DeleteTherapistResult(DeleteTherapistOutcome.Removed, patients.Count);
        }

        private Task<ClinicProfile?> GetProfileAsync(Guid therapistId) =>
            _dbContext.ClinicProfiles.SingleOrDefaultAsync(p => p.TherapistId == therapistId);

    }
}