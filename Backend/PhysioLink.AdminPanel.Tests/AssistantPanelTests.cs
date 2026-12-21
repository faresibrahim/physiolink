using System.Net;
using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The assistant panel in the layout, and the action it posts to. The panel only
// forwards: the API answers as the unlocked profile.
public class AssistantPanelTests
{
    private const string ApiPath = "admin/assistant/messages";
    private const string ApiKey = "POST /api/v1/" + ApiPath;
    private const string ClinicGet = "GET /api/v1/admin/settings/clinic";
    private const string SwitchPath = "admin/settings/clinic/assistant";

    private static object Clinic(bool assistantEnabled) => new
    {
        name = "Test Clinic", address = "Street", phoneNumber = "+970599000000", email = "a@b.test",
        hasLogo = false, openHour = 8, closeHour = 18, assistantEnabled
    };

    [Theory]
    [InlineData("Owner")]
    [InlineData("Therapist")]
    public async Task An_unlocked_profile_has_the_assistant_on_its_pages(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.Contains("id=\"plAssistantToggle\"", html);
        Assert.Contains("id=\"plAssistant\"", html);
        Assert.Contains("/js/assistant.js", html);
    }

    [Fact]
    public async Task The_profile_picker_and_the_temporary_secret_page_have_no_assistant()
    {
        using var picker = new Panel();
        picker.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        await picker.LoginAsync();
        Assert.DoesNotContain("plAssistant", await picker.Browser.GetStringAsync("/profiles"));

        using var temporary = await Panel.UnlockedAsync("Therapist", temporary: true);
        temporary.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        Assert.DoesNotContain("plAssistant", await temporary.Browser.GetStringAsync("/profiles/change-secret"));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Therapist")]
    public async Task With_the_switch_off_there_is_no_assistant(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: false);

        var html = await panel.Browser.GetStringAsync("/Patients");

        Assert.DoesNotContain("plAssistant", html);
        Assert.DoesNotContain("/js/assistant.js", html);
    }

    [Fact]
    public async Task The_switch_is_asked_once_a_minute_not_on_every_page()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);

        await panel.Browser.GetStringAsync("/Patients");
        await panel.Browser.GetStringAsync("/Appointments");
        await panel.Browser.GetStringAsync("/Exercises");

        Assert.Single(panel.Api.Calls("admin/settings/clinic"));
    }

    [Fact]
    public async Task The_owner_sees_the_switch_on_settings_and_turning_it_on_shows_the_button_at_once()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: false);

        var settings = await panel.Browser.GetStringAsync("/Settings");
        Assert.Contains("id=\"assistantSwitch\"", settings);
        Assert.Contains("aria-checked=\"false\"", settings);
        Assert.DoesNotContain("plAssistantToggle", settings);

        panel.Api.Bodies[ClinicGet] = Clinic(assistantEnabled: true);
        var response = await panel.PostAsync("/Settings", "/Settings/UpdateAssistant", ("enabled", "true"));

        Assert.Equal("/Settings", response.Location());
        Assert.Contains("\"enabled\":true", Assert.Single(panel.Api.Calls(SwitchPath)).Body);
        // Not a minute later: the owner's own cached answer was dropped.
        var after = await panel.Browser.GetStringAsync("/Settings");
        Assert.Contains("id=\"plAssistantToggle\"", after);
        Assert.Contains("aria-checked=\"true\"", after);
        Assert.Contains("The assistant is on.", after);
    }

    [Fact]
    public async Task A_therapist_cannot_change_the_switch()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        await panel.PostAsync("/Patients", "/Settings/UpdateAssistant", ("enabled", "true"));

        Assert.Empty(panel.Api.Calls(SwitchPath));
        Assert.DoesNotContain("assistantSwitch", await panel.Browser.GetStringAsync("/Settings/Pin"));
    }

    [Fact]
    public async Task A_question_goes_to_the_api_with_the_profiles_token_and_the_reply_comes_back()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[ApiKey] = new { text = "You have 3 appointments today.", toolsUsed = new[] { "get_appointments" } };

        var response = await panel.AskAssistantAsync("  How many appointments today?  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("You have 3 appointments today.", json.RootElement.GetProperty("text").GetString());

        var call = Assert.Single(panel.Api.Calls(ApiPath));
        Assert.Contains("profile|Therapist", call.Token);
        using var sent = JsonDocument.Parse(call.Body);
        Assert.Equal("How many appointments today?", sent.RootElement.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task An_api_failure_is_a_message_the_panel_can_show(HttpStatusCode status)
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status[ApiKey] = status;

        var response = await panel.AskAssistantAsync("How many appointments today?");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("Something went wrong. Please try again.", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("too long")]
    public async Task An_empty_or_too_long_message_never_reaches_the_api(string? message)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        if (message == "too long") message = new string('a', 2001);

        var response = await panel.AskAssistantAsync(message);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(ApiPath));
    }

    [Fact]
    public async Task A_dead_profile_session_answers_401_so_the_script_can_reload()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.AskAssistantAsync("Hello", afterPage: () => panel.Api.End("profile"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Without_the_anti_forgery_token_nothing_is_sent()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.Browser.PostAsync("/Assistant/Send",
            System.Net.Http.Json.JsonContent.Create(new { message = "Hello" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(panel.Api.Calls(ApiPath));
    }
}
