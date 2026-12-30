using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Services;

// Whether the clinic has the assistant on (the owner's switch on Settings) and whether it
// has a voice, for the layout's assistant button and pane. The layout runs on every page, so the answer is kept for a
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

    private record State(bool On, bool Speaks);
    private static readonly State Off = new(false, false);

    // False when it can't be read: no button beats a button that only errors.
    public async Task<bool> IsOnAsync(ClaimsPrincipal user) => (await ReadAsync(user)).On;

    // Whether the API can read answers aloud.
    public async Task<bool> SpeaksAsync(ClaimsPrincipal user) => (await ReadAsync(user)).Speaks;

    private async Task<State> ReadAsync(ClaimsPrincipal user)
    {
        if (Key(user) is not { } key) return Off;
        if (_cache.TryGetValue(key, out State? known) && known is not null) return known;

        ClinicSettingsResponse? settings;
        try
        {
            settings = await _apiClient.GetClinicSettingsAsync();
        }
        catch (SessionExpiredException)
        {
            // The layout draws this after the page itself, too late to redirect: the next
            // click does that.
            return Off;
        }
        if (settings == null) return Off;

        return _cache.Set(key, new State(settings.AssistantEnabled, settings.AssistantSpeaks), KeepFor);
    }

    // After the owner changes the switch, so their own pages follow straight away.
    public void Forget(ClaimsPrincipal user)
    {
        if (Key(user) is { } key) _cache.Remove(key);
    }

    private static string? Key(ClaimsPrincipal user) =>
        user.FindFirst(PanelUser.ProfileIdClaim)?.Value is { } profileId ? "assistant-switch:" + profileId : null;
}
