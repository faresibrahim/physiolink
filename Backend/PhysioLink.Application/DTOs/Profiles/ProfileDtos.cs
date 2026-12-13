namespace PhysioLink.Application.DTOs.Profiles
{
    // One tile on the profile picker.
    public class ProfileSummaryDto
    {
        public Guid ProfileId { get; set; }
        public string DisplayName { get; set; } = string.Empty;

        // One of ProfileRoles.
        public string Role { get; set; } = string.Empty;

        // False until someone sets a PIN or password; it can't be unlocked before that.
        public bool HasSecret { get; set; }
        public bool IsLocked { get; set; }
    }

    public class UnlockProfileDto
    {
        // A therapist's PIN or an owner's password.
        public required string Secret { get; set; }

        // Only for someone's own device.
        public bool KeepSignedIn { get; set; }
    }

    // An unlocked profile: the tokens, and who they belong to.
    public class ProfileSessionDto
    {
        public string AccessToken { get; set; } = string.Empty;
        public string RefreshToken { get; set; } = string.Empty;
        public bool KeepSignedIn { get; set; }

        public Guid ProfileId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public Guid? TherapistId { get; set; }

        // Still on a PIN or password chosen by someone else.
        public bool MustChangeSecret { get; set; }
    }

    public enum UnlockOutcome
    {
        Ok,
        // Also the answer for a profile that doesn't exist.
        WrongSecret,
        Locked,
        NotSet,
        // Not 6 digits, so it can't be a PIN. Doesn't count as an attempt.
        MalformedPin
    }

    // Session is set only when Outcome is Ok.
    public record UnlockResult(UnlockOutcome Outcome, ProfileSessionDto? Session = null);
}
