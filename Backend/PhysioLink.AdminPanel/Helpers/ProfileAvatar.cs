using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Helpers;

// The picture of a profile, shown by Views/Shared/_ProfileAvatar.cshtml: the profile's own
// photo (set in Settings > My profile) if it has one, otherwise a physiotherapist icon.
// Use that partial wherever a profile's picture appears.
public record ProfileAvatar(Guid ProfileId, long? PhotoVersion)
{
    private const int Tones = 4;

    // Which pastel goes behind it (.pp-avatar[data-tone]): always the same for one profile.
    public int Tone => ProfileId.ToByteArray().Sum(b => b) % Tones;

    // The photo's last change, in ticks: it goes in the URL, so a new photo is a new URL.
    public static ProfileAvatar For(ProfileSummaryResponse profile) =>
        new(profile.ProfileId, profile.PhotoUpdatedAt?.Ticks);
}
