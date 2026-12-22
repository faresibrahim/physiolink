using System.Globalization;
using System.Text.Json;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Assistant.Tools;

// "Book Ahmad on Thursday at 10." Writes nothing: it finds the open slot the New
// Appointment modal would offer (the same list, GetAvailableSlotsAsync) and adds a card.
// Only the user's Confirm calls POST admin/appointments with that SlotId, which claims the
// slot only while it is still open, so a booking from here can never double-book.
public class ProposeAppointmentTool(
    IAdminPatientService patients,
    IAdminTherapistService therapists,
    IAdminSlotService slots,
    ICurrentClinicService current,
    AssistantProposals proposals) : IAssistantTool
{
    private const int MaxNameLength = 100;
    // When the asked-for day has no open hour, how far ahead to look, and how many to offer.
    private const int LookAheadDays = 14;
    private const int Suggestions = 5;

    public ToolDefinition Definition { get; } = new(
        Name: "propose_appointment",
        Description:
            "Prepares booking one appointment for one patient in an open hour of a therapist's schedule. Nothing is " +
            "saved: the user sees a card and presses Confirm. Get patientId from search_patients first. day and hour " +
            "are clinic time; hour is the start of the one-hour slot ('at 10' is 10, '2 pm' is 14). A therapist books " +
            "into their own schedule: leave out therapist. The owner may name the therapist; left out, it is the " +
            "patient's own therapist. title is the visit type if the user gave one (for example Follow-up). If the " +
            "hour is not open, the error lists the open hours: ask the user to pick one. Afterwards tell the user " +
            "the card is ready. Never say the appointment is booked.",
        InputSchemaJson: """
        {
          "type": "object",
          "properties": {
            "patientId": { "type": "string", "description": "The patient's id from search_patients." },
            "day": { "type": "string", "description": "The day, YYYY-MM-DD." },
            "hour": { "type": "integer", "description": "Start hour, 0-23, clinic time." },
            "therapist": { "type": "string", "description": "Only when the owner names one: the therapist's name." },
            "title": { "type": "string", "description": "The visit type, only if the user said it." }
          },
          "required": ["patientId", "day", "hour"]
        }
        """);

    public async Task<string> ExecuteAsync(JsonElement input, CancellationToken ct)
    {
        // The model's input is untrusted: validate it.
        if (input.ValueKind != JsonValueKind.Object
            || !input.TryGetProperty("patientId", out var p) || p.ValueKind != JsonValueKind.String
            || !Guid.TryParse(p.GetString(), out var patientId) || patientId == Guid.Empty)
            return "Error: 'patientId' is missing or not an id. Find the patient with search_patients first.";

        if (!input.TryGetProperty("day", out var d) || d.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return "Error: 'day' must be in YYYY-MM-DD format.";

        if (!input.TryGetProperty("hour", out var h) || h.ValueKind != JsonValueKind.Number
            || !h.TryGetInt32(out var hour) || hour is < 0 or > 23)
            return "Error: 'hour' must be a whole number from 0 to 23, for example 10 for 10:00.";

        var therapistQuery = OptionalText(input, "therapist");
        if (therapistQuery?.Length > MaxNameLength)
            return $"Error: 'therapist' must be at most {MaxNameLength} characters.";

        var title = OptionalText(input, "title") ?? AppointmentProposal.DefaultTitle;
        if (title.Length > AppointmentProposal.MaxTitleLength)
            return $"Error: 'title' must be at most {AppointmentProposal.MaxTitleLength} characters.";

        if (proposals.IsFull)
            return $"Error: at most {AssistantProposals.Max} cards per answer. Ask the user to confirm these first.";

        // Through the query filters: another clinic's patient, or (for a therapist) someone
        // else's patient, is not found, exactly as at the endpoint.
        var patient = await patients.GetByIdAsync(patientId);
        if (patient is null)
            return "Error: no patient with that id. Find the patient with search_patients first.";
        var patientName = $"{patient.FirstName} {patient.LastName}".Trim();
        if (!patient.IsActive)
            return $"Error: {patientName} is inactive, so no appointment can be booked. They can be reactivated on " +
                   "the patient's page.";

        var (therapist, refusal) = await TherapistLookup.FindAsync(therapists, current, therapistQuery,
            othersRefusal: "Error: a therapist can book only into their own schedule. Only the owner can book with " +
                           "another therapist.",
            fallback: patient.TherapistId,
            missingRefusal: $"Error: {patientName} has no therapist. Ask the user which therapist to book with.");
        if (therapist is null) return refusal!;
        var therapistName = TherapistLookup.Name(therapist);
        if (!therapist.IsActive)
            return $"Error: {therapistName} is on leave, so no new appointments can be booked with them.";

        var startUtc = ClinicTime.ToUtc(day.ToDateTime(new TimeOnly(hour, 0)));
        if (startUtc <= DateTime.UtcNow)
            return $"Error: {Day(day)} {Time(hour)} has already passed.";

        // The modal's list: only Available slots in the future. Null when the therapist is
        // not this profile's to book with.
        var dayStart = ClinicTime.ToUtc(day.ToDateTime(TimeOnly.MinValue));
        var dayEnd = ClinicTime.ToUtc(day.AddDays(1).ToDateTime(TimeOnly.MinValue)).AddTicks(-1);
        var open = await slots.GetAvailableSlotsAsync(therapist.TherapistId, dayStart, dayEnd);
        if (open is null)
            return "Error: no therapist with that name.";

        var slot = open.FirstOrDefault(s => Utc(s.ScheduledAt) == startUtc);
        if (slot is null)
        {
            if (open.Count > 0)
                return $"Error: {Time(hour)} on {Day(day)} is not an open hour in {therapistName}'s schedule. " +
                       $"Open that day: {string.Join(", ", open.Select(s => LocalTime(s.ScheduledAt)))}. " +
                       "Ask the user which one.";

            var soon = await slots.GetAvailableSlotsAsync(
                therapist.TherapistId, DateTime.UtcNow, DateTime.UtcNow.AddDays(LookAheadDays)) ?? [];
            return soon.Count > 0
                ? $"Error: {therapistName} has no open hours on {Day(day)}. The next open hours: " +
                  $"{string.Join(", ", soon.Take(Suggestions).Select(s => LocalWhen(s.ScheduledAt)))}. Ask the user which one."
                : $"Error: {therapistName} has no open hours in the next {LookAheadDays} days. Hours can be opened " +
                  "with propose_openings.";
        }

        var proposal = new AppointmentProposal(
            patientId, patientName, therapist.TherapistId, therapistName, slot.SlotId, Utc(slot.ScheduledAt), title);
        if (!proposals.TryAdd(proposal))
            return $"Error: at most {AssistantProposals.Max} cards per answer. Ask the user to confirm these first.";

        return JsonSerializer.Serialize(new
        {
            proposed = true,
            saved = false,
            patient = patientName,
            therapist = therapistName,
            when = LocalWhen(slot.ScheduledAt),
            title,
            // Worth saying: the owner booked the patient with someone other than their therapist.
            notThePatientsTherapist = patient.TherapistId is Guid own && own != therapist.TherapistId,
            note = "Nothing is saved until the user presses Confirm on the card. The patient is then told it is confirmed."
        });
    }

    private static string? OptionalText(JsonElement input, string name) =>
        input.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Time(int hour) => $"{hour:00}:00";

    private static string LocalTime(DateTime utc) =>
        ClinicTime.ToLocal(Utc(utc)).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string LocalWhen(DateTime utc) =>
        ClinicTime.ToLocal(Utc(utc)).ToString("ddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
