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

        // A therapist's, to tell the tiles apart. Null for an owner.
        public string? Speciality { get; set; }

        // When the profile's photo last changed; null without one. The panel puts it in the
        // photo's URL, so each version is cached on its own.
        public DateTime? PhotoUpdatedAt { get; set; }
    }

    public class ProfilePhotoContentDto
    {
        public string ContentType { get; set; } = string.Empty;
        public byte[] Content { get; set; } = [];
    }

    // A therapist's profile as the owner manages it, under Settings > Security.
    public class TherapistPinDto
    {
        public Guid ProfileId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public bool HasSecret { get; set; }

        // The PIN is one the owner chose, so the therapist still has to replace it.
        public bool MustChangeSecret { get; set; }
        public bool IsLocked { get; set; }
    }

    public class ResetPinDto
    {
        public required string TemporaryPin { get; set; }
    }

    public enum RemoveOwnerOutcome
    {
        Ok,
        // Also a therapist's profile: those end with the therapist.
        NotFound,
        Yourself,
        LastOwner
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

    public class ChangeSecretDto
    {
        // The PIN or password in use now, a temporary one included.
        public required string CurrentSecret { get; set; }
        public required string NewSecret { get; set; }

        // This device's profile session. The new one lasts as long as this one would have.
        public required string RefreshToken { get; set; }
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

    public enum ChangeSecretOutcome
    {
        Ok,
        // The current one is wrong. Counts towards the lockout; the ones below don't.
        WrongSecret,
        Locked,
        // Not 6 digits, or not a password of the right length.
        InvalidSecret,
        // A PIN that is too easy to guess.
        WeakSecret,
        SameSecret,
        // Signed out, or the PIN or password was changed somewhere else meanwhile.
        SessionOver
    }

    // Session is set only when Outcome is Ok.
    public record ChangeSecretResult(ChangeSecretOutcome Outcome, ProfileSessionDto? Session = null);
}
