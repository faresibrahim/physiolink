using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// The pending appointment requests: the Requests page's queue, as the current profile sees
// it (a therapist only their own patients'). Never the whole queue: totals, how they split,
// and one page of at most five. That page also goes to the panel as cards (a
// RequestQueueProposal) with Accept and Reject on each and "Show 5 more", which the panel
// fetches itself with the same filter. Nothing here decides a request.
public class ListAppointmentRequestsTool(IAdminAppointmentService appointments, AssistantProposals proposals) : IAssistantTool
{
    public const int PageSize = 5;
    private const int MaxNameLength = 100;

    public ToolDefinition Definition { get; } = new(
        Name: "list_appointment_requests",
        Description:
            "Pending appointment requests from patients (new bookings and requests to move a session), soonest " +
            "first. Returns total, the split by day and by therapist, and at most 5 requests starting at offset. " +
            "The user sees these 5 as cards with Accept and Reject buttons, and can load more on the cards, so " +
            "answer with the total and how it splits; don't repeat each request, and never try to list every request. " +
            "Use day and therapist to narrow it when the user asks ('tomorrow's', 'Mayra's'). " +
            "rescheduleFrom is set when the patient asks to move a confirmed session from that time. " +
            "Use nextOffset only when the user asks for more.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "day": { "type": "string", "description": "Optional: only requests on this day, YYYY-MM-DD." },
            "therapist": { "type": "string", "description": "Optional: only requests for this therapist, by name." },
            "offset": { "type": "integer", "description": "Optional: how many requests to skip, from nextOffset." }
          }
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        DateOnly? day = null;
        string? therapistQuery = null;
        var offset = 0;
        if (input.ValueKind == JsonValueKind.Object)
        {
            if (input.TryGetProperty("day", out var d) && d.ValueKind != JsonValueKind.Null)
            {
                if (d.ValueKind != JsonValueKind.String
                    || !DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    return "Error: 'day' must be in YYYY-MM-DD format.";
                day = parsed;
            }
            if (input.TryGetProperty("therapist", out var t) && t.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(t.GetString()))
            {
                therapistQuery = t.GetString()!.Trim();
                if (therapistQuery.Length > MaxNameLength)
                    return $"Error: 'therapist' must be at most {MaxNameLength} characters.";
            }
            if (input.TryGetProperty("offset", out var o) && o.ValueKind != JsonValueKind.Null)
            {
                if (o.ValueKind != JsonValueKind.Number || !o.TryGetInt32(out offset) || offset < 0)
                    return "Error: 'offset' must be a whole number, 0 or more.";
            }
        }

        // Already scoped to the clinic and, for a therapist, their own patients.
        var all = await appointments.GetRequestsAsync(null, ct);
        var requests = all
            .Select(r => (Request: r, Local: ClinicTime.ToLocal(r.ScheduledAt)))
            .ToList();

        if (day is { } onDay)
            requests = requests.Where(r => DateOnly.FromDateTime(r.Local) == onDay).ToList();

        string? therapistMatch = null;
        if (therapistQuery != null)
        {
            // Match against the therapists who have requests in view: names only, nothing else.
            var names = requests.Select(r => r.Request.TherapistName).Distinct().ToList();
            var found = NameMatching.Find(names, n => n, therapistQuery, max: 10);
            if (found.Kind == NameMatching.MatchKind.None)
                return JsonSerializer.Serialize(new
                {
                    therapistMatch = "None",
                    total = 0,
                    note = "No pending request is for a therapist with that name.",
                    therapistsWithRequests = names
                });
            therapistMatch = found.Kind.ToString();
            requests = requests.Where(r => found.Items.Contains(r.Request.TherapistName)).ToList();
        }

        var page = requests.Skip(offset).Take(PageSize).ToList();
        var next = offset + page.Count;

        var cards = page.Count > 0 && proposals.TryAdd(new RequestQueueProposal(
            Total: requests.Count,
            Requests: page.Select(r => Card(r.Request)).ToList(),
            Remaining: requests.Count - next,
            Day: day is { } d0 ? Day(d0) : null,
            TherapistIds: therapistMatch == null
                ? null
                : requests.Select(r => r.Request.TherapistId).Distinct().ToList()));

        return JsonSerializer.Serialize(new
        {
            total = requests.Count,
            therapistMatch,
            byDay = requests
                .GroupBy(r => DateOnly.FromDateTime(r.Local))
                .OrderBy(g => g.Key)
                .Select(g => new { day = Day(g.Key), weekday = g.Key.DayOfWeek.ToString(), count = g.Count() }),
            byTherapist = requests
                .GroupBy(r => r.Request.TherapistName)
                .OrderByDescending(g => g.Count())
                .Select(g => new { therapist = g.Key, count = g.Count() }),
            offset,
            shownAsCards = cards,
            nextOffset = next < requests.Count ? next : (int?)null,
            // The patient's note is left out: it is the patient's own text, not something to act on.
            requests = page.Select(r => new
            {
                appointmentId = r.Request.AppointmentId,
                patient = r.Request.PatientName,
                therapist = r.Request.TherapistName,
                day = Day(DateOnly.FromDateTime(r.Local)),
                time = r.Local.ToString("HH:mm", CultureInfo.InvariantCulture),
                type = r.Request.Type,
                rescheduleFrom = r.Request.RescheduleFrom is { } from
                    ? ClinicTime.ToLocal(from).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                    : null
            })
        });
    }

    public static RequestCard Card(AppointmentRequestQueueDto r) => new(
        r.AppointmentId,
        r.PatientName,
        r.TherapistName,
        DateTime.SpecifyKind(r.ScheduledAt, DateTimeKind.Utc),
        r.RescheduleFrom is { } from ? DateTime.SpecifyKind(from, DateTimeKind.Utc) : null);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
