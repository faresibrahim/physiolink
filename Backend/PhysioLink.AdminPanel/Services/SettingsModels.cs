using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// The Settings page's API shapes (/api/v1/admin/settings).

public class ClinicSettingsResponse
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("address")] public string Address { get; set; } = string.Empty;
    [JsonPropertyName("phoneNumber")] public string PhoneNumber { get; set; } = string.Empty;
    [JsonPropertyName("email")] public string Email { get; set; } = string.Empty;
    [JsonPropertyName("hasLogo")] public bool HasLogo { get; set; }
    [JsonPropertyName("logoUpdatedAt")] public DateTime? LogoUpdatedAt { get; set; }
    [JsonPropertyName("openHour")] public int OpenHour { get; set; } = 8;
    [JsonPropertyName("closeHour")] public int CloseHour { get; set; } = 18;
    [JsonPropertyName("assistantEnabled")] public bool AssistantEnabled { get; set; }
    // The API can read Sina's answers aloud.
    [JsonPropertyName("assistantSpeaks")] public bool AssistantSpeaks { get; set; }
    [JsonPropertyName("assistantVoiceProvider")] public string? AssistantVoiceProvider { get; set; }
}

public class UpdateWorkingHoursRequest
{
    [JsonPropertyName("openHour")] public int OpenHour { get; set; }
    [JsonPropertyName("closeHour")] public int CloseHour { get; set; }
}

// Saved: how many open slots outside the new hours were withdrawn. Refused (the
// API's 409): Slots is how many booked or requested ones sit outside them.
public record WorkingHoursResult(bool Success, int WithdrawnSlots = 0, int Slots = 0, string? Error = null);

public class WorkingHoursSavedResponse
{
    [JsonPropertyName("withdrawnSlots")] public int WithdrawnSlots { get; set; }
    [JsonPropertyName("slots")] public int Slots { get; set; }
}

public class UpdateClinicSettingsRequest
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("address")] public string Address { get; set; } = string.Empty;
    [JsonPropertyName("phoneNumber")] public string PhoneNumber { get; set; } = string.Empty;
    [JsonPropertyName("email")] public string Email { get; set; } = string.Empty;
}

public class ChangeAdminPasswordRequest
{
    [JsonPropertyName("currentPassword")] public string CurrentPassword { get; set; } = string.Empty;
    [JsonPropertyName("newPassword")] public string NewPassword { get; set; } = string.Empty;
    // Filled in by ApiClient: the profile open here, which stays signed in.
    [JsonPropertyName("refreshToken")] public string? RefreshToken { get; set; }
}
