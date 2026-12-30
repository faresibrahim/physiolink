using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Controllers;

// The assistant panel in the layout (_AssistantPanel.cshtml, wwwroot/js/assistant.js)
// posts here. The panel only forwards: the API runs the agent as the unlocked profile,
// so it sees exactly what that profile sees.
public class AssistantController : BaseController
{
    // The API refuses anything longer.
    public const int MaxMessageLength = 2000;

    // The chat the script sends back with each question: the API's AssistantHistory limits.
    public const int MaxHistoryTurns = 10;
    public const int MaxHistoryLength = 16000;

    // As many request cards as the API's list_appointment_requests shows at once.
    public const int RequestPageSize = 5;
    private const int MaxShownRequests = 500;
    private const int MaxTherapistFilter = 50;

    private readonly ApiClient _apiClient;

    public AssistantController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public record SendForm(string? Message, List<AssistantHistoryItem>? History = null);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send([FromBody] SendForm? form)
    {
        var message = form?.Message?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > MaxMessageLength)
            return BadRequest(new { message = L["Write a message of up to 2000 characters."].Value });

        // The API checks the history's shape; this only keeps an oversized one from being sent.
        var history = form!.History ?? [];
        if (history.Count > MaxHistoryTurns || history.Sum(h => h?.Text?.Length ?? 0) > MaxHistoryLength)
            return BadRequest(new { message = L["Something went wrong. Please try again."].Value });

        var (reply, refusal) = await _apiClient.AskAssistantAsync(message, history);
        if (reply is null)
            return refusal switch
            {
                AssistantRefusal.DailyLimit => StatusCode(StatusCodes.Status429TooManyRequests,
                    new { message = L["Sina has answered as many questions as it can today for this clinic. Try again tomorrow."].Value }),
                AssistantRefusal.TooFast => StatusCode(StatusCodes.Status429TooManyRequests,
                    new { message = L["That's a lot of questions in a minute. Wait a moment, then try again."].Value }),
                AssistantRefusal.TurnedOff => StatusCode(StatusCodes.Status403Forbidden,
                    new { message = L["Sina is turned off for this clinic."].Value }),
                _ => StatusCode(StatusCodes.Status502BadGateway,
                    new { message = L["Something went wrong. Please try again."].Value })
            };

