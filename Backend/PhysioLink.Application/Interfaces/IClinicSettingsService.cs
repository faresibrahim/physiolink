using PhysioLink.Application.DTOs.Clinics;

namespace PhysioLink.Application.Interfaces
{
    // The current clinic's own details (name, address, contact, logo), edited on
    // the admin panel's Settings page. The clinic always comes from the JWT via
    // ICurrentClinicService, never from the request. Every method returns null /
    // false when there is no clinic in context (or it doesn't exist).
    public interface IClinicSettingsService
    {
        Task<ClinicSettingsDto?> GetAsync(CancellationToken ct = default);

        Task<ClinicSettingsDto?> UpdateAsync(UpdateClinicSettingsDto request, CancellationToken ct = default);

        // Sets the working hours (owner only: the API enforces it). Upcoming open slots
        // outside the new window are withdrawn; upcoming requested or booked ones
        // can't be, so those refuse the change with WorkingHoursConflictException.
        // Null when there is no clinic in context.
        Task<WorkingHoursSavedDto?> SetWorkingHoursAsync(UpdateWorkingHoursDto request, CancellationToken ct = default);

        // Turns the AI assistant on or off for the clinic (owner only: the API enforces
        // it). Null when there is no clinic in context.
        Task<ClinicSettingsDto?> SetAssistantEnabledAsync(bool enabled, CancellationToken ct = default);

        // Whether the current clinic has the assistant on. False when there is no clinic
        // in context.
        Task<bool> IsAssistantEnabledAsync(CancellationToken ct = default);

        // Adds or replaces the logo. Throws LogoValidationException for an empty,
        // too large or non-image file.
        Task<ClinicSettingsDto?> SetLogoAsync(byte[] content, CancellationToken ct = default);

        Task<ClinicLogoContentDto?> GetLogoAsync(CancellationToken ct = default);

        // Soft-deletes the logo. False when the clinic has none.
        Task<bool> RemoveLogoAsync(CancellationToken ct = default);
    }
}
