using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Services;

// Everything this browser keeps about being signed in, written from one place:
//  - the clinic session's tokens (the shared login; can only list and unlock profiles)
//  - the unlocked profile's tokens (used for every other API call)
//  - the sign-in cookie, encrypted, saying which clinic and profile those belong to
// Tokens never reach page scripts: the cookies are HttpOnly.
public class PanelSession
{
    public const string ClinicTokenCookie = "auth_token";
    public const string ClinicRefreshCookie = "refresh_token";
    public const string ProfileTokenCookie = "profile_token";
    public const string ProfileRefreshCookie = "profile_refresh_token";

    private static readonly TimeSpan ClinicLifetime = TimeSpan.FromHours(8);
    // The API ends a profile's session after the same times.
    private static readonly TimeSpan ProfileLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan RememberedLifetime = TimeSpan.FromDays(30);

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IWebHostEnvironment _environment;

    public PanelSession(IHttpContextAccessor httpContextAccessor, IWebHostEnvironment environment)
    {
        _httpContextAccessor = httpContextAccessor;
        _environment = environment;
    }

    private HttpContext Http => _httpContextAccessor.HttpContext!;

    public string? Read(string cookie) => _httpContextAccessor.HttpContext?.Request.Cookies[cookie];

    // The clinic login. Any profile left over from an earlier sign-in goes.
    public async Task SignInClinicAsync(string email, LoginResponse login, bool remember)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Email, email),
            new(PanelUser.ClinicNameClaim, login.ClinicName ?? string.Empty)
        };
        if (remember) claims.Add(new Claim(PanelUser.RememberClaim, "true"));

        DeleteProfileCookies();
        WriteTokens(ClinicTokenCookie, login.AccessToken!, ClinicRefreshCookie, login.RefreshToken!, ClinicCookieLifetime(remember));
        await SignInAsync(claims, remember, ClinicCookieLifetime(remember));
    }

    // Refreshed clinic tokens, for as long as the login asked for.
    public void StoreClinicTokens(string accessToken, string refreshToken) =>
        WriteTokens(ClinicTokenCookie, accessToken, ClinicRefreshCookie, refreshToken, ClinicCookieLifetime(HasFlag(PanelUser.RememberClaim)));

    // After an unlock, and after a new PIN or password, which starts a new session.
    public async Task OpenProfileAsync(ProfileSessionResponse session)
    {
        StoreProfileTokens(session);

        var claims = ClinicClaims();
        claims.Add(new Claim(PanelUser.ProfileIdClaim, session.ProfileId.ToString()));
        claims.Add(new Claim(PanelUser.ProfileNameClaim, session.DisplayName));
        claims.Add(new Claim(ClaimTypes.Role, session.Role));
        if (session.TherapistId is { } therapistId)
            claims.Add(new Claim(PanelUser.TherapistIdClaim, therapistId.ToString()));
        if (session.KeepSignedIn)
            claims.Add(new Claim(PanelUser.KeepSignedInClaim, "true"));
        if (session.MustChangeSecret)
            claims.Add(new Claim(PanelUser.MustChangeSecretClaim, "true"));

        // The sign-in cookie must outlive the profile, or "keep me signed in" would
        // still end with the clinic login.
        var remembered = session.KeepSignedIn || HasFlag(PanelUser.RememberClaim);
        await SignInAsync(claims, remembered, remembered ? RememberedLifetime : ProfileLifetime);
    }

    // Refreshed profile tokens, for as long as the unlock asked for. The clinic's
    // cookies are renewed along with them: nothing else touches those while a profile
    // is open, and they would run out in the middle of a working day.
    public void StoreProfileTokens(ProfileSessionResponse session)
    {
        WriteTokens(ProfileTokenCookie, session.AccessToken, ProfileRefreshCookie, session.RefreshToken,
            session.KeepSignedIn ? RememberedLifetime : ProfileLifetime);

        if (Read(ClinicTokenCookie) is { Length: > 0 } access && Read(ClinicRefreshCookie) is { Length: > 0 } refresh)
            StoreClinicTokens(access, refresh);
    }

    // Back to the picker. The clinic stays signed in.
    public async Task CloseProfileAsync()
    {
        DeleteProfileCookies();
        var remember = HasFlag(PanelUser.RememberClaim);
        await SignInAsync(ClinicClaims(), remember, ClinicCookieLifetime(remember));
    }

    public async Task SignOutAsync()
    {
        DeleteProfileCookies();
        Http.Response.Cookies.Delete(ClinicTokenCookie);
        Http.Response.Cookies.Delete(ClinicRefreshCookie);
        await Http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    private static TimeSpan ClinicCookieLifetime(bool remember) => remember ? RememberedLifetime : ClinicLifetime;

    private bool HasFlag(string claim) => Http.User.HasClaim(claim, "true");

    private List<Claim> ClinicClaims() =>
        Http.User.Claims.Where(c => !PanelUser.ProfileClaims.Contains(c.Type)).ToList();

    private Task SignInAsync(IEnumerable<Claim> claims, bool persistent, TimeSpan lifetime) =>
        Http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            new AuthenticationProperties
            {
                IsPersistent = persistent,
                ExpiresUtc = DateTimeOffset.UtcNow.Add(lifetime)
            });

    private void WriteTokens(string accessCookie, string accessToken, string refreshCookie, string refreshToken, TimeSpan lifetime)
    {
        var options = new CookieOptions
        {
            HttpOnly = true,
            Secure   = !_environment.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Expires  = DateTimeOffset.UtcNow.Add(lifetime)
        };
        Http.Response.Cookies.Append(accessCookie, accessToken, options);
        Http.Response.Cookies.Append(refreshCookie, refreshToken, options);
    }

    private void DeleteProfileCookies()
    {
        Http.Response.Cookies.Delete(ProfileTokenCookie);
        Http.Response.Cookies.Delete(ProfileRefreshCookie);
    }
}
