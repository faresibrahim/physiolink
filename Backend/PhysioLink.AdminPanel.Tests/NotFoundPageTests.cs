using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// An address with no page used to answer with an empty body: a blank screen.
public class NotFoundPageTests
{
    private const string Unknown = "/mo-nonexistent-page";

    // Not a 404: the panel asks for the sign-in first, for every address.
    [Fact]
    public async Task Someone_not_logged_in_is_sent_to_the_login_page_from_an_unknown_address()
    {
        using var panel = new Panel();

        Assert.Equal("/Auth/Login", (await panel.GetAsync(Unknown)).Location());
    }

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task An_unknown_address_shows_a_not_found_page_to_an_unlocked_profile(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var response = await panel.GetAsync(Unknown);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Page not found", html);
        Assert.Contains("href=\"/\"", html);
    }

    [Fact]
    public async Task A_page_script_asking_for_an_unknown_address_gets_the_bare_404()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.FetchAsync(Unknown);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }
}
