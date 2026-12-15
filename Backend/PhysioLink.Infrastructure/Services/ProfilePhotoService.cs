using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // ProfilePhoto and ClinicProfile are clinic-scoped, so the global query filter keeps
    // every lookup inside the current clinic; the clinic id for a new row comes from the
    // profile found that way. The panel shrinks photos before sending them: this limit is
    // for anything that skips it.
    public class ProfilePhotoService : IProfilePhotoService
    {
        public const int MaxPhotoBytes = 2 * 1024 * 1024;

        // Headroom for multipart overhead, so a near-limit file gets the friendly message
        // and not a raw 413.
        public const long MaxPhotoRequestBytes = 3 * 1024 * 1024;

        private readonly PhysioLinkDbContext _db;

        public ProfilePhotoService(PhysioLinkDbContext db)
        {
            _db = db;
        }

        public async Task<ProfilePhotoContentDto?> GetAsync(Guid profileId, CancellationToken ct = default)
        {
            return await _db.ProfilePhotos
                .AsNoTracking()
                .Where(p => p.ClinicProfileId == profileId)
                .Select(p => new ProfilePhotoContentDto { ContentType = p.ContentType, Content = p.Content })
                .FirstOrDefaultAsync(ct);
        }

        public async Task<bool> SetAsync(Guid profileId, byte[] content, CancellationToken ct = default)
        {
            if (content.Length == 0)
                throw new ProfilePhotoValidationException("The file is empty.");
            if (content.Length > MaxPhotoBytes)
                throw new ProfilePhotoValidationException($"The photo exceeds the {MaxPhotoBytes / (1024 * 1024)} MB limit.");

            // The type comes from the file's own bytes, not from what the browser said.
            var contentType = ClinicSettingsService.DetectImageType(content)
                ?? throw new ProfilePhotoValidationException("The photo must be a PNG, JPEG or WebP image.");

            var clinicId = await _db.ClinicProfiles.AsNoTracking()
                .Where(p => p.ClinicProfileId == profileId && p.IsActive)
                .Select(p => (Guid?)p.ClinicId)
                .FirstOrDefaultAsync(ct);
            if (clinicId == null) return false;

            var photo = await _db.ProfilePhotos.FirstOrDefaultAsync(p => p.ClinicProfileId == profileId, ct);
            if (photo == null)
            {
                _db.ProfilePhotos.Add(new ProfilePhoto(clinicId.Value, profileId, contentType, content));
            }
            else
            {
                photo.ContentType = contentType;
                photo.SizeBytes = content.Length;
                photo.Content = content;
            }
            await _db.SaveChangesAsync(ct);
            return true;
        }

        public async Task<bool> RemoveAsync(Guid profileId, CancellationToken ct = default)
        {
            var photo = await _db.ProfilePhotos.FirstOrDefaultAsync(p => p.ClinicProfileId == profileId, ct);
            if (photo == null) return false;

            photo.IsDeleted = true;
            await _db.SaveChangesAsync(ct);
            return true;
        }
    }
}
