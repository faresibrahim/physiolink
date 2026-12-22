using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// How a patient is doing with their exercises: the patient progress page, trimmed. The
// progress service checks the patient through the clinic and therapist filters first, so a
// patient out of scope is "not found", like the page's 404.
public class GetPatientProgressTool(IPatientProgressService progress) : IAssistantTool
{
    private const int Weeks = 4;
    private const int Logs = 5;

    public ToolDefinition Definition { get; } = new(
        Name: "get_patient_progress",
        Description:
            "How one patient is doing with their home exercises: this week's done and due counts, active days, " +
            "average effort rating (the patient's own 1 to 10 rating of how hard it felt) against last week, " +
            "streaks, the last day they logged, each current exercise with sets, reps and this week's done/due, " +
            "the last 4 weeks, and their latest logs. Find the patientId with search_patients first. " +
            "Describe adherence and effort only; do not give medical advice or a diagnosis.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "patientId": { "type": "string", "description": "The patient's id from search_patients." }
          },
          "required": ["patientId"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (!input.TryGetProperty("patientId", out var idProp) || idProp.ValueKind != JsonValueKind.String
            || !Guid.TryParse(idProp.GetString(), out var patientId))
            return "Error: 'patientId' is missing or not an id. Find the patient with search_patients first.";

        var p = await progress.GetAsync(patientId, weekOffset: 0);
        if (p == null)
            return "Error: no patient with that id. Find the patient with search_patients first.";

        return JsonSerializer.Serialize(new
        {
            today = Day(p.Today),
            thisWeek = new
            {
                weekStart = Day(p.WeekStart),
                done = p.WeekDone,
                due = p.WeekDue,
                activeDays = p.WeekActiveDays,
                averageEffort = Round(p.WeekAverageRating),
                lastWeekAverageEffort = Round(p.PreviousWeekAverageRating)
            },
            currentStreakDays = p.CurrentStreak,
            longestStreakDays = p.LongestStreak,
            totalActiveDays = p.TotalActiveDays,
            lastLoggedOn = p.LastLoggedOn is { } last ? Day(last) : null,
            exercises = p.Exercises.Where(e => !e.IsRemoved).Select(e => new
            {
                name = e.ExerciseName,
                sets = e.Sets,
                reps = e.Reps,
                durationMinutes = e.DurationMinutes,
                status = e.Status,
                doneThisWeek = e.WeekDone,
                dueThisWeek = e.WeekDue
            }),
            recentWeeks = p.Weeks.OrderByDescending(w => w.WeekStart).Take(Weeks).Select(w => new
            {
                weekStart = Day(w.WeekStart),
                done = w.Done,
                due = w.Due
            }),
            latestLogs = p.RecentLogs.OrderByDescending(l => l.CompletedAt).Take(Logs).Select(l => new
            {
                exercise = l.ExerciseName,
                day = Day(l.Day),
                effort = l.Rating
            })
        });
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static double? Round(double? value) => value is { } v ? Math.Round(v, 1) : null;
}
