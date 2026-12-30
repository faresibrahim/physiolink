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

        // Working hours in clinic-local time: appointments start at each whole hour
        // in [OpenHour, CloseHour).
        public int OpenHour { get; set; } = PhysioLink.Application.Common.ClinicOperatingHours.DefaultOpenHour;
        public int CloseHour { get; set; } = PhysioLink.Application.Common.ClinicOperatingHours.DefaultCloseHour;

        // The owner's switch for the AI assistant. Off until the owner turns it on.
        public bool AssistantEnabled { get; set; }

        // Whether this server can read Sina's answers aloud (a key is configured). Filled in
        // by GET settings/clinic only.
        public bool AssistantSpeaks { get; set; }
        /// <summary>Who makes that voice, null without one.</summary>
        public string? AssistantVoiceProvider { get; set; }
    }

    public class UpdateClinicSettingsDto
    {
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }

    // The owner's working hours, in clinic-local hours (0-23 to open, 1-24 to close).
    public class UpdateWorkingHoursDto
    {
        public int OpenHour { get; set; }
        public int CloseHour { get; set; }
    }

    // The owner turning the AI assistant on or off. Nullable so a body without it is
    // a validation error rather than a quiet "off".
    public class UpdateAssistantSettingsDto
    {
        public bool? Enabled { get; set; }
    }

    public class WorkingHoursSavedDto
    {
        public int OpenHour { get; set; }
        public int CloseHour { get; set; }

        // Upcoming open (unrequested) slots outside the new hours, withdrawn so
        // patients can no longer see them.
        public int WithdrawnSlots { get; set; }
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
