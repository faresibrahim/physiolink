namespace PhysioLink.AdminPanel.Tests;

// "by <name>" on assignments and appointment decisions, and the list of who a patient
// was assigned to.
public class AttributionDisplayTests
{
    private static readonly Guid PatientId = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    [Fact]
    public async Task Patient_page_says_who_assigned_an_exercise_and_who_moved_the_patient()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Test", lastName = "Patient", username = "test.patient",
            phoneNumber = "0599000000", diagnosis = "Test fixture", isActive = true,
            exercises = new[]
            {
                new { exerciseAssignmentId = Guid.NewGuid(), exerciseId = Guid.NewGuid(), exerciseName = "Bridge",
                      sets = 3, reps = 10, durationMinutes = 5, status = "Active", assignedByName = "Ada Therapist" },
                new { exerciseAssignmentId = Guid.NewGuid(), exerciseId = Guid.NewGuid(), exerciseName = "Squat",
                      sets = 3, reps = 10, durationMinutes = 5, status = "Active", assignedByName = (string?)null }
            },
            appointments = Array.Empty<object>(),
            therapistHistory = new[]
            {
                new { fromTherapistName = "Ada Therapist", toTherapistName = "Ben Therapist", changedByName = "Olive Owner",
                      changedAtUtc = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc) }
            }
        };

        var html = await panel.Browser.GetStringAsync($"/Patients/Detail/{PatientId}");

        Assert.Contains("by Ada Therapist", html);
        Assert.Equal(1, html.Split("by Ada Therapist").Length - 1);   // the unattributed one says nothing
        Assert.Contains("Therapist history", html);
        Assert.Contains("Ben Therapist", html);
        Assert.Contains("by Olive Owner", html);
    }

    [Fact]
    public async Task Patient_page_has_no_history_card_when_the_patient_was_never_moved()
    {
        using var panel = await Panel.UnlockedAsync("Owner");
        panel.Api.Bodies[$"GET /api/v1/admin/patients/{PatientId}"] = new
        {
            patientId = PatientId, firstName = "Test", lastName = "Patient", username = "test.patient",
            phoneNumber = "0599000000", diagnosis = "Test fixture", isActive = true,
            exercises = Array.Empty<object>(), appointments = Array.Empty<object>()
        };

        var html = await panel.Browser.GetStringAsync($"/Patients/Detail/{PatientId}");

        Assert.DoesNotContain("Therapist history", html);
    }
}
