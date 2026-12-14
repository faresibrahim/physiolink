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
