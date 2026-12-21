using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// The dashboard's numbers, including each therapist's workload. The dashboard is the
// Owner's, so this tool is too: only offered to the Owner, and it checks again when it runs.
public class GetClinicOverviewTool(IAdminDashboardService dashboard, ICurrentClinicService current) : IAssistantTool
{
    private const int MaxNameLength = 100;

    public IReadOnlyCollection<string>? Roles { get; } = [ProfileRoles.Owner];

    public ToolDefinition Definition { get; } = new(
        Name: "get_clinic_overview",
        Description:
            "The clinic dashboard: patients, therapists, active exercises, appointments today, booked and open " +
            "one-hour slots for today and the next 6 days, how many patients with exercises logged one in the last " +
            "7 days, their average effort rating (1 to 10), and per active therapist their active patients, booked " +
            "sessions and open slots over the same 7 days. Use it for questions about the clinic as a whole or " +
            "about a therapist's workload. Give 'therapist' to look at one therapist; names match in Arabic or " +
            "English. If therapistMatch is 'Similar', say which name you found; if several therapists come back, " +
            "ask which one.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "therapist": { "type": "string", "description": "Optional: a therapist's name, to show only them." }
          }
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The tool list is not a security boundary: the dashboard endpoint is Owner only.
        if (current.GetCurrentRole() != ProfileRoles.Owner)
            return "Error: only the clinic owner can see the clinic overview and other therapists' workload.";

        string? therapistQuery = null;
        if (input.ValueKind == JsonValueKind.Object && input.TryGetProperty("therapist", out var t)
            && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
        {
            therapistQuery = t.GetString()!.Trim();
            if (therapistQuery.Length > MaxNameLength)
                return $"Error: 'therapist' must be at most {MaxNameLength} characters.";
        }

        var headline = await dashboard.GetAsync();
        var insights = await dashboard.GetInsightsAsync();

        var therapists = insights.Therapists;
        string? therapistMatch = null;
        if (therapistQuery != null)
        {
            var found = NameMatching.Find(therapists, x => $"{x.FirstName} {x.LastName}", therapistQuery);
            if (found.Kind == NameMatching.MatchKind.None)
                return JsonSerializer.Serialize(new
                {
                    therapistMatch = "None",
                    note = "No active therapist has that name. Therapists on leave are not listed.",
                    activeTherapists = therapists.Select(x => $"{x.FirstName} {x.LastName}")
                });
            therapistMatch = found.Kind.ToString();
            therapists = found.Items.ToList();
        }

        return JsonSerializer.Serialize(new
        {
            today = ClinicTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            patients = headline.PatientCount,
            therapists = headline.TherapistCount,
            activeExercises = headline.ActiveAssignmentCount,
            appointmentsToday = headline.AppointmentsToday,
            patientsWithExercises = insights.PatientsWithExercises,
            patientsExercisingLast7Days = insights.PatientsExercising,
            averageEffortLast7Days = insights.AverageEffort is { } effort ? Math.Round(effort, 1) : (double?)null,
            next7Days = insights.Week.Select(d => new
            {
                day = d.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                weekday = d.Day.DayOfWeek.ToString(),
                booked = d.Booked,
                open = d.Open
            }),
            therapistMatch,
            workloadNext7Days = therapists.Select(x => new
            {
                therapist = $"{x.FirstName} {x.LastName}",
                speciality = x.Speciality,
                activePatients = x.PatientCount,
                bookedSessions = x.Booked,
                openSlots = x.Open
            })
        });
    }
}
