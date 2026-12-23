using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhysioLink.AdminPanel.Tests;

// The body illustration (body_map, initial_assessment v4): clickable in the editor, and
// only the views with something highlighted on the note page and the printed report.
public class NoteBodyMapScreenTests
{
    private static readonly Guid PatientId = Guid.NewGuid();
    private static readonly Guid NoteId = Guid.NewGuid();

    private static async Task<string> PageAsync(string path, string status, string[] highlighted)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Layla", lastName = "Haddad", username = "layla", phoneNumber = "0599000000",
            diagnosis = "x", isActive = true, exercises = Array.Empty<object>(), appointments = Array.Empty<object>()
        };
        panel.Api.Bodies[$"GET /api/v1/admin/clinical-notes/{NoteId}"] = new
        {
            clinicalNoteId = NoteId, patientId = PatientId, therapistId = FakeApi.TherapistId, therapistName = "Tala Therapist",
            noteType = "InitialAssessment", templateKey = "initial_assessment", templateVersion = 4, visitDate = "2026-12-10",
            status, version = 7, updatedAt = "2026-12-10T10:00:00Z",
            content = JsonSerializer.SerializeToElement(new { body_map = highlighted }),
            signedAtUtc = status == "Signed" ? "2026-12-10T10:30:00Z" : null,
            signedByTherapistName = status == "Signed" ? "Tala Therapist" : null,
            addenda = Array.Empty<object>()
        };
        panel.Api.Bodies["GET /api/v1/admin/clinical-note-templates/initial_assessment/versions/4"] = new
        {
            key = "initial_assessment", version = 4, noteType = "InitialAssessment", titleEn = "Initial assessment", titleAr = "تقييم",
            sections = new object[]
            {
                new { key = "header", titleEn = "Referral & diagnosis", titleAr = "الإحالة", fields = new object[]
                    {
                        new
                        {
                            key = "body_map", type = "body_map", labelEn = "Affected muscles / areas", labelAr = "العضلات",
                            options = new object[]
                            {
                                new { value = "biceps_right", labelEn = "Biceps brachii (right)", labelAr = "ذات الرأسين (يمين)" },
                                new { value = "erector_spinae_left", labelEn = "Erector spinae (left)", labelAr = "الناصبة (يسار)" }
                            }
                        }
                    } }
            }
        };
        return await panel.Browser.GetStringAsync($"/ClinicalNote/{path}/{NoteId}");
    }

    private static int Lit(string html) => Regex.Matches(html, "class=\"bodymap-(muscle|area) is-on\"").Count;

    [Fact]
    public async Task The_editor_shows_every_view_with_the_saved_muscles_lit()
    {
        var html = await PageAsync("Edit", "Draft", ["biceps_right"]);

        Assert.Contains("data-cn-type=\"body_map\"", html);
        Assert.Equal(4, Regex.Matches(html, "class=\"bodymap-view\"").Count);
        Assert.Equal(2, Lit(html)); // front and right side
        Assert.Matches("<option value=\"biceps_right\" selected", html);
        Assert.DoesNotMatch("<option value=\"erector_spinae_left\" selected", html);
    }

    [Theory]
    [InlineData("Details")]
    [InlineData("Print")]
    public async Task The_signed_note_shows_only_the_views_with_something_highlighted(string page)
    {
        var html = await PageAsync(page, "Signed", ["biceps_right"]);

        Assert.Equal(2, Regex.Matches(html, "class=\"bodymap-view\"").Count);
        Assert.Equal(2, Lit(html));
        Assert.Contains("Biceps brachii (right)", html);
        Assert.DoesNotContain("Erector spinae", html);
    }

    [Fact]
    public async Task Nothing_highlighted_shows_no_illustration()
    {
        Assert.DoesNotContain("bodymap-view", await PageAsync("Details", "Signed", []));
    }
}
