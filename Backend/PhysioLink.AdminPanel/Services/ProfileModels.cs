using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// One tile on the profile picker.
public class ProfileSummaryResponse
{
    [JsonPropertyName("profileId")]   public Guid ProfileId { get; set; }
    [JsonPropertyName("displayName")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("role")]        public string Role { get; set; } = string.Empty;
    [JsonPropertyName("hasSecret")]   public bool HasSecret { get; set; }
    [JsonPropertyName("isLocked")]    public bool IsLocked { get; set; }
    [JsonPropertyName("speciality")]  public string? Speciality { get; set; }
    // Not sent by the API yet: photos can't be uploaded. ProfileAvatar shows it once it is.
    [JsonPropertyName("photoUrl")]    public string? PhotoUrl { get; set; }
}

// A therapist's profile as the owner sees it, under Settings > Security.
public class TherapistPinResponse
{
    [JsonPropertyName("profileId")]        public Guid ProfileId { get; set; }
    [JsonPropertyName("displayName")]      public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("hasSecret")]        public bool HasSecret { get; set; }
    [JsonPropertyName("mustChangeSecret")] public bool MustChangeSecret { get; set; }
    [JsonPropertyName("isLocked")]         public bool IsLocked { get; set; }
}

// An unlocked profile: its tokens, and who it is.
public class ProfileSessionResponse
{
    [JsonPropertyName("accessToken")]      public string AccessToken { get; set; } = string.Empty;
    [JsonPropertyName("refreshToken")]     public string RefreshToken { get; set; } = string.Empty;
    [JsonPropertyName("keepSignedIn")]     public bool KeepSignedIn { get; set; }
    [JsonPropertyName("profileId")]        public Guid ProfileId { get; set; }
    [JsonPropertyName("displayName")]      public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("role")]             public string Role { get; set; } = string.Empty;
    [JsonPropertyName("therapistId")]      public Guid? TherapistId { get; set; }
    [JsonPropertyName("mustChangeSecret")] public bool MustChangeSecret { get; set; }
}

public enum UnlockStatus
{
    Unlocked,
    WrongSecret,
    Locked,
    NotSet,
    // Not six digits, so the API didn't count it as an attempt.
    Malformed,
    Failed
}

// Session is set only when Status is Unlocked.
public record UnlockResponse(UnlockStatus Status, ProfileSessionResponse? Session = null);
