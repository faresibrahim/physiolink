using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// Replacing one's own PIN or management password: forced, when somebody else chose it,
// and from Settings.
public class ChangeSecretTests
{
    private const string ForcedPage = "/profiles/change-secret";

    [Theory]
    [InlineData("Therapist", "/Appointments")]
    [InlineData("Owner", "/")]
    public async Task Replacing_a_temporary_one_opens_the_panel(string role, string home)
    {
        using var panel = await Panel.UnlockedAsync(role, temporary: true);

        var response = await panel.ChangeSecretAsync(ForcedPage);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"\"redirectUrl\":\"{home}\"", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/Patients")).StatusCode);
        // Nothing left to replace.
        Assert.Equal(home, (await panel.GetAsync(ForcedPage)).Location());
    }

    [Theory]
    [InlineData("Therapist", "/Settings/Pin")]
    [InlineData("Owner", "/Settings/Security")]
    public async Task Changing_it_in_settings_returns_there_and_stays_signed_in(string role, string page)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var response = await panel.ChangeSecretAsync(page);

        Assert.Contains($"\"redirectUrl\":\"{page}\"", await response.Content.ReadAsStringAsync());
        var after = await panel.GetAsync(page);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Contains("Your other devices will ask for the new one.", await after.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false, 12)]
    [InlineData(true, 24 * 30)]
    public async Task The_new_session_lasts_as_long_as_the_old_one(bool keep, int hours)
    {
        using var panel = await Panel.UnlockedAsync("Therapist", keep: keep, temporary: true);
        var lifetime = (await panel.ChangeSecretAsync(ForcedPage)).CookieLifetime("profile_refresh_token");
        Assert.NotNull(lifetime);
        Assert.InRange(lifetime.Value, TimeSpan.FromHours(hours) - TimeSpan.FromMinutes(2), TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(2));
    }

    [Theory]
    [InlineData("wrong_secret")]
    [InlineData("locked")]
    [InlineData("invalid_secret")]
    [InlineData("weak_secret")]
    [InlineData("same_secret")]
    public async Task A_refusal_says_why_and_changes_nothing(string code)
    {
        using var panel = await Panel.UnlockedAsync("Therapist", temporary: true);
        panel.Api.ChangeRefusal = code;

        var response = await panel.ChangeSecretAsync(ForcedPage);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"code\":\"{code}\"", await response.Content.ReadAsStringAsync());
        Assert.Equal(ForcedPage, (await panel.GetAsync("/Patients")).Location());
    }

    [Fact]
    public async Task An_expired_token_is_refreshed_and_the_newest_refresh_token_sent()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.ChangeSecretAsync("/Settings/Pin", afterPage: panel.Api.ExpireAccessTokens);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var calls = panel.Api.Calls("profiles/me/secret");
        Assert.Equal(2, calls.Count);
        Assert.NotEqual(calls[0].Body, calls[1].Body);
    }

    [Fact]
    public async Task A_finished_session_answers_401()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var response = await panel.ChangeSecretAsync("/Settings/Pin", afterPage: () => panel.Api.End("profile"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Without_the_anti_forgery_token_nothing_is_sent()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var response = await panel.Browser.PostAsync(ForcedPage,
            new StringContent("{\"currentSecret\":\"246802\",\"newSecret\":\"135791\"}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls("profiles/me/secret"));
    }

    [Fact]
    public async Task With_a_temporary_one_you_can_still_leave()
    {
        using var panel = await Panel.UnlockedAsync("Therapist", temporary: true);

        Assert.Equal(HttpStatusCode.Redirect, (await panel.PostAsync(ForcedPage, "/Language/Set", ("culture", "ar-PS"))).StatusCode);
        Assert.Contains("dir=\"rtl\"", await (await panel.GetAsync(ForcedPage)).Content.ReadAsStringAsync());

        Assert.Equal("/profiles", (await panel.PostAsync(ForcedPage, "/profiles/switch")).Location());
        Assert.Single(panel.Api.Calls("profiles/switch"));
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/profiles")).StatusCode);

        await panel.UnlockAsync(FakeApi.TherapistProfileId);
        Assert.Equal("/Auth/Login", (await panel.PostAsync(ForcedPage, "/Auth/Logout")).Location());
    }

    [Fact]
    public async Task A_secret_that_became_temporary_meanwhile_leads_back_to_the_picker()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.TemporarySecret = true;
        panel.Api.ExpireAccessTokens();

        Assert.Equal("/profiles", (await panel.GetAsync("/Patients")).Location());

        await panel.UnlockAsync(FakeApi.TherapistProfileId);
        Assert.Equal(ForcedPage, (await panel.GetAsync("/Patients")).Location());
    }
}
