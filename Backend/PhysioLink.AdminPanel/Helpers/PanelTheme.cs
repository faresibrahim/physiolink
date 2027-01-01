namespace PhysioLink.AdminPanel.Helpers;

// Light or dark panel, remembered per browser like the language. Without a choice it is light.
public static class PanelTheme
{
    public const string Light = "light";
    public const string Dark = "dark";
    public const string Device = "device";

    public const string CookieName = "pl.theme";

    public static string Current(HttpRequest request) =>
        request.Cookies[CookieName] is Dark or Device ? request.Cookies[CookieName]! : Light;

    // <html data-theme>. Null leaves the attribute out: light, or for the page's own
    // script to fill in when it follows the device (_ThemeScript).
    public static string? Attribute(HttpRequest request) =>
        Current(request) == Dark ? Dark : null;

    // One year, first-party, survives sign-out.
    public static void Remember(HttpResponse response, string? theme, bool secure)
    {
        response.Cookies.Append(CookieName, theme is Dark or Device ? theme : Light, new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            IsEssential = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = secure,
            Path = "/"
        });
    }
}
