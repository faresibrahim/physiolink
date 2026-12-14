using System.Security.Claims;

namespace PhysioLink.AdminPanel.Helpers;

public static class PanelPolicies
{
    // The clinic's shared login is enough: the profile picker.
    public const string ClinicSignedIn = "ClinicSignedIn";
}

// Who is at the screen, read from the sign-in cookie: the clinic's shared login, and
// the profile unlocked on this browser (if any). It decides which page opens and what
// is shown on it. What a profile may actually do is enforced by the API.
public static class PanelUser
{
    public const string Owner = "Owner";
    public const string Therapist = "Therapist";

    public const string ProfileIdClaim = ClaimTypes.NameIdentifier;
    public const string ProfileNameClaim = "ProfileName";
    public const string TherapistIdClaim = "TherapistId";
    public const string ClinicNameClaim = "ClinicName";
    // Present while the PIN or password is one somebody else chose (TemporarySecretGate).
    public const string MustChangeSecretClaim = "MustChangeSecret";

    // How long each sign-in was meant to last, so a token refresh can keep it.
    public const string RememberClaim = "RememberMe";
    public const string KeepSignedInClaim = "KeepSignedIn";

    public static readonly string[] ProfileClaims =
        [ProfileIdClaim, ProfileNameClaim, ClaimTypes.Role, TherapistIdClaim, KeepSignedInClaim, MustChangeSecretClaim];

    public static bool HasProfile(this ClaimsPrincipal user) => user.HasClaim(c => c.Type == ProfileIdClaim);

    public static bool IsOwner(this ClaimsPrincipal user) => user.IsInRole(Owner);

    public static bool IsTherapist(this ClaimsPrincipal user) => user.IsInRole(Therapist);

    public static bool MustChangeSecret(this ClaimsPrincipal user) => user.HasClaim(MustChangeSecretClaim, "true");

    // Only therapists write clinical notes; the owner reads them.
    public static bool CanWriteNotes(this ClaimsPrincipal user) => user.IsTherapist();

    public static string ProfileName(this ClaimsPrincipal user) =>
        user.FindFirstValue(ProfileNameClaim) ?? string.Empty;

    public static string ClinicName(this ClaimsPrincipal user) =>
        user.FindFirstValue(ClinicNameClaim) ?? string.Empty;

    public static Guid? TherapistId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(TherapistIdClaim), out var id) ? id : null;

    // The role's first page: the dashboard is the owner's, so a therapist starts on
    // the appointments. Always its Index action.
    public static string HomeController(this ClaimsPrincipal user) =>
        HomeController(user.IsOwner() ? Owner : Therapist);

    public static string HomeController(string role) => role == Owner ? "Dashboard" : "Appointments";

    // "Sara Ahmad" → "SA", for the round badge next to a name. The invisible non-joiner
    // keeps two Arabic letters apart, which would otherwise run together like a word.
    public static string Initials(string? name)
    {
        var words = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var letters = words.Length > 1 ? [words[0], words[^1]] : words;
        return string.Join('\u200c', letters.Select(w => System.Globalization.StringInfo.GetNextTextElement(w))).ToUpperInvariant();
    }
}
