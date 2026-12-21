using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// "Add an opening on Thursday at 12" and "close Thursday 9 to 1". Both write nothing:
// they read the therapist's week (the schedule page's grid, which checks the therapist is
// in this clinic and that a therapist asks only about their own) and check what the slot
// endpoints would refuse or ignore, then add one card for that day. Only the user's
// Confirm calls POST or DELETE admin/therapists/{id}/slots, hour by hour.
public sealed class ProposeOpeningsTool(
    IAdminSlotService slots, IAdminTherapistService therapists, ICurrentClinicService current, AssistantProposals proposals)
    : OpeningsTool(OpeningsProposal.Open, slots, therapists, current, proposals);

public sealed class ProposeCloseOpeningsTool(
    IAdminSlotService slots, IAdminTherapistService therapists, ICurrentClinicService current, AssistantProposals proposals)
    : OpeningsTool(OpeningsProposal.Close, slots, therapists, current, proposals);

public abstract class OpeningsTool(
    string action,
    IAdminSlotService slots,
    IAdminTherapistService therapists,
    ICurrentClinicService current,
    AssistantProposals proposals) : IAssistantTool
{
    private const int MaxNameLength = 100;
    // More than any clinic has, so the list can be read in one go.
    private const int MaxTherapists = 200;

    private bool Opening => action == OpeningsProposal.Open;

    public ToolDefinition Definition => new(
        Name: Opening ? "propose_openings" : "propose_close_openings",
        Description: (Opening
            ? "Prepares opening bookable hours (empty slots patients can request) on one day. "
            : "Prepares closing open hours (removing empty slots) on one day. A slot with a patient's request or " +
              "booking cannot be closed. ") +
            "Nothing is saved: the user sees one card for the day and presses Confirm. hours are whole clinic-time " +
            "hours, each the start of a one-hour slot: 'at 12 pm' is [12]; '9 to 1' is [9, 10, 11, 12]. One call per " +
            "day. A therapist manages only their own hours: leave out therapist. The owner must name the therapist. " +
            "Afterwards tell the user the card is ready. Never say the hours are " + (Opening ? "open." : "closed."),
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "day": { "type": "string", "description": "The day, YYYY-MM-DD." },
            "hours": { "type": "array", "items": { "type": "integer" }, "description": "Start hours, 0-23, clinic time." },
            "therapist": { "type": "string", "description": "Only when the owner asks: the therapist's name." }
          },
          "required": ["day", "hours"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (input.ValueKind != JsonValueKind.Object
            || !input.TryGetProperty("day", out var d) || d.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return "Error: 'day' must be in YYYY-MM-DD format.";

        if (!input.TryGetProperty("hours", out var h) || h.ValueKind != JsonValueKind.Array || h.GetArrayLength() is 0 or > 24)
            return "Error: 'hours' must be a list of 1 to 24 whole hours.";
        var hours = new SortedSet<int>();
        foreach (var item in h.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var hour) || hour is < 0 or > 23)
                return "Error: each hour must be a whole number from 0 to 23, for example 12 for 12:00.";
            hours.Add(hour);
        }

        string? therapistQuery = null;
        if (input.TryGetProperty("therapist", out var t) && t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
        {
            therapistQuery = t.GetString()!.Trim();
            if (therapistQuery.Length > MaxNameLength)
                return $"Error: 'therapist' must be at most {MaxNameLength} characters.";
        }

        var (therapist, refusal) = await FindTherapistAsync(therapistQuery);
        if (therapist is null) return refusal!;
        var therapistName = $"{therapist.FirstName} {therapist.LastName}";

        var today = DateOnly.FromDateTime(ClinicTime.Today);
        if (day < today)
            return $"Error: {Day(day)} is in the past.";

        // The schedule page's week. Null when the therapist isn't this profile's to manage.
        var weekStart = day.AddDays(-((7 + (day.DayOfWeek - DayOfWeek.Monday)) % 7));
        var grid = await slots.GetWeekGridAsync(therapist.TherapistId, weekStart.ToDateTime(TimeOnly.MinValue));
        if (grid is null)
            return "Error: no therapist with that name.";

        var outside = hours.Where(x => !ClinicOperatingHours.Contains(grid.OpenHour, grid.CloseHour, x)).ToList();
        if (outside.Count > 0)
            return $"Error: {Times(outside)} {(outside.Count == 1 ? "is" : "are")} outside the clinic's hours, " +
                   $"{Time(grid.OpenHour)} to {Time(grid.CloseHour)}. Slots can start from {Time(grid.OpenHour)} " +
                   $"to {Time(grid.CloseHour - 1)}. The owner sets the hours on Settings.";

        var dayIndex = day.DayNumber - weekStart.DayNumber;
        var cells = grid.Cells.Where(c => c.DayIndex == dayIndex && hours.Contains(c.Hour)).ToDictionary(c => c.Hour);

        var past = hours.Where(x => cells[x].ScheduledAt <= DateTime.UtcNow).ToList();
        if (past.Count > 0)
            return $"Error: {Times(past)} today {(past.Count == 1 ? "has" : "have")} already passed.";

        // Grid states: Empty, or the slot's status (Available, Requested, Booked).
        var empty = hours.Where(x => cells[x].State == "Empty").ToList();
        var free = hours.Where(x => cells[x].State == "Available").ToList();
        var taken = hours.Where(x => cells[x].State is not ("Empty" or "Available")).ToList();

        List<int> chosen;
        if (Opening)
        {
            chosen = empty;
            if (chosen.Count == 0)
                return $"Error: {Times(hours)} {(hours.Count == 1 ? "is" : "are")} already open on {Day(day)}. Nothing to open.";
        }
        else
        {
            chosen = free;
            if (chosen.Count == 0)
                return taken.Count > 0
                    ? $"Error: {Times(taken)} on {Day(day)} {(taken.Count == 1 ? "has" : "have")} a patient's request or booking, " +
                      "so it stays open. Decide or cancel that appointment first. Nothing to close."
                    : $"Error: {Times(hours)} {(hours.Count == 1 ? "is" : "are")} not open on {Day(day)}. Nothing to close.";
        }

        var proposal = new OpeningsProposal(
            therapist.TherapistId,
            therapistName,
            action,
            Day(day),
            chosen.Select(x => new OpeningHour(x, DateTime.SpecifyKind(cells[x].ScheduledAt, DateTimeKind.Utc))).ToList());
        if (!proposals.TryAdd(proposal))
            return $"Error: at most {AssistantProposals.Max} cards per answer. Ask the user to confirm these first.";

        return JsonSerializer.Serialize(new
        {
            proposed = true,
            saved = false,
            action,
            therapist = therapistName,
            day = Day(day),
            weekday = day.DayOfWeek.ToString(),
            hours = chosen.Select(Time),
            // Left off the card, so tell the user.
            alreadyOpen = Opening ? hours.Except(chosen).Select(Time) : null,
            notOpen = Opening ? null : empty.Select(Time),
            hasRequestOrBooking = Opening ? null : taken.Select(Time),
            clinicHours = $"{Time(grid.OpenHour)}-{Time(grid.CloseHour)}",
            note = "Nothing is saved until the user presses Confirm on the card."
        });
    }

    // A therapist: themselves, and only themselves. The owner: one therapist by name.
    private async Task<(TherapistDto? Therapist, string? Refusal)> FindTherapistAsync(string? query)
    {
        // Already scoped: a therapist's list is their own row.
        var all = (await therapists.GetAllAsync(1, MaxTherapists)).Items;
        string Name(TherapistDto x) => $"{x.FirstName} {x.LastName}";

        if (current.GetCurrentRole() == ProfileRoles.Therapist)
        {
            var self = all.FirstOrDefault(x => x.TherapistId == current.GetCurrentTherapistId());
            if (self is null)
                return (null, "Error: this profile has no schedule.");
            if (query is not null && NameMatching.Find([self], Name, query).Kind == NameMatching.MatchKind.None)
                return (null, "Error: a therapist can open and close only their own hours. Only the owner can change " +
                              "another therapist's schedule.");
            return (self, null);
        }

        if (query is null)
            return (null, "Error: name the therapist whose hours these are.");
        var found = NameMatching.Find(all, Name, query, max: 10);
        if (found.Kind == NameMatching.MatchKind.None)
            return (null, "Error: no therapist with that name. The clinic's therapists: " +
                          string.Join(", ", all.Select(Name)) + ".");
        if (found.Items.Count > 1)
            return (null, "Error: more than one therapist matches: " + string.Join(", ", found.Items.Select(Name)) +
                          ". Ask the user which one.");
        return (found.Items[0], null);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Time(int hour) => $"{hour:00}:00";

    private static string Times(IEnumerable<int> hours) => string.Join(", ", hours.Select(Time));
}
