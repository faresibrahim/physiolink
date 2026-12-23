using System.Net;
using System.Text.RegularExpressions;
using PhysioLink.AdminPanel.Helpers;

namespace PhysioLink.AdminPanel.Tests;

// "Send reminder" on the patient page: once a day, therapists only.
public class ExerciseReminderButtonTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000001");
    private static readonly string PageUrl = $"/Patients/Detail/{PatientId}";
    private static readonly string SendUrl = $"/Patients/SendExerciseReminder/{PatientId}";
    private static readonly string ApiPath = $"admin/patients/{PatientId}/exercise-reminder";

    [Fact]
    public async Task Button_can_be_used_until_a_reminder_was_sent_today()
    {
        using var panel = await PanelAsync();
        Assert.DoesNotContain("disabled", await ButtonAsync(panel));

        SetPatient(panel, sentOn: DateOnly.FromDateTime(ClinicTime.Today).AddDays(-1));
        Assert.DoesNotContain("disabled", await ButtonAsync(panel));

        SetPatient(panel, sentOn: DateOnly.FromDateTime(ClinicTime.Today));
        var button = await ButtonAsync(panel);
        Assert.Contains("disabled", button);
        Assert.Contains("Reminder sent today", button);
    }

    [Fact]
    public async Task No_button_for_the_owner_an_inactive_patient_or_without_active_exercises()
    {
        using var owner = await PanelAsync("Owner");
        Assert.Empty(await ButtonAsync(owner));

        using var panel = await PanelAsync();
        SetPatient(panel, isActive: false);
        Assert.Empty(await ButtonAsync(panel));
        SetPatient(panel, status: "Paused");
        Assert.Empty(await ButtonAsync(panel));
    }

    [Fact]
    public async Task Sending_calls_the_api_and_says_so()
    {
        using var panel = await PanelAsync();

        var response = await panel.PostAsync(PageUrl, SendUrl);

        Assert.Equal(PageUrl, response.Location());
        Assert.Equal("POST", Assert.Single(panel.Api.Calls(ApiPath)).Method);
        Assert.Contains("Reminder sent to the patient", await panel.Browser.GetStringAsync(PageUrl));
    }

    [Fact]
    public async Task A_refusal_shows_the_apis_reason()
    {
        using var panel = await PanelAsync();
        panel.Api.Replies[$"POST /api/v1/{ApiPath}"] = (HttpStatusCode.Conflict, new { message = "A reminder was already sent today." });

        await panel.PostAsync(PageUrl, SendUrl);

        Assert.Contains("A reminder was already sent today.", await panel.Browser.GetStringAsync(PageUrl));
    }

    [Fact]
    public async Task The_owner_cant_post_it()
    {
        using var panel = await PanelAsync("Owner");

        await panel.PostAsync(PageUrl, SendUrl);

        Assert.Empty(panel.Api.Calls(ApiPath));
    }

    private static async Task<Panel> PanelAsync(string role = "Therapist")
    {
        var panel = await Panel.UnlockedAsync(role);
        SetPatient(panel);
        return panel;
    }

    private static void SetPatient(Panel panel, DateOnly? sentOn = null, bool isActive = true, string status = "Active") =>
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Test", lastName = "Patient", username = "test.patient",
            phoneNumber = "0599000000", diagnosis = "Test fixture", isActive, therapistReminderSentOn = sentOn,
            exercises = new[] { new { exerciseAssignmentId = Guid.NewGuid(), exerciseId = Guid.NewGuid(), exerciseName = "Bridge", sets = 3, reps = 10, durationMinutes = 5, status } },
            appointments = Array.Empty<object>()
        };

    // The button inside the reminder form, or "" when the page has none.
    private static async Task<string> ButtonAsync(Panel panel)
    {
        var html = await panel.Browser.GetStringAsync(PageUrl);
        Assert.Contains("Assigned Exercises", html);
        return Regex.Match(html, $"action=\"{Regex.Escape(SendUrl)}\".*?(<button.*?</button>)", RegexOptions.Singleline).Groups[1].Value;
    }
}
