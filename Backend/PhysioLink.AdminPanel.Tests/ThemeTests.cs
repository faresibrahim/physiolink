using System.Net;
using System.Text.RegularExpressions;

namespace PhysioLink.AdminPanel.Tests;

// Settings > Appearance: light, dark or the device's own, remembered per browser.
public class ThemeTests
{
    private const string Page = "/Settings/Appearance";

    private static bool IsDark(string html) => Regex.IsMatch(html, "<html[^>]* data-theme=\"dark\"");
    private static bool FollowsDevice(string html) => html.Contains("prefers-color-scheme: dark");
    private static string Chosen(string html) =>
        Assert.Single(Regex.Matches(html, "name=\"theme\" value=\"(\\w+)\" checked")).Groups[1].Value;

    [Theory]
    [InlineData("Owner")]
    [InlineData("Therapist")]
    public async Task The_panel_is_light_until_someone_chooses(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var html = await panel.Browser.GetStringAsync(Page);

        Assert.False(IsDark(html));
        Assert.False(FollowsDevice(html));
        Assert.Equal("light", Chosen(html));
    }

    [Theory]
    [InlineData("dark", true, false)]
    [InlineData("device", false, true)]
    [InlineData("light", false, false)]
    [InlineData("\"><script>", false, false)]
    public async Task The_choice_applies_to_the_next_page(string theme, bool dark, bool followsDevice)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var saved = await panel.PostAsync(Page, "/Settings/SetAppearance", ("theme", theme));

        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Equal(Page, saved.Location());
        var html = await panel.Browser.GetStringAsync("/Patients");
        Assert.Equal(dark, IsDark(html));
        Assert.Equal(followsDevice, FollowsDevice(html));
        Assert.Equal(theme is "dark" or "device" ? theme : "light", Chosen(await panel.Browser.GetStringAsync(Page)));
    }

    [Fact]
    public async Task It_stays_after_logging_out()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        await panel.PostAsync(Page, "/Settings/SetAppearance", ("theme", "dark"));

        await panel.PostAsync(Page, "/Auth/Logout");

        Assert.True(IsDark(await panel.Browser.GetStringAsync("/Auth/Login")));
    }
}
