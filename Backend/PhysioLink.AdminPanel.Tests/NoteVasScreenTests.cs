using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The pain line reads out a decimal on forms marked per mm, and whole numbers on forms
// with a step (initial_assessment v5): in the editor, on screen and in print.
public class NoteVasScreenTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000001");
    private static readonly Guid NoteId = Guid.Parse("d0000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData(null, 60, "6.0 / 10", "step=\"1\"")]
    [InlineData(10, 60, "6 / 10", "step=\"10\"")]
    [InlineData(10, 100, "10 / 10", "step=\"10\"")]
    public async Task Reads_out_the_mark_as_the_form_asks(int? step, int mark, string shown, string lineStep)
    {
        using var editor = await PanelAsync(step, mark, "Draft");
        var edit = await editor.Browser.GetStringAsync($"/ClinicalNote/Edit/{NoteId}");
        Assert.Contains($">{shown}</output>", edit);
        Assert.Contains(lineStep, edit);

        using var signed = await PanelAsync(step, mark, "Signed");
        Assert.Contains(shown, await signed.Browser.GetStringAsync($"/ClinicalNote/Details/{NoteId}"));
        Assert.Contains(shown, await signed.Browser.GetStringAsync($"/ClinicalNote/Print/{NoteId}"));
    }

    private static async Task<Panel> PanelAsync(int? step, int mark, string status)
    {
        var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Test", lastName = "Patient", username = "test.patient", phoneNumber = "0599000000",
            diagnosis = "Test fixture", isActive = true, therapistId = FakeApi.TherapistId,
            exercises = Array.Empty<object>(), appointments = Array.Empty<object>()
        };
        panel.Api.Bodies[$"GET /api/v1/admin/clinical-notes/{NoteId}"] = new
        {
            clinicalNoteId = NoteId, patientId = PatientId, therapistId = FakeApi.TherapistId, therapistName = "Tala Therapist",
            noteType = "InitialAssessment", templateKey = "test", templateVersion = 1, visitDate = "2026-12-10", status,
            content = JsonSerializer.SerializeToElement(new { pain = mark }), addenda = Array.Empty<object>()
        };
        panel.Api.Bodies["GET /api/v1/admin/clinical-note-templates/test/versions/1"] = new
        {
            key = "test", version = 1, noteType = "InitialAssessment", titleEn = "Initial assessment", titleAr = "تقييم",
            sections = new object[]
            {
                new { key = "subjective", titleEn = "Subjective", titleAr = "ذاتي", fields = new object[]
                    { new { key = "pain", type = "vas", labelEn = "VAS Scale", labelAr = "الألم", min = 0, max = 100, step } } }
            }
        };
        return panel;
    }
}
