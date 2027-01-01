using System.Text.RegularExpressions;

namespace PhysioLink.AdminPanel.Tests;

// The waiting requests are counted in the sidebar on every page; the dashboard lists them too.
public class DashboardLoadTests
{
    private const string Requests = "admin/appointments/requests";

    private static async Task<Panel> WithTwoRequestsAsync()
    {
        var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies["GET /api/v1/" + Requests] = new[] { 1, 2 }.Select(n => new
        {
            appointmentId = Guid.NewGuid(), patientName = "Patient " + n, therapistName = "Tala Therapist",
            scheduledAt = DateTime.UtcNow.AddDays(n), requestedAt = DateTime.UtcNow, status = "Requested"
        }).ToArray();
        return panel;
    }

    private static string SidebarCount(string html) =>
        Regex.Match(html, "class=\"[^\"]*menu-badge[^\"]*\"[^>]*>\\s*(\\d+)").Groups[1].Value;

    [Theory]
    [InlineData("/Dashboard", "document")]
    [InlineData("/Dashboard", null)]
    [InlineData("/Exercises", "document")]   // as browsers open a page: fetched with its data
    [InlineData("/Exercises", null)]         // fetched when the sidebar is drawn
    public async Task The_requests_are_fetched_once_and_counted_in_the_sidebar(string page, string? fetchDest)
    {
        using var panel = await WithTwoRequestsAsync();
        if (fetchDest != null) panel.Browser.DefaultRequestHeaders.Add("Sec-Fetch-Dest", fetchDest);
        var before = panel.Api.Calls(Requests).Count;

        var html = await panel.Browser.GetStringAsync(page);

        Assert.Equal(1, panel.Api.Calls(Requests).Count - before);
        Assert.Equal("2", SidebarCount(html));
    }

    [Theory]
    [InlineData("/profiles/a0000000-0000-0000-0000-000000000002/photo")]
    [InlineData("/Dashboard/Activity")]
    public async Task What_is_not_a_page_does_not_fetch_them(string url)
    {
        using var panel = await WithTwoRequestsAsync();
        var before = panel.Api.Calls(Requests).Count;

        await panel.FetchAsync(url);

        Assert.Equal(before, panel.Api.Calls(Requests).Count);
    }

    [Fact]
    public async Task A_session_that_ended_still_leads_to_the_profiles()
    {
        using var panel = await WithTwoRequestsAsync();
        panel.Browser.DefaultRequestHeaders.Add("Sec-Fetch-Dest", "document");
        panel.Api.End("profile");

        Assert.Equal("/profiles", (await panel.GetAsync("/Patients")).Location());
    }

    [Fact]
    public async Task An_expired_token_is_refreshed_once_for_all_the_dashboards_calls()
    {
        using var panel = await WithTwoRequestsAsync();
        panel.Browser.DefaultRequestHeaders.Add("Sec-Fetch-Dest", "document");
        panel.Api.ExpireAccessTokens();
        var before = panel.Api.Calls("profiles/refresh").Count;

        var html = await panel.Browser.GetStringAsync("/Dashboard");

        Assert.Equal(1, panel.Api.Calls("profiles/refresh").Count - before);
        Assert.Equal("2", SidebarCount(html));
    }
}
