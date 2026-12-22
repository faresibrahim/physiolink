using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Services;

// Whether the clinic has the assistant on (the owner's switch on Settings), for the
// layout's assistant button. The layout runs on every page, so the answer is kept for a
// minute per profile instead of asking the API each time. Turning it on can take that
// long to reach other profiles; turning it off can too, but the API refuses at once.
public class AssistantSwitch
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(1);

    private readonly ApiClient _apiClient;
    private readonly IMemoryCache _cache;

    public AssistantSwitch(ApiClient apiClient, IMemoryCache cache)
    {
        _apiClient = apiClient;
        _cache = cache;
    }

    // False when it can't be read: no button beats a button that only errors.
    public async Task<bool> IsOnAsync(ClaimsPrincipal user)
    {
        if (Key(user) is not { } key) return false;
        if (_cache.TryGetValue(key, out bool on)) return on;

        ClinicSettingsResponse? settings;
        try
        {
            settings = await _apiClient.GetClinicSettingsAsync();
        }
        catch (SessionExpiredException)
        {
            // The layout draws this after the page itself, too late to redirect: the next
            // click does that.
            return false;
        }
        if (settings == null) return false;

        _cache.Set(key, settings.AssistantEnabled, KeepFor);
        return settings.AssistantEnabled;
    }

    // After the owner changes the switch, so their own pages follow straight away.
    public void Forget(ClaimsPrincipal user)
    {
        if (Key(user) is { } key) _cache.Remove(key);
    }

    private static string? Key(ClaimsPrincipal user) =>
        user.FindFirst(PanelUser.ProfileIdClaim)?.Value is { } profileId ? "assistant-switch:" + profileId : null;
}
