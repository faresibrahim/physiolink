using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Clinics;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // The current clinic's details and logo (admin panel Settings page; the logo
    // also prints on clinical-note letterheads). Clinic isn't clinic-scoped itself,
    // so every Clinics query filters on the id from ICurrentClinicService; ClinicLogo
    // is clinic-scoped, so the global query filter covers it.
    public class ClinicSettingsService : IClinicSettingsService
    {
        // A letterhead logo needs nothing near this; it keeps the row small.
        public const int MaxLogoBytes = 2 * 1024 * 1024;

        // Request-size limit for the upload endpoint: headroom for multipart overhead
        // so a near-limit file gets the friendly message, not a raw 413.
        public const long MaxLogoRequestBytes = 3 * 1024 * 1024;

        private readonly PhysioLinkDbContext _db;
        private readonly ICurrentClinicService _currentClinic;

        public ClinicSettingsService(PhysioLinkDbContext db, ICurrentClinicService currentClinic)
        {
            _db = db;
            _currentClinic = currentClinic;
        }

        public async Task<ClinicSettingsDto?> GetAsync(CancellationToken ct = default)
        {
            if (_currentClinic.GetCurrentClinicId() is not { } clinicId)
                return null;

            var clinic = await _db.Clinics
                .AsNoTracking()
                .Where(c => c.ClinicId == clinicId)
                .Select(c => new ClinicSettingsDto
                {
                    Name = c.Name,
                    Address = c.Address,
                    PhoneNumber = c.PhoneNumber,
                    Email = c.Email
                })
                .FirstOrDefaultAsync(ct);
            if (clinic == null) return null;

            // Never select the bytes here.
            var logoUpdatedAt = await _db.ClinicLogos
                .AsNoTracking()
                .Select(l => (DateTime?)l.UpdatedAt)
                .FirstOrDefaultAsync(ct);

            clinic.HasLogo = logoUpdatedAt != null;
            clinic.LogoUpdatedAt = logoUpdatedAt;
            return clinic;
        }

        public async Task<ClinicSettingsDto?> UpdateAsync(UpdateClinicSettingsDto request, CancellationToken ct = default)
        {
            if (_currentClinic.GetCurrentClinicId() is not { } clinicId)
                return null;

            var clinic = await _db.Clinics.FirstOrDefaultAsync(c => c.ClinicId == clinicId, ct);
            if (clinic == null) return null;

            clinic.Name = request.Name.Trim();
            clinic.Address = request.Address.Trim();
            clinic.PhoneNumber = request.PhoneNumber.Trim();
            clinic.Email = request.Email.Trim();
            await _db.SaveChangesAsync(ct);

            return await GetAsync(ct);
        }

        public async Task<ClinicSettingsDto?> SetLogoAsync(byte[] content, CancellationToken ct = default)
        {
            if (content.Length == 0)
                throw new LogoValidationException("The file is empty.");
            if (content.Length > MaxLogoBytes)
                throw new LogoValidationException($"The logo exceeds the {MaxLogoBytes / (1024 * 1024)} MB limit.");

            // The type comes from the file's own bytes, not from what the browser said.
            var contentType = DetectImageType(content)
                ?? throw new LogoValidationException("The logo must be a PNG, JPEG or WebP image.");

            if (_currentClinic.GetCurrentClinicId() is not { } clinicId)
                return null;
            if (!await _db.Clinics.AnyAsync(c => c.ClinicId == clinicId, ct))
                return null;

            var logo = await _db.ClinicLogos.FirstOrDefaultAsync(ct);
            if (logo == null)
            {
                _db.ClinicLogos.Add(new ClinicLogo(clinicId, contentType, content));
            }
            else
            {
                logo.ContentType = contentType;
                logo.SizeBytes = content.Length;
                logo.Content = content;
            }
            await _db.SaveChangesAsync(ct);

            return await GetAsync(ct);
        }

        public async Task<ClinicLogoContentDto?> GetLogoAsync(CancellationToken ct = default)
        {
            if (_currentClinic.GetCurrentClinicId() is null)
                return null;

            return await _db.ClinicLogos
                .AsNoTracking()
                .Select(l => new ClinicLogoContentDto { ContentType = l.ContentType, Content = l.Content })
                .FirstOrDefaultAsync(ct);
        }

        public async Task<bool> RemoveLogoAsync(CancellationToken ct = default)
        {
            if (_currentClinic.GetCurrentClinicId() is null)
                return false;

            var logo = await _db.ClinicLogos.FirstOrDefaultAsync(ct);
            if (logo == null) return false;

            logo.IsDeleted = true;
            await _db.SaveChangesAsync(ct);
            return true;
        }

        // PNG, JPEG or WebP by signature; null for anything else (SVG is refused on
        // purpose: it can carry script).
        public static string? DetectImageType(byte[] b)
        {
            if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47
                && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
                return "image/png";

            if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return "image/jpeg";

            if (b.Length >= 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
                && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P')
                return "image/webp";

            return null;
        }
    }
}
