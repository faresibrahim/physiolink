using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.ViewModels;

// The picker (therapists) and the management page (owners): the tiles to choose from.
public class ProfilePickerViewModel
{
    public List<ProfileSummaryResponse> Profiles { get; set; } = [];

    // The API call failed: show a retry message instead of "no profiles".
    public bool LoadFailed { get; set; }
}

// The inside of one tile: the profile, the line under the name, and what to say when it has
// no PIN or password yet.
public record ProfileTileViewModel(ProfileSummaryResponse Profile, string? Detail, string NotSetNote);

// Body of POST /profiles/change-secret (JSON, from the PIN pad or the password form).
public class ChangeSecretForm
{
    public string? CurrentSecret { get; set; }
    public string? NewSecret { get; set; }
}

// Body of POST /profiles/{id}/unlock (JSON, from the PIN pad or the password form).
public class UnlockProfileForm
{
    public string? Secret { get; set; }
    public bool KeepSignedIn { get; set; }
}
