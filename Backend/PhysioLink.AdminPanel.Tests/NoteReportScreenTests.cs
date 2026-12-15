using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The note on screen: summary box, contents list, lettered sections, pain strip.
public class NoteReportScreenTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000001");
    private static readonly Guid NoteId = Guid.Parse("d0000000-0000-0000-0000-000000000001");

    [Fact]
    public async Task A_signed_soap_note_shows_the_summary_contents_and_lettered_sections()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Layla", lastName = "Haddad", username = "layla", phoneNumber = "0599000000",
            diagnosis = "x", isActive = true, exercises = Array.Empty<object>(), appointments = Array.Empty<object>()
        };
        panel.Api.Bodies[$"GET /api/v1/admin/clinical-notes/{NoteId}"] = new
        {
            clinicalNoteId = NoteId, patientId = PatientId, therapistId = FakeApi.TherapistId, therapistName = "Tala Therapist",
            noteType = "SoapNote", templateKey = "test", templateVersion = 1, visitDate = "2026-12-10", status = "Signed",
            content = JsonSerializer.SerializeToElement(new { pain = 38, report = "Stairs are easier.", plan = "Add balance work." }),
            signedAtUtc = "2026-12-10T10:30:00Z", signedByTherapistName = "Tala Therapist", addenda = Array.Empty<object>()
        };
        panel.Api.Bodies["GET /api/v1/admin/clinical-note-templates/test/versions/1"] = new
        {
            key = "test", version = 1, noteType = "SoapNote",
            sections = new object[]
            {
                new { key = "subjective", titleEn = "Subjective", titleAr = "ذاتي", fields = new object[]
                    {
                        new { key = "pain", type = "vas", labelEn = "Pain today", labelAr = "الألم" },
                        new { key = "report", type = "textarea", labelEn = "Patient report", labelAr = "إفادة" }
                    } },
                new { key = "plan", titleEn = "Plan", titleAr = "خطة", fields = new object[]
                    { new { key = "plan", type = "textarea", labelEn = "Next session", labelAr = "الجلسة" } } }
            }
        };

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Details/{NoteId}");

        Assert.Contains("class=\"nr-meta\"", html);
        Assert.Contains("Layla Haddad", html);
        Assert.Contains("class=\"nr-contents\"", html);
        Assert.Contains("href=\"#sec-subjective\"", html);
        Assert.Contains(">S</span>", html);
        Assert.Contains(">P</span>", html);
        Assert.Contains("nr-pain-strip", html);
        Assert.Equal(1, html.Split("Pain today").Length - 1);   // lifted into the strip, not repeated
        Assert.Contains("Stairs are easier.", html);
    }
}
