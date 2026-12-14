namespace PhysioLink.AdminPanel.Services;

// Which of the two sign-ins ran out.
public enum SessionKind
{
    // The unlocked profile. The clinic login may still be fine, so: back to the picker.
    Profile,
    // The clinic's shared login: back to the login page.
    Clinic
}

// Thrown by ApiClient when the access token is rejected (401) and the refresh
// token can no longer produce a new one — i.e. that session is genuinely gone.
// Caught by SessionExpiredExceptionFilter, which clears it and sends the user to
// the picker or the login page instead of silently rendering an empty view.
public class SessionExpiredException(SessionKind kind) : Exception($"The {kind} session has expired.")
{
    public SessionKind Kind { get; } = kind;
}
