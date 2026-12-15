using System.Text.Json;

namespace PhysioLink.AdminPanel.Tests;

// The v3 field types on screen: behavior of symptoms (textgroup), special tests per body
// region (region_tests) and the home exercises (home_exercises), in the editor, on the
// note page and in the printed report.
public class NoteV3FieldScreenTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000011");
    private static readonly Guid NoteId = Guid.Parse("d0000000-0000-0000-0000-000000000011");

    private static object Template(string key) => new
    {
        key, version = 3, noteType = key == "soap_note" ? "SoapNote" : "InitialAssessment", titleEn = "Form", titleAr = "نموذج",
        sections = new object[]
        {
            new { key = "header", titleEn = "Referral & diagnosis", titleAr = "الإحالة", fields = new object[]
                {
                    new
                    {
                        key = "body_region", type = "multiselect", labelEn = "Body region", labelAr = "المنطقة",
                        options = new object[]
                        {
                            new { value = "shoulder", labelEn = "Shoulder", labelAr = "الكتف" },
                            new { value = "knee", labelEn = "Knee", labelAr = "الركبة" }
                        }
                    }
                } },
            new { key = "subjective", titleEn = "Subjective", titleAr = "ذاتي", fields = new object[]
                {
                    new
                    {
                        key = "symptom_behavior", type = "textgroup", labelEn = "Behavior of symptoms", labelAr = "سلوك الأعراض",
                        options = new object[]
                        {
                            new { value = "morning", labelEn = "Morning", labelAr = "الصباح" },
                            new { value = "afternoon", labelEn = "Afternoon", labelAr = "بعد الظهر" },
                            new { value = "evening", labelEn = "Evening", labelAr = "المساء" }
                        }
                    }
                } },
            new { key = "objective", titleEn = "Objective", titleAr = "موضوعي", fields = new object[]
                {
                    new
                    {
                        key = "joint_tests", type = "region_tests", labelEn = "Special tests", labelAr = "الاختبارات", groupBy = "body_region",
                        options = new object[]
                        {
                            new { value = "shoulder_neer", labelEn = "Neer test", labelAr = "اختبار نير", @group = "shoulder" },
                            new { value = "shoulder_speed", labelEn = "Speed's test", labelAr = "اختبار سبيد", @group = "shoulder" },
                            new { value = "knee_lachman", labelEn = "Lachman test", labelAr = "اختبار لاكمان", @group = "knee" }
                        }
                    }
                } },
            new { key = "plan", titleEn = "Plan", titleAr = "خطة", fields = new object[]
                {
                    new { key = "home_exercises", type = "home_exercises", labelEn = "Home exercises", labelAr = "التمارين المنزلية" }
                } }
        }
    };

    private static async Task<Panel> PanelWithNoteAsync(string status, object content)
    {
        var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Layla", lastName = "Haddad", username = "layla", phoneNumber = "0599000000",
            diagnosis = "x", isActive = true,
            exercises = new object[]
            {
                new { exerciseAssignmentId = Guid.NewGuid(), exerciseName = "Wall slide", sets = 3, reps = 10, status = "Active" }
            },
            appointments = Array.Empty<object>()
        };
        panel.Api.Bodies[$"GET /api/v1/admin/clinical-notes/{NoteId}"] = new
        {
            clinicalNoteId = NoteId, patientId = PatientId, therapistId = FakeApi.TherapistId, therapistName = "Tala Therapist",
            noteType = "InitialAssessment", templateKey = "initial_assessment", templateVersion = 3, visitDate = "2026-12-10",
            status, version = 7, updatedAt = "2026-12-10T10:00:00Z",
            content = JsonSerializer.SerializeToElement(content),
            signedAtUtc = status == "Signed" ? "2026-12-10T10:30:00Z" : null,
            signedByTherapistName = status == "Signed" ? "Tala Therapist" : null,
            addenda = Array.Empty<object>()
        };
        panel.Api.Bodies["GET /api/v1/admin/clinical-note-templates/initial_assessment/versions/3"] = Template("initial_assessment");
        return panel;
    }

    private static readonly object FilledContent = new
    {
        body_region = new[] { "shoulder" },
        symptom_behavior = new { morning = "Stiff for an hour", evening = "Eases off" },
        joint_tests = new { shoulder_neer = "positive", shoulder_speed = "negative" },
        home_exercises = new object[]
        {
            new { exercise = "Wall slide", sets = 3, reps = 10, minutes = 5, per_week = 7, per_day = 2, is_new = true },
            new { exercise = "Band row", sets = 2, reps = 12, minutes = 4, per_week = 5, per_day = (int?)null, is_new = false }
        }
    };

    [Fact]
    public async Task The_note_page_shows_the_symptom_parts_the_tests_of_each_region_and_the_home_exercises()
    {
        using var panel = await PanelWithNoteAsync("Signed", FilledContent);

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Details/{NoteId}");

        Assert.Contains("Behavior of symptoms", html);
        Assert.Contains("Stiff for an hour", html);
        Assert.Contains("Eases off", html);
        Assert.DoesNotContain(">Afternoon<", html);          // no text, no heading

        Assert.Contains("Neer test", html);
        Assert.Contains("Speed&#x27;s test", html);
        Assert.Contains("nr-pos", html);                      // a positive result stands out
        Assert.DoesNotContain("Lachman", html);               // no answer, so not listed

        Assert.Contains("Wall slide", html);
        Assert.Contains("Band row", html);
        Assert.Equal(1, html.Split("nr-new").Length - 1);     // only the exercise added since the last note
    }

    [Fact]
    public async Task The_printed_report_shows_the_same_three_fields()
    {
        using var panel = await PanelWithNoteAsync("Signed", FilledContent);

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Print/{NoteId}");

        Assert.Contains("Stiff for an hour", html);
        Assert.Contains("Neer test", html);
        Assert.Contains("rp-pos", html);
        Assert.Contains("Wall slide", html);
        Assert.Contains("Band row", html);
        Assert.DoesNotContain("Lachman", html);
    }

    [Fact]
    public async Task The_editor_has_a_box_per_part_a_group_of_tests_per_region_and_no_input_for_the_home_exercises()
    {
        using var panel = await PanelWithNoteAsync("Draft", FilledContent);

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Edit/{NoteId}");

        foreach (var part in new[] { "morning", "afternoon", "evening" })
            Assert.Contains($"data-cn-part=\"{part}\"", html);
        Assert.Contains("Stiff for an hour", html);

        Assert.Contains("data-cn-group=\"shoulder\"", html);
        Assert.Contains("data-cn-group=\"knee\"", html);
        Assert.Contains("data-cn-group-by=\"body_region\"", html);
        // Neer is positive, Lachman has no answer.
        Assert.Matches("data-cn-test=\"shoulder_neer\"[\\s\\S]*?data-result=\"positive\"\\s+aria-checked=\"true\"", html);

        // The patient's assigned exercise is listed, read-only, in the plan.
        var plan = html[html.IndexOf("data-cn-section=\"plan\"", StringComparison.Ordinal)..];
        Assert.Contains("Wall slide", plan);
        Assert.DoesNotContain("<input", plan[..plan.IndexOf("</section>", StringComparison.Ordinal)].Replace("<input type=\"hidden\"", ""));
        Assert.DoesNotContain("<textarea", plan[..plan.IndexOf("</section>", StringComparison.Ordinal)]);
    }
}
