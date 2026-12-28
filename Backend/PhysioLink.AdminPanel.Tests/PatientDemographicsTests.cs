using System.Net;
using System.Text.Json;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Tests;

// The optional date of birth, gender and address: the patient forms send them to the API, and
// the printed report shows the first two in the patient box.
public class PatientDemographicsTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000001");
    private static readonly Guid NoteId = Guid.Parse("d0000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData("1985-06-15", "2024-06-14", 38)]
    [InlineData("1985-06-15", "2024-06-15", 39)]
    [InlineData("2000-02-29", "2025-02-27", 24)]
    [InlineData("2000-02-29", "2025-02-28", 25)]
    [InlineData("2024-01-01", "2024-01-01", 0)]
    [InlineData("2024-01-02", "2024-01-01", null)]
    public void Age_is_whole_years_on_the_given_day(string born, string day, int? expected) =>
        Assert.Equal(expected, PatientDemographics.AgeOn(DateOnly.Parse(born), DateOnly.Parse(day)));

    [Theory]
    [InlineData("InitialAssessment")]
    [InlineData("SoapNote")]
    public async Task Report_shows_date_of_birth_with_the_age_at_the_visit_and_gender(string noteType)
    {
        using var panel = await PrintablePanelAsync(noteType, "1985-06-15", "Female");

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Print/{NoteId}");

        Assert.Contains("<dt>Date of birth</dt>", html);
        Assert.Contains("15/06/1985", html);
        Assert.Contains("(Age 38)", html);
        Assert.Contains("<dt>Gender</dt><dd>Female</dd>", html);
    }

    [Theory]
    [InlineData("InitialAssessment")]
    [InlineData("SoapNote")]
    public async Task Report_leaves_out_what_is_not_recorded(string noteType)
    {
        using var panel = await PrintablePanelAsync(noteType, null, null);

        var html = await panel.Browser.GetStringAsync($"/ClinicalNote/Print/{NoteId}");

        Assert.Contains("rp-patient-name", html);
        Assert.DoesNotContain("Date of birth", html);
        Assert.DoesNotContain("Gender", html);
    }

    [Fact]
    public async Task Patient_page_shows_them_and_prefills_the_edit_dialog()
    {
        using var panel = await PrintablePanelAsync("SoapNote", "1985-06-15", "Female");

        var html = await panel.Browser.GetStringAsync($"/Patients/Detail/{PatientId}");

        Assert.Contains("15/06/1985", html);
        Assert.Contains("value=\"1985-06-15\"", html);
        Assert.Matches("<option value=\"Female\" selected(=\"selected\")?>", html);
        Assert.DoesNotMatch("<option value=\"Male\" selected", html);
    }

    [Fact]
    public async Task Forms_send_them_to_the_api()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        await panel.PostAsync("/Patients", "/Patients/Create", Form(("DateOfBirth", "1985-06-15"), ("Gender", "Male")));
        await panel.PostAsync("/Patients", $"/Patients/Edit/{PatientId}", Form(("DateOfBirth", ""), ("Gender", "")));

        using var created = Sent(panel, "admin/patients", "POST");
        Assert.Equal("1985-06-15", created.RootElement.GetProperty("dateOfBirth").GetString());
        Assert.Equal("Male", created.RootElement.GetProperty("gender").GetString());

        // Left empty, they are cleared rather than sent as empty strings.
        using var edited = Sent(panel, $"admin/patients/{PatientId}", "PUT");
        Assert.Equal(JsonValueKind.Null, edited.RootElement.GetProperty("dateOfBirth").ValueKind);
        Assert.Equal(JsonValueKind.Null, edited.RootElement.GetProperty("gender").ValueKind);
    }

    [Fact]
    public async Task Address_shows_on_the_patient_page_and_prefills_both_edit_dialogs()
    {
        using var panel = await PrintablePanelAsync("SoapNote", null, null, "12 Test Street");

        var html = await panel.Browser.GetStringAsync($"/Patients/Detail/{PatientId}");
        var json = await panel.Browser.GetStringAsync($"/Patients/GetById/{PatientId}");

        Assert.Matches("<p class=\"info-label\">Address</p>\\s*<p class=\"info-value\"><bdi>12 Test Street</bdi></p>", html);
        Assert.Matches("<input[^>]*name=\"Address\"[^>]*value=\"12 Test Street\"", html);
        Assert.Equal("12 Test Street", JsonDocument.Parse(json).RootElement.GetProperty("address").GetString());
    }

    [Fact]
    public async Task Address_is_sent_when_filled_in_and_never_required()
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        await panel.PostAsync("/Patients", "/Patients/Create", Form(("Address", "12 Test Street")));
        await panel.PostAsync("/Patients", $"/Patients/Edit/{PatientId}", Form(("Address", "")));

        using var created = Sent(panel, "admin/patients", "POST");
        Assert.Equal("12 Test Street", created.RootElement.GetProperty("address").GetString());
        using var edited = Sent(panel, $"admin/patients/{PatientId}", "PUT");
        Assert.Equal(JsonValueKind.Null, edited.RootElement.GetProperty("address").ValueKind);
    }

    [Theory]
    [InlineData("1899-12-31")]
    [InlineData("2999-01-01")]
    public async Task An_impossible_date_of_birth_never_reaches_the_api(string date)
    {
        using var panel = await Panel.UnlockedAsync("Therapist");

        var create = await panel.PostAsync("/Patients", "/Patients/Create", Form(("DateOfBirth", date)));
        var edit = await panel.PostAsync("/Patients", $"/Patients/Edit/{PatientId}", Form(("DateOfBirth", date)));

        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.DoesNotContain(panel.Api.Calls("admin/patients"), c => c.Method == "POST");
        Assert.DoesNotContain(panel.Api.Calls($"admin/patients/{PatientId}"), c => c.Method == "PUT");
    }

    private static (string, string)[] Form(params (string, string)[] extra) =>
    [
        ("FirstName", "Test"), ("LastName", "Patient"), ("Username", "test.patient"),
        ("PhoneNumber", "0599000000"), ("Diagnosis", "Test fixture"), .. extra
    ];

    private static JsonDocument Sent(Panel panel, string path, string method) =>
        JsonDocument.Parse(panel.Api.Calls(path).Single(c => c.Method == method).Body);

    private static async Task<Panel> PrintablePanelAsync(string noteType, string? dateOfBirth, string? gender, string? address = null)
    {
        var panel = await Panel.UnlockedAsync("Therapist");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Test", lastName = "Patient", username = "test.patient",
            phoneNumber = "0599000000", diagnosis = "Test fixture", isActive = true, dateOfBirth, gender, address,
            exercises = Array.Empty<object>(), appointments = Array.Empty<object>()
        };
        panel.Api.Bodies[$"GET /api/v1/admin/clinical-notes/{NoteId}"] = new
        {
            clinicalNoteId = NoteId, patientId = PatientId, therapistId = FakeApi.TherapistId,
            therapistName = "Tala Therapist", noteType, templateKey = "test", templateVersion = 1,
            visitDate = "2024-03-01", status = "Draft", content = new { }
        };
        panel.Api.Bodies["GET /api/v1/admin/clinical-note-templates/test/versions/1"] = new
        {
            key = "test", version = 1, noteType, sections = Array.Empty<object>()
        };
        return panel;
    }
}
