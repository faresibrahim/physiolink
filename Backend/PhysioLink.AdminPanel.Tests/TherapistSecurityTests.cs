using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// The owner's side of therapist PINs: the Security tab, adding and removing a therapist.
public class TherapistSecurityTests
{
    private const string Security = "/Settings/Security";
    private static readonly string Id = FakeApi.TherapistProfileId.ToString();

    [Fact]
    public async Task The_security_tab_shows_each_therapists_pin()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var html = await panel.Browser.GetStringAsync(Security);

        foreach (var text in new[] { "Tala Therapist", "Temporary", "Not set", "Locked", "Reset PIN", "Set PIN" })
            Assert.Contains(text, html);
        // Unlock only where there is something to unlock.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "action=\"/Settings/UnlockTherapist\""));
    }

    [Fact]
    public async Task The_security_tab_is_in_arabic_too()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        await panel.PostAsync("/Settings/Language", "/Language/Set", ("culture", "ar-PS"));

        var html = WebUtility.HtmlDecode(await panel.Browser.GetStringAsync(Security));

        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("الأرقام السرية للمعالجين", html);
        Assert.Contains("إعادة تعيين الرقم السري", html);
    }

    [Theory]
    [InlineData("314159")]
    [InlineData("٣١٤١٥٩")]
    [InlineData("۳۱۴۱۵۹")]
    public async Task A_reset_sends_the_pin_in_western_digits(string typed)
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync(Security, "/Settings/ResetPin", ("profileId", Id), ("temporaryPin", typed));

        Assert.Equal(Security, response.Location());
        var call = Assert.Single(panel.Api.Calls($"profiles/{Id}/reset-pin"));
        Assert.Contains("\"temporaryPin\":\"314159\"", call.Body);
        var after = await panel.Browser.GetStringAsync(Security);
        Assert.Contains("Temporary PIN saved for Tala Therapist.", after);
        Assert.DoesNotContain("314159", after);
    }

    [Fact]
    public async Task A_short_pin_is_not_sent()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        await panel.PostAsync(Security, "/Settings/ResetPin", ("profileId", Id), ("temporaryPin", "12345"));

        Assert.Empty(panel.Api.Calls($"profiles/{Id}/reset-pin"));
        Assert.Contains("The PIN must be 6 digits.", await panel.Browser.GetStringAsync(Security));
    }

    [Fact]
    public async Task Unlock_is_sent_to_the_api()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync(Security, "/Settings/UnlockTherapist", ("profileId", Id));

        Assert.Equal(Security, response.Location());
        Assert.Single(panel.Api.Calls($"profiles/{Id}/unlock-account"));
    }

    [Fact]
    public async Task A_therapist_can_do_none_of_it()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        const string page = "/Settings/Language";

        foreach (var (url, fields) in new (string, (string, string)[])[]
        {
            ("/Settings/ResetPin", [("profileId", Id), ("temporaryPin", "314159")]),
            ("/Settings/UnlockTherapist", [("profileId", Id)]),
            ("/Therapists/Create", Therapist("314159")),
            ($"/Therapists/Deactivate/{FakeApi.TherapistId}", [("password", "x")])
        })
        {
            Assert.Equal((url, "/Appointments"), (url, (await panel.PostAsync(page, url, fields)).Location()));
        }

        Assert.Empty(panel.Api.Calls($"profiles/{Id}/reset-pin"));
        Assert.Empty(panel.Api.Calls($"profiles/{Id}/unlock-account"));
        Assert.Empty(panel.Api.Calls("admin/therapists"));
        Assert.Empty(panel.Api.Calls($"admin/therapists/{FakeApi.TherapistId}"));
    }

    [Fact]
    public async Task A_new_therapist_is_sent_with_the_initial_pin()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        await panel.PostAsync("/Therapists", "/Therapists/Create", Therapist("٣١٤١٥٩"));

        var call = Assert.Single(panel.Api.Calls("admin/therapists"), c => c.Method == "POST");
        Assert.Contains("\"temporaryPin\":\"314159\"", call.Body);
    }

    [Fact]
    public async Task A_new_therapist_without_a_pin_is_not_sent()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        await panel.PostAsync("/Therapists", "/Therapists/Create", Therapist(""));

        Assert.DoesNotContain(panel.Api.Calls("admin/therapists"), c => c.Method == "POST");
    }

    // A named password box is what a browser offers to save.
    [Fact]
    public async Task The_confirm_dialog_sends_the_password_from_a_hidden_field()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var html = await panel.Browser.GetStringAsync($"/Therapists/Detail/{FakeApi.TherapistId}");

        var box = System.Text.RegularExpressions.Regex.Match(html, "<input[^>]*type=\"password\"[^>]*>").Value;
        Assert.Contains("data-moves-to=\"password\"", box);
        Assert.DoesNotContain(" name=", box);
        Assert.Contains("<input type=\"hidden\" name=\"password\" />", html);
    }

    [Fact]
    public async Task A_therapist_with_patients_can_be_removed_and_the_owner_picks_where_they_go()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies["GET /api/v1/admin/patients"] = new
        {
            items = Enumerable.Range(1, 3).Select(i => new { patientId = Guid.NewGuid(), firstName = $"Patient{i}", lastName = "Test", isActive = true }).ToArray(),
            totalRecordCount = 3,
            page = 1
        };
        var detail = $"/Therapists/Detail/{FakeApi.TherapistId}";

        // The dialog says how many move and offers "unassigned" as the default.
        var html = await panel.Browser.GetStringAsync(detail);
        Assert.Contains("3 patients will be moved to", html);
        Assert.Contains("name=\"moveTo\"", html);

        var response = await panel.PostAsync(Security, $"/Therapists/Deactivate/{FakeApi.TherapistId}", ("password", "x"));

        Assert.Equal("/Therapists", response.Location());
    }

    [Fact]
    public async Task After_a_removal_the_owner_is_asked_about_the_clinic_password_once()
    {
        using var panel = await Panel.UnlockedAsync("Owner");

        var response = await panel.PostAsync(Security, $"/Therapists/Deactivate/{FakeApi.TherapistId}", ("password", "x"));

        Assert.Equal("/Therapists", response.Location());
        var list = await panel.Browser.GetStringAsync("/Therapists");
        Assert.Contains("Change the clinic login password?", list);
        Assert.Contains("/Settings/Security#clinicPassword", list);
        Assert.DoesNotContain("Change the clinic login password?", await panel.Browser.GetStringAsync("/Therapists"));
    }

    // A redeploy must not sign everyone out.
    [Fact]
    public async Task A_sign_in_survives_a_restart_only_with_the_same_keys()
    {
        var keys = Directory.CreateTempSubdirectory("panel-keys-").FullName;
        var otherKeys = Directory.CreateTempSubdirectory("panel-keys-").FullName;
        try
        {
            string cookie;
            using (var before = new Panel(keys))
            {
                await before.LoginAsync();
                var unlock = await before.UnlockAsync(FakeApi.OwnerId);
                cookie = unlock.Headers.GetValues("Set-Cookie")
                    .Last(c => c.StartsWith(".AspNetCore.Cookies=")).Split(';')[0];
            }

            using (var after = new Panel(keys))
                Assert.Equal(HttpStatusCode.OK, (await OpenWith(after, cookie)).StatusCode);

            using (var elsewhere = new Panel(otherKeys))
                Assert.Equal("/Auth/Login", (await OpenWith(elsewhere, cookie)).Location());
        }
        finally
        {
            Directory.Delete(keys, recursive: true);
            Directory.Delete(otherKeys, recursive: true);
        }
    }

    // A page that needs a profile and calls no API.
    private static Task<HttpResponseMessage> OpenWith(Panel panel, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/Settings/Language");
        request.Headers.Add("Cookie", cookie);
        return panel.Browser.SendAsync(request);
    }

    private static (string, string)[] Therapist(string pin) =>
    [
        ("FirstName", "Dana"), ("LastName", "Haddad"), ("Specialty", "Test"),
        ("PhoneNumber", "+970599300002"), ("Email", "dana@example.test"), ("InitialPin", pin)
    ];
}