        return Json(new
        {
            text = reply.Text,
            proposals = reply.Proposals,
            historyText = string.IsNullOrEmpty(reply.HistoryText) ? reply.Text : reply.HistoryText
        });
    }

    // An answer in Sina's voice, as MP3 for the script to play. Posted, not a URL: answers
    // name patients.
    public const int MaxSpeechLength = 8000;

    public record SpeakForm(string? Text);

    [HttpPost]
    [ValidateAntiForgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Speak([FromBody] SpeakForm? form)
    {
        var text = form?.Text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > MaxSpeechLength
            || await _apiClient.SpeakAssistantAsync(text) is not { } audio)
            return StatusCode(string.IsNullOrEmpty(text) || text.Length > MaxSpeechLength
                    ? StatusCodes.Status400BadRequest : StatusCodes.Status502BadGateway,
                new { message = L["Sina can't read this aloud right now."].Value });

        return File(audio, "audio/mpeg");
    }

    // The assignment card's Confirm. Sina only proposed it: this is the user's own action,
    // through the same API call as the patient page's assign form, which checks the patient
    // and the numbers again.
    public record AssignForm(
        Guid PatientId, Guid ExerciseId, string? TherapistName,
        int Sets, int Reps, int DurationMinutes, int FrequencyPerWeek, int? FrequencyPerDay);

    // The API's limits (AssignmentLimits), as on the assign form.
    private static bool InLimits(AssignForm f) =>
        f.Sets is >= 1 and <= 20 && f.Reps is >= 1 and <= 100 && f.DurationMinutes is >= 1 and <= 120
        && f.FrequencyPerWeek is >= 1 and <= 7 && f.FrequencyPerDay is null or (>= 1 and <= 10);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign([FromBody] AssignForm? form)
    {
        if (form is null || form.PatientId == Guid.Empty || form.ExerciseId == Guid.Empty)
            return BadRequest(new { message = L["Could not assign the exercise. Please try again."].Value });
        if (!InLimits(form))
            return BadRequest(new { message = L["Check the numbers and try again."].Value });

        var therapist = form.TherapistName?.Trim();
        var ok = await _apiClient.AssignExerciseAsync(form.PatientId, new AssignExerciseRequest
        {
            ExerciseId = form.ExerciseId,
            TherapistName = string.IsNullOrEmpty(therapist) ? "Unassigned" : therapist[..Math.Min(therapist.Length, 200)],
            Sets = form.Sets,
            Reps = form.Reps,
            DurationMinutes = form.DurationMinutes,
            FrequencyPerWeek = form.FrequencyPerWeek,
            FrequencyPerDay = form.FrequencyPerDay
        });
        if (!ok)
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = L["Could not assign the exercise. Please try again."].Value });

        return Json(new { patientUrl = Url.Action("Detail", "Patients", new { id = form.PatientId }) });
    }

    // A request card's Accept or Reject. Sina only showed the card: this is the user's own
    // action, through the same API calls as the Requests page, which check the request again
    // (pending, in this clinic, one of this therapist's patients) and notify the patient.
    public record DecideForm(Guid AppointmentId, string? Decision);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Decide([FromBody] DecideForm? form)
    {
        var accept = form?.Decision == "accept";
        if (form is null || form.AppointmentId == Guid.Empty || (!accept && form.Decision != "decline"))
            return BadRequest(new { message = L["Could not update the request. Please try again."].Value });

        return await _apiClient.DecideAppointmentRequestAsync(form.AppointmentId, accept) switch
        {
            RequestDecisionResult.Done => Json(new { decision = form.Decision }),
            RequestDecisionResult.NotPending => Conflict(new { message = L["This request was already decided or is no longer pending."].Value }),
            _ => StatusCode(StatusCodes.Status502BadGateway,
                new { message = L["Could not update the request. Please try again."].Value })
        };
    }

    // "Show 5 more" under Sina's request cards: the next requests from the same queue, with
    // the filter the tool used, and no model call. The API scopes the queue to this profile;
    // this only narrows it, as list_appointment_requests does. Shown is every request already
    // on the cards, so deciding some never makes others get skipped.
    public record MoreRequestsForm(List<Guid>? Shown, string? Day, List<Guid>? TherapistIds);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoreRequests([FromBody] MoreRequestsForm? form)
    {
        DateTime? day = null;
        if (form is null
            || form.Shown?.Count > MaxShownRequests
            || form.TherapistIds?.Count > MaxTherapistFilter
            || (form.Day is not null && !TryDay(form.Day, out day)))
            return BadRequest(new { message = L["Could not load more requests. Please try again."].Value });

        var queue = await _apiClient.GetAppointmentRequestsAsync(null);
        if (queue is null)
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = L["Could not load more requests. Please try again."].Value });

        var shown = form.Shown?.ToHashSet() ?? [];
        var left = queue
            .Where(r => day is null || ClinicTime.ToLocal(r.ScheduledAt).Date == day)
            .Where(r => form.TherapistIds is null || form.TherapistIds.Contains(r.TherapistId))
            .Where(r => !shown.Contains(r.AppointmentId))
            .OrderBy(r => r.ScheduledAt)
            .ToList();
        var page = left.Take(RequestPageSize).ToList();

        return Json(new
        {
            // The same shape as the API's RequestCard. No notes: the patient's own words.
            requests = page.Select(r => new
            {
                appointmentId = r.AppointmentId,
                patientName = r.PatientName,
                therapistName = r.TherapistName,
                scheduledAt = DateTime.SpecifyKind(r.ScheduledAt, DateTimeKind.Utc),
                rescheduleFrom = r.RescheduleFrom is { } from ? DateTime.SpecifyKind(from, DateTimeKind.Utc) : (DateTime?)null
            }),
            remaining = left.Count - page.Count
        });
    }

    // The card sends UTC ("…Z"); a time with an offset is converted, a bare one is taken as UTC.
    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static bool TryDay(string value, out DateTime? day)
    {
        day = DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.Date
            : null;
        return day is not null;
    }

    // A booking card's Confirm: the New Appointment modal's call (POST admin/appointments with
    // the slot), which checks the patient and the slot again and claims the slot only while
    // it is open. The title is the card's, kept to what the appointment can hold.
    public const int MaxBookingTitleLength = 200;

    public record BookForm(Guid PatientId, Guid SlotId, DateTime ScheduledAt, string? Title);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Book([FromBody] BookForm? form)
    {
        var title = string.IsNullOrWhiteSpace(form?.Title) ? "Appointment" : form.Title.Trim();
        if (form is null || form.PatientId == Guid.Empty || form.SlotId == Guid.Empty || title.Length > MaxBookingTitleLength)
            return BadRequest(new { message = L["Could not book the appointment. Please try again."].Value });

        return await _apiClient.BookAppointmentAsync(form.PatientId, form.SlotId, AsUtc(form.ScheduledAt), title) switch
        {
            BookingResult.Done => Json(new { appointmentsUrl = Url.Action("Index", "Appointments") }),
            BookingResult.Unavailable => Conflict(new { message = L["This time can no longer be booked. Ask Sina for another time."].Value }),
            _ => StatusCode(StatusCodes.Status502BadGateway,
                new { message = L["Could not book the appointment. Please try again."].Value })
        };
    }

    // An openings card's Confirm: one call per hour, the same ones as the schedule page's
    // grid, which check the therapist (a therapist only their own) and the clinic's hours
    // again. Hours already done are not undone when a later one fails: the card says which.
    public record OpeningsForm(Guid TherapistId, string? Action, List<DateTime>? Slots);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Openings([FromBody] OpeningsForm? form)
    {
        var open = form?.Action == "open";
        var slots = form?.Slots?.Select(AsUtc).Distinct().ToList();
        if (form is null || form.TherapistId == Guid.Empty || (!open && form.Action != "close")
            || slots is null || slots.Count is 0 or > 24
            || slots.Any(s => s.Minute != 0 || s.Second != 0 || s.Millisecond != 0))
            return BadRequest(new { message = L["Could not change the schedule. Please try again."].Value });

        var done = new List<DateTime>();
        var failed = new List<DateTime>();
        // One at a time, in order, so a dead session stops the rest.
        foreach (var slot in slots.Order())
        {
            var ok = open
                ? await _apiClient.CreateSlotAsync(form.TherapistId, slot)
                : await _apiClient.DeleteSlotAsync(form.TherapistId, slot);
            (ok ? done : failed).Add(slot);
        }

        var week = ClinicTime.ToLocal(slots.Min()).Date;
        week = week.AddDays(-((7 + (week.DayOfWeek - DayOfWeek.Monday)) % 7));
        return Json(new
        {
            done,
            failed,
            scheduleUrl = Url.Action("Schedule", "Therapists",
                new { id = form.TherapistId, weekStart = week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
        });
    }
}
