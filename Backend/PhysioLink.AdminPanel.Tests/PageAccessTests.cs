using System.Net;

namespace PhysioLink.AdminPanel.Tests;

// Who gets which page, and where everyone else is sent.
public class PageAccessTests
{
    private static readonly string[] OwnerPages =
        ["/", "/Dashboard", "/Dashboard/Activity", "/Therapists", "/Therapists/Detail/" + Id, "/Settings", "/Settings/Security"];

    private static readonly string[] SharedPages =
        ["/Patients", "/Appointments", "/Appointments/Requests", "/Appointments/History", "/Exercises", "/Settings/Language"];

    private static readonly string[] TherapistPages = ["/Settings/Pin"];

    private const string Id = "c0000000-0000-0000-0000-000000000001";

    [Fact]
    public async Task Not_logged_in_goes_to_the_login_page()
    {
        using var panel = new Panel();
        foreach (var page in (string[])[.. OwnerPages, .. SharedPages, .. TherapistPages, "/profiles", "/profiles/management"])
        {
            Assert.Equal("/Auth/Login", (await panel.GetAsync(page)).Location());
            Assert.Equal(HttpStatusCode.Unauthorized, (await panel.FetchAsync(page)).StatusCode);
        }
    }

    [Fact]
    public async Task A_therapists_tile_says_their_speciality()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        var html = await panel.Browser.GetStringAsync("/profiles");

        Assert.Contains("<bdi>Sports rehab</bdi>", html);
    }

    [Fact]
    public async Task A_profile_is_drawn_from_its_id_unless_it_has_a_photo()
    {
        using var panel = new Panel();
        await panel.LoginAsync();
        var drawn = $"data-avatar-seed=\"{FakeApi.TherapistProfileId}\"";

        var html = await panel.Browser.GetStringAsync("/profiles");
        Assert.Contains(drawn, html);
        Assert.DoesNotContain("dicebear.com", html);

        panel.Api.PhotoUrl = "/photos/tala.jpg";
        html = await panel.Browser.GetStringAsync("/profiles");
        Assert.Contains("<img src=\"/photos/tala.jpg\" alt=\"\" />", html);
        Assert.DoesNotContain(drawn, html);
        Assert.Contains($"data-avatar-seed=\"{FakeApi.LockedProfileId}\"", html);
    }

    [Fact]
    public async Task Logged_in_without_a_profile_goes_to_the_picker()
    {
        using var panel = new Panel();
        Assert.Equal("/profiles", (await panel.LoginAsync()).Location());

        foreach (var page in (string[])[.. OwnerPages, .. SharedPages, .. TherapistPages, "/profiles/change-secret"])
        {
            Assert.Equal("/profiles", (await panel.GetAsync(page)).Location());
            Assert.Equal(HttpStatusCode.Unauthorized, (await panel.FetchAsync(page)).StatusCode);
        }
    }

    [Fact]
    public async Task A_therapist_is_sent_from_owner_pages_to_appointments()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        foreach (var page in OwnerPages)
        {
            Assert.Equal("/Appointments", (await panel.GetAsync(page)).Location());
            Assert.Equal(HttpStatusCode.Forbidden, (await panel.FetchAsync(page)).StatusCode);
        }
        foreach (var page in (string[])[.. SharedPages, .. TherapistPages])
            Assert.Equal((page, HttpStatusCode.OK), (page, (await panel.GetAsync(page)).StatusCode));
    }

    [Fact]
    public async Task The_owner_opens_every_page()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        foreach (var page in (string[])[.. OwnerPages.Where(p => p != "/Dashboard/Activity"), .. SharedPages])
            Assert.Equal((page, HttpStatusCode.OK), (page, (await panel.GetAsync(page)).StatusCode));
        foreach (var page in TherapistPages)
            Assert.Equal((page, "/Dashboard"), (page, (await panel.GetAsync(page)).Location()));
    }

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task A_temporary_secret_opens_only_the_page_that_replaces_it(string role)
    {
        using var panel = await Panel.UnlockedAsync(role, temporary: true);
        foreach (var page in (string[])[.. OwnerPages, .. SharedPages, .. TherapistPages, "/profiles", "/profiles/management"])
        {
            Assert.Equal((page, "/profiles/change-secret"), (page, (await panel.GetAsync(page)).Location()));
            Assert.Equal((page, HttpStatusCode.Unauthorized), (page, (await panel.FetchAsync(page)).StatusCode));
        }
        Assert.Equal(HttpStatusCode.OK, (await panel.GetAsync("/profiles/change-secret")).StatusCode);
    }

    [Fact]
    public async Task The_owner_cannot_write_clinical_notes()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        // An editing address from an old link opens the read-only page.
        Assert.Equal($"/ClinicalNote/Details/{Id}", (await panel.GetAsync($"/ClinicalNote/Edit/{Id}")).Location());

        foreach (var action in new[] { "Create", $"Save/{Id}", $"Sign/{Id}", $"Delete/{Id}", $"AddAddendum/{Id}", "Feedback" })
        {
            var response = await panel.PostAsync("/Patients", "/ClinicalNote/" + action);
            Assert.Equal((action, "/Dashboard"), (action, response.Location()));
        }
        Assert.Empty(panel.Api.Calls("admin/clinical-notes"));
    }

    [Fact]
    public async Task A_therapist_cannot_delete_a_patient()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        var response = await panel.PostAsync("/Patients", $"/Patients/Deactivate/{Id}", ("password", "anything"));
        Assert.Equal("/Appointments", response.Location());
        Assert.Empty(panel.Api.Calls("auth/verify-password"));
        Assert.Empty(panel.Api.Calls("admin/patients/" + Id));
    }

    [Fact]
    public async Task The_menu_shows_only_what_the_role_can_open()
    {
        using var therapist = await Panel.UnlockedAsync("Therapist");
        var html = await (await therapist.GetAsync("/Patients")).Content.ReadAsStringAsync();
        Assert.Contains("Tala Therapist", html);
        Assert.Contains("href=\"/Therapists/Schedule\"", html);
        Assert.DoesNotContain("href=\"/Therapists\"", html);
        Assert.DoesNotContain("href=\"/Settings\"", html);
        Assert.Contains("href=\"/Settings/Pin\"", html);
        Assert.DoesNotContain("href=\"/\"", html);
        Assert.DoesNotContain("name=\"therapistId\"", html);

        using var owner = await Panel.UnlockedAsync("Owner");
        html = await (await owner.GetAsync("/Patients")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/Therapists\"", html);
        Assert.DoesNotContain("href=\"/Therapists/Schedule\"", html);
        Assert.Contains("name=\"therapistId\"", html);
    }

    [Fact]
    public async Task The_picker_lists_therapists_and_management_lists_owners()
    {
        using var panel = new Panel();
        await panel.LoginAsync();
        var picker = await (await panel.GetAsync("/profiles")).Content.ReadAsStringAsync();
        Assert.Contains("Tala Therapist", picker);
        Assert.DoesNotContain("Olfat Owner", picker);

        var management = await (await panel.GetAsync("/profiles/management")).Content.ReadAsStringAsync();
        Assert.Contains("Olfat Owner", management);
        Assert.DoesNotContain("Tala Therapist", management);
    }
}
