namespace PhysioLink.Application.DTOs.Clinics
{
    // The current clinic's details for the admin panel's Settings page.
    public class ClinicSettingsDto
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;

        public bool HasLogo { get; set; }

        // When the logo last changed, so the panel can cache-bust its <img> URL.
        public DateTime? LogoUpdatedAt { get; set; }
    }

    public class UpdateClinicSettingsDto
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }

    public class ClinicLogoContentDto
    {
        public required string ContentType { get; set; }
        public required byte[] Content { get; set; }
    }

    // The signed-in clinic admin's own password. The current password is always
    // required, unlike the patient change-password flow.
    public class ChangeAdminPasswordDto
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;

        // This device's profile session, the one that stays open. Without it that one
        // ends along with all the others.
        public string? RefreshToken { get; set; }
    }
}
