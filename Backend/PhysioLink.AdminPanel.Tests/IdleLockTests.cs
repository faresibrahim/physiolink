using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// The idle lock on shared devices: where the timer runs, and what its ping does.
public class IdleLockTests
{
    [Theory]
    [InlineData("Therapist", "/Patients")]
    [InlineData("Owner", "/Dashboard")]
    public async Task A_shared_device_gets_the_idle_timer(string role, string page)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var html = await panel.Browser.GetStringAsync(page);

        Assert.Contains("id=\"plIdle\"", html);
        Assert.Contains("data-idle-seconds=\"600\"", html);
        Assert.Contains("/js/idle.js", html);
    }

    [Fact]
    public async Task A_device_that_keeps_you_signed_in_does_not_lock()
    {
        using var panel = await Panel.UnlockedAsync("Therapist", keep: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.DoesNotContain("plIdle", html);
        Assert.DoesNotContain("/js/idle.js", html);
    }

    [Fact]
    public async Task The_picker_has_no_timer_because_nobody_is_unlocked()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        var html = await panel.Browser.GetStringAsync("/profiles");

        Assert.DoesNotContain("plIdle", html);
    }

    [Fact]
    public async Task The_page_that_replaces_a_temporary_PIN_locks_too()
    {
        using var panel = await Panel.UnlockedAsync("Therapist", temporary: true);

        var html = await panel.Browser.GetStringAsync("/profiles/change-secret");

        Assert.Contains("id=\"plIdle\"", html);
    }

    [Fact]
    public async Task The_ping_refreshes_the_profile_so_the_API_counts_it_as_used()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        Assert.Equal(HttpStatusCode.NoContent, (await panel.KeepAliveAsync()).StatusCode);

        Assert.Single(panel.Api.Calls("profiles/refresh"));
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/Patients")).StatusCode);
    }

    [Fact]
    public async Task The_ping_works_while_the_PIN_is_still_a_temporary_one()
    {
        using var panel = await Panel.UnlockedAsync("Therapist", temporary: true);

        Assert.Equal(HttpStatusCode.NoContent, (await panel.KeepAliveAsync("/profiles/change-secret")).StatusCode);
    }

    [Fact]
    public async Task The_ping_says_401_once_the_session_has_ended()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        Assert.Equal(HttpStatusCode.Unauthorized, (await panel.KeepAliveAsync(afterPage: () => panel.Api.End("profile"))).StatusCode);
    }

    [Fact]
    public async Task The_ping_needs_an_unlocked_profile()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await panel.KeepAliveAsync("/profiles")).StatusCode);
    }
}
