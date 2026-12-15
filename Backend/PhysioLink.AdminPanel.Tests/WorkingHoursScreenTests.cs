using System.Net;
using System.Text.RegularExpressions;

namespace PhysioLink.AdminPanel.Tests;

// The owner's working hours on the Settings page (Clinic tab).
public class WorkingHoursScreenTests
{
    private const string Settings = "/Settings";
    private const string ClinicGet = "GET /api/v1/admin/settings/clinic";
    private const string HoursPut = "PUT /api/v1/admin/settings/clinic/hours";

    private static object Clinic(int open, int close) => new
    {
        name = "Test Clinic", address = "Street", phoneNumber = "+970599000000", email = "a@b.test",
        hasLogo = false, openHour = open, closeHour = close
    };

    // The option picked in a <select>, read from the page.
    private static string Selected(string html, string selectId)
    {
        var select = Regex.Match(html, $"<select[^>]*id=\"{selectId}\"[^>]*>(.*?)</select>", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Match(select, "<option[^>]*value=\"(\\d+)\"[^>]*selected").Groups[1].Value;
    }

    [Fact]
    public async Task The_card_shows_the_hours_the_clinic_has()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[ClinicGet] = Clinic(9, 15);

        var html = await panel.Browser.GetStringAsync(Settings);

        Assert.Contains("Working hours", html);
        Assert.Equal("9", Selected(html, "hoursOpen"));
        Assert.Equal("15", Selected(html, "hoursClose"));
        Assert.Contains("action=\"/Settings/UpdateHours\"", html);
    }

    [Fact]
    public async Task A_clinic_with_no_hours_set_shows_the_default()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var html = await panel.Browser.GetStringAsync(Settings);

        Assert.Equal("8", Selected(html, "hoursOpen"));
        Assert.Equal("18", Selected(html, "hoursClose"));
    }

    [Fact]
    public async Task Saving_sends_the_hours_and_says_so()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[HoursPut] = new { openHour = 9, closeHour = 15, withdrawnSlots = 0 };

        var response = await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", "9"), ("Hours.CloseHour", "15"));

        Assert.Equal(Settings, response.Location());
        var call = Assert.Single(panel.Api.Calls("admin/settings/clinic/hours"));
        Assert.Equal("PUT", call.Method);
        Assert.Contains("\"openHour\":9", call.Body);
        Assert.Contains("\"closeHour\":15", call.Body);
        Assert.Contains("Working hours saved.", await panel.Browser.GetStringAsync(Settings));
    }

    [Fact]
    public async Task Saving_tells_how_many_open_slots_were_withdrawn()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[HoursPut] = new { openHour = 9, closeHour = 15, withdrawnSlots = 4 };

        await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", "9"), ("Hours.CloseHour", "15"));

        Assert.Contains("Open slots outside the new hours were withdrawn (4).", await panel.Browser.GetStringAsync(Settings));
    }

    [Theory]
    [InlineData("15", "9")]
    [InlineData("9", "9")]
    public async Task A_close_that_is_not_after_the_open_is_not_sent(string open, string close)
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", open), ("Hours.CloseHour", close));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(panel.Api.Calls("admin/settings/clinic/hours"));
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("The clinic must close after it opens.", html);
        Assert.Equal(open, Selected(html, "hoursOpen")); // what was typed stays
    }

    [Theory]
    [InlineData("25", "26")]
    [InlineData("-1", "10")]
    [InlineData("8", "0")]
    public async Task Hours_outside_the_day_are_not_sent(string open, string close)
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", open), ("Hours.CloseHour", close));

        Assert.Empty(panel.Api.Calls("admin/settings/clinic/hours"));
    }

    [Fact]
    public async Task Booked_slots_outside_the_new_hours_refuse_the_change_and_say_how_many()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Replies[HoursPut] = (HttpStatusCode.Conflict, new { message = "x", code = "slots_outside_hours", slots = 3 });

        var response = await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", "10"), ("Hours.CloseHour", "14"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("fall outside these hours (3)", html);
        // The card keeps what the owner chose, so they can fix it and try again.
        Assert.Equal("10", Selected(html, "hoursOpen"));
        Assert.Equal("14", Selected(html, "hoursClose"));
    }

    [Fact]
    public async Task A_failed_save_says_so()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Status[HoursPut] = HttpStatusCode.InternalServerError;

        var response = await panel.PostAsync(Settings, "/Settings/UpdateHours", ("Hours.OpenHour", "9"), ("Hours.CloseHour", "15"));

        Assert.Contains("Could not save the working hours.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_therapist_cannot_change_the_hours()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var response = await panel.PostAsync("/Settings/Pin", "/Settings/UpdateHours", ("Hours.OpenHour", "0"), ("Hours.CloseHour", "24"));

        Assert.Equal("/Appointments", response.Location());
        Assert.Empty(panel.Api.Calls("admin/settings/clinic/hours"));
    }

    [Fact]
    public async Task The_card_is_in_arabic_too()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        await panel.PostAsync("/Settings/Language", "/Language/Set", ("culture", "ar-PS"));

        var html = WebUtility.HtmlDecode(await panel.Browser.GetStringAsync(Settings));

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("ساعات العمل", html);
        Assert.Contains("وقت الافتتاح", html);
        Assert.Contains("وقت الإغلاق", html);
        Assert.Contains("حفظ الساعات", html);
    }
}
