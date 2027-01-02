using System.Net;
using System.Text.RegularExpressions;

namespace PhysioLink.AdminPanel.Tests;

// Who gets which page, and where everyone else is sent.
public class PageAccessTests
{
    private static readonly string[] OwnerPages =
        ["/", "/Dashboard", "/Dashboard/Activity", "/Therapists", "/Therapists/Detail/" + Id, "/Settings", "/Settings/Security"];

    private static readonly string[] SharedPages =
        ["/Patients", "/Appointments", "/Appointments/Requests", "/Appointments/History", "/Exercises", "/Settings/Language", "/Settings/Appearance", "/Settings/Profile"];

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
    public async Task Every_tile_has_the_physiotherapist_icon_and_only_a_profile_with_a_photo_shows_it()
    {
        using var panel = new Panel();
        await panel.LoginAsync();

        var html = await panel.Browser.GetStringAsync("/profiles");
        Assert.Equal(2, Regex.Matches(html, "class=\"pp-avatar-icon\"").Count);
        Assert.DoesNotContain($"/profiles/{FakeApi.TherapistProfileId}/photo", html);

        panel.Api.HasPhoto = true;
        html = await panel.Browser.GetStringAsync("/profiles");
        Assert.Equal(2, Regex.Matches(html, "class=\"pp-avatar-icon\"").Count);
        Assert.Matches($"<img src=\"/profiles/{FakeApi.TherapistProfileId}/photo\\?v=\\d+\" alt=\"\" />", html);
        Assert.DoesNotContain($"/profiles/{FakeApi.LockedProfileId}/photo", html);
        Assert.DoesNotContain("dicebear", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_photo_is_served_to_the_clinic_login_and_kept_by_the_browser()
    {
        using var panel = new Panel();
        Assert.Equal("/Auth/Login", (await panel.GetAsync($"/profiles/{FakeApi.TherapistProfileId}/photo")).Location());
        await panel.LoginAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await panel.GetAsync($"/profiles/{FakeApi.TherapistProfileId}/photo")).StatusCode);

        panel.Api.HasPhoto = true;
        var photo = await panel.GetAsync($"/profiles/{FakeApi.TherapistProfileId}/photo?v=1");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/jpeg", photo.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FakeApi.PhotoBytes, await photo.Content.ReadAsByteArrayAsync());
        Assert.Contains("immutable", photo.Headers.CacheControl?.ToString());
        Assert.Equal("nosniff", photo.Headers.GetValues("X-Content-Type-Options").Single());
        // Asked for with the clinic login, not a profile.
        Assert.StartsWith("access-clinic", panel.Api.Calls($"profiles/{FakeApi.TherapistProfileId}/photo").Last().Token);
    }

    [Theory]
    [InlineData("Therapist")]
    [InlineData("Owner")]
    public async Task Any_profile_sets_and_removes_its_own_photo_in_settings(string role)
    {
        using var panel = await Panel.UnlockedAsync(role);

        var page = await panel.Browser.GetStringAsync("/Settings/Profile");
        Assert.Contains("Profile photo", page);
        Assert.Contains("href=\"/Settings/Profile\"", page);
        Assert.Contains("pp-avatar-icon", page);
        Assert.DoesNotContain("name=\"RemoveProfilePhoto\"", page);

        var upload = await panel.PostFileAsync("/Settings/Profile", "/Settings/UploadProfilePhoto", FakeApi.PhotoBytes);
        Assert.Equal("/Settings/Profile", upload.Location());
        var put = panel.Api.Calls("profiles/me/photo").Single(c => c.Method == "PUT");
        Assert.StartsWith($"access-profile|{role}", put.Token);

        panel.Api.HasPhoto = role == "Therapist";
        page = await panel.Browser.GetStringAsync("/Settings/Profile");
        if (role == "Therapist") Assert.Contains("RemoveProfilePhoto", page);

        var remove = await panel.PostAsync("/Settings/Profile", "/Settings/RemoveProfilePhoto");
        Assert.Equal("/Settings/Profile", remove.Location());
        Assert.Single(panel.Api.Calls("profiles/me/photo"), c => c.Method == "DELETE");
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
        // The PIN is asked for in a dialog over the tiles, closed until one is chosen.
        Assert.Contains("<div class=\"modal-overlay\" id=\"pinModal\" role=\"dialog\"", picker);

        var management = await (await panel.GetAsync("/profiles/management")).Content.ReadAsStringAsync();
        Assert.Contains("Olfat Owner", management);
        Assert.DoesNotContain("Tala Therapist", management);
    }
}
