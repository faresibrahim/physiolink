using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Helpers;

// The picture of a profile, shown by Views/Shared/_ProfileAvatar.cshtml: the uploaded photo
// if there is one, otherwise a face js/avatars.js draws from the profile's id. The id never
// changes and says nothing about the person, so neither does what is drawn from it.
public record ProfileAvatar(Guid Seed, string? PhotoUrl)
{
    private const int Tones = 4;

    // Which background goes behind it (.pp-avatar[data-tone]): always the same for one profile.
    public int Tone => Seed.ToByteArray().Sum(b => b) % Tones;

    public static ProfileAvatar For(ProfileSummaryResponse profile) => new(profile.ProfileId, profile.PhotoUrl);
}
