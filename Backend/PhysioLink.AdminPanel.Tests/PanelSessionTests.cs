using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// The two sign-ins: how each is refreshed, how each ends, and how long the browser
// keeps them.
public class PanelSessionTests
{
    private const string Id = "c0000000-0000-0000-0000-000000000001";

    private static void AssertLasts(TimeSpan expected, TimeSpan? actual)
    {
        Assert.NotNull(actual);
        Assert.InRange(actual.Value, expected - TimeSpan.FromMinutes(2), expected + TimeSpan.FromMinutes(2));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Only_a_rejected_token_refreshes(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Status[$"GET /api/v1/admin/patients/{Id}"] = status;

        Assert.Equal(HttpStatusCode.Redirect, (await panel.GetAsync($"/Patients/Detail/{Id}")).StatusCode);

        Assert.Empty(panel.Api.Calls("profiles/refresh"));
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/Patients")).StatusCode);
    }

    [Fact]
    public async Task Parallel_calls_share_one_refresh()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.ExpireAccessTokens();

        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/Appointments")).StatusCode);
        Assert.Single(panel.Api.Calls("profiles/refresh"));

        // The new tokens are the browser's now.
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/Appointments")).StatusCode);
        Assert.Single(panel.Api.Calls("profiles/refresh"));
    }

    [Fact]
    public async Task A_finished_profile_goes_to_the_picker_and_the_clinic_stays_signed_in()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.End("profile");

        var response = await panel.GetAsync("/Patients");
        Assert.Equal("/profiles", response.Location());
        Assert.Equal(TimeSpan.Zero, response.CookieLifetime("profile_token"));

        var picker = await panel.GetAsync("/profiles");
        Assert.Equal(HttpStatusCode.OK, picker.StatusCode);
        Assert.Contains("Your session has expired. Choose your profile to continue.", await picker.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_finished_profile_answers_401_to_page_scripts()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.End("profile");
        Assert.Equal(HttpStatusCode.Unauthorized, (await panel.FetchAsync($"/Patients/GetById/{Id}")).StatusCode);
    }

    [Fact]
    public async Task A_finished_clinic_login_goes_to_the_login_page()
    {
        using var panel = new Panel();
        await panel.LoginAsync();
        panel.Api.End("clinic");
        Assert.Equal("/Auth/Login", (await panel.GetAsync("/profiles")).Location());
    }

    [Fact]
    public async Task A_wrong_pin_is_sent_once_and_never_refreshes()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        var response = await panel.UnlockAsync(FakeApi.TherapistProfileId, "111111");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"wrong\"", await response.Content.ReadAsStringAsync());
        Assert.Single(panel.Api.Calls($"profiles/{FakeApi.TherapistProfileId}/unlock"));
        Assert.Empty(panel.Api.Calls("auth/refresh"));
    }

    [Fact]
    public async Task An_expired_clinic_token_is_refreshed_and_the_pin_sent_again()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        var response = await panel.UnlockAsync(FakeApi.TherapistProfileId, afterPicker: panel.Api.ExpireAccessTokens);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/Appointments", await response.Content.ReadAsStringAsync());
        Assert.Single(panel.Api.Calls("auth/refresh"));
        // The first one was turned away before the PIN check.
        Assert.Equal(2, panel.Api.Calls($"profiles/{FakeApi.TherapistProfileId}/unlock").Count);
    }

    [Fact]
    public async Task A_locked_profile_says_so()
    {
        using var panel = new Panel();
        await panel.LoginAsync();
        var response = await panel.UnlockAsync(FakeApi.LockedProfileId);
        Assert.Contains("\"locked\"", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false, false, 8, 12)]
    [InlineData(true, false, 24 * 30, 12)]
    [InlineData(false, true, 8, 24 * 30)]
    public async Task Cookies_keep_their_lifetime_after_a_refresh(bool remember, bool keep, int clinicHours, int profileHours)
    {
        using var panel = new Panel();
        var login = await panel.LoginAsync(remember);
        AssertLasts(TimeSpan.FromHours(clinicHours), login.CookieLifetime("refresh_token"));
        var unlock = await panel.UnlockAsync(FakeApi.TherapistProfileId, keep: keep);
        AssertLasts(TimeSpan.FromHours(profileHours), unlock.CookieLifetime("profile_refresh_token"));

        panel.Api.ExpireAccessTokens();
        var response = await panel.GetAsync("/Patients");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertLasts(TimeSpan.FromHours(profileHours), response.CookieLifetime("profile_token"));
        AssertLasts(TimeSpan.FromHours(profileHours), response.CookieLifetime("profile_refresh_token"));
        AssertLasts(TimeSpan.FromHours(clinicHours), response.CookieLifetime("refresh_token"));
    }

    [Fact]
    public async Task Switch_profile_ends_the_profile_and_keeps_the_clinic()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostAsync("/Patients", "/profiles/switch");

        Assert.Equal("/profiles", response.Location());
        Assert.Single(panel.Api.Calls("profiles/switch"));
        Assert.Empty(panel.Api.Calls("auth/logout"));
        Assert.Equal("/profiles", (await panel.GetAsync("/Patients")).Location());
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/profiles")).StatusCode);
    }

    [Fact]
    public async Task Log_out_ends_both_sign_ins()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.ExpireAccessTokens();

        var response = await panel.PostAsync("/Settings/Language", "/Auth/Logout");

        Assert.Equal("/Auth/Login", response.Location());
        Assert.Contains(panel.Api.Calls("profiles/switch"), c => c.Body.Contains("refresh-profile"));
        Assert.Contains(panel.Api.Calls("auth/logout"), c => c.Body.Contains("refresh-clinic"));
        foreach (var cookie in new[] { "auth_token", "refresh_token", "profile_token", "profile_refresh_token" })
            Assert.Equal(TimeSpan.Zero, response.CookieLifetime(cookie));
        Assert.Equal("/Auth/Login", (await panel.GetAsync("/profiles")).Location());
    }

    [Fact]
    public async Task Changing_the_clinic_password_keeps_the_profile_open()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync("/Settings/Security", "/Settings/ChangePassword",
            ("Password.CurrentPassword", "Old12345!"), ("Password.NewPassword", "New12345!"), ("Password.ConfirmPassword", "New12345!"));

        // The profile open here is named, so the API keeps it while ending the others.
        Assert.Contains("\"refreshToken\":\"refresh-profile|Owner|", Assert.Single(panel.Api.Calls("admin/settings/password")).Body);
        Assert.NotNull(response.CookieLifetime("auth_token"));
        Assert.Null(response.CookieLifetime("profile_token"));
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/")).StatusCode);

        // The clinic's new tokens work: the picker opens after a switch.
        await panel.PostAsync("/Patients", "/profiles/switch");
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/profiles")).StatusCode);
    }
}
