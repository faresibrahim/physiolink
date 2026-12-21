using System.Text.Json.Serialization;

namespace PhysioLink.Application.Assistant;

// Something Sina prepared for the user to confirm. Sina never writes: a proposal travels
// back with the reply, the panel shows it as a card, and only the user's Confirm calls
// the existing endpoint, which checks everything again.
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(AssignmentProposal), "assignment")]
[JsonDerivedType(typeof(RequestDecisionProposal), "requestDecision")]
[JsonDerivedType(typeof(RequestQueueProposal), "requestQueue")]
[JsonDerivedType(typeof(OpeningsProposal), "openings")]
[JsonDerivedType(typeof(AppointmentProposal), "appointment")]
public abstract record AssistantProposal;

// For POST admin/patients/{patientId}/assignments. TherapistName is what that endpoint
// stores with the assignment: the patient's therapist, as on the patient page's form.
public sealed record AssignmentProposal(
    Guid PatientId,
    string PatientName,
    string TherapistName,
    Guid ExerciseId,
    string ExerciseName,
    int Sets,
    int Reps,
    int DurationMinutes,
    int FrequencyPerWeek,
    int? FrequencyPerDay) : AssistantProposal;

// One pending appointment request, as a card shows it. Times are UTC; the panel shows
// them in clinic time. No notes: those are the patient's own words.
public sealed record RequestCard(
    Guid AppointmentId,
    string PatientName,
    string TherapistName,
    DateTime ScheduledAt,
    DateTime? RescheduleFrom);

// "Accept Rania's request": one request and the action the user asked for. The card's
// button calls PUT admin/appointments/{id}/accept or /reject, as the Requests page does.
public sealed record RequestDecisionProposal(RequestCard Request, string Decision) : AssistantProposal
{
    public const string Accept = "accept";
    public const string Decline = "decline";
}

// The request queue: one page of at most five requests, each with Accept and Reject, and
// what the panel needs to fetch the next five itself (no model call): the filter the tool
// used. TherapistIds is null when the queue was not narrowed to therapists.
public sealed record RequestQueueProposal(
    int Total,
    IReadOnlyList<RequestCard> Requests,
    int Remaining,
    string? Day,
    IReadOnlyList<Guid>? TherapistIds) : AssistantProposal;

// Opening or closing hours on one day of one therapist's schedule. Each hour's
// ScheduledAt (UTC) is what POST or DELETE admin/therapists/{id}/slots takes, as the
// schedule page's grid sends it. Hour is the clinic-local hour, for the card.
public sealed record OpeningsProposal(
    Guid TherapistId,
    string TherapistName,
    string Action,
    string Day,
    IReadOnlyList<OpeningHour> Hours) : AssistantProposal
{
    public const string Open = "open";
    public const string Close = "close";
}

public sealed record OpeningHour(int Hour, DateTime ScheduledAt);

// Booking one open slot for one patient: POST admin/appointments with SlotId, as the
// New Appointment modal sends it. The API claims the slot only while it is still open, so
// two bookings can never take the same hour. ScheduledAt (UTC) is for the card; the
// slot decides the time and the therapist.
public sealed record AppointmentProposal(
    Guid PatientId,
    string PatientName,
    Guid TherapistId,
    string TherapistName,
    Guid SlotId,
    DateTime ScheduledAt,
    string Title) : AssistantProposal
{
    public const string DefaultTitle = "Appointment";
    public const int MaxTitleLength = 200;
}

// The proposals made while answering one message (scoped: one per request).
public class AssistantProposals
{
    public const int Max = 5;

    private readonly List<AssistantProposal> _items = [];

    public IReadOnlyList<AssistantProposal> Items => _items;

    public bool IsFull => _items.Count >= Max;

    // A second proposal for the same thing replaces the first, so the user never sees two
    // cards for one assignment or one request, or two request queues.
    public void Add(AssistantProposal proposal)
    {
        var key = Key(proposal);
        _items.RemoveAll(p => Key(p) == key);
        if (IsFull) throw new InvalidOperationException("Too many proposals for one reply.");
        _items.Add(proposal);
    }

    // Add, unless that would make one card too many: false then, and nothing changes.
    public bool TryAdd(AssistantProposal proposal)
    {
        var key = Key(proposal);
        if (IsFull && !_items.Any(p => Key(p) == key)) return false;
        Add(proposal);
        return true;
    }

    private static string Key(AssistantProposal proposal) => proposal switch
    {
        AssignmentProposal a => $"assignment:{a.PatientId}:{a.ExerciseId}",
        RequestDecisionProposal d => $"request:{d.Request.AppointmentId}",
        RequestQueueProposal => "requestQueue",
        OpeningsProposal o => $"openings:{o.TherapistId}:{o.Day}:{o.Action}",
        AppointmentProposal b => $"appointment:{b.SlotId}",
        _ => throw new NotSupportedException(proposal.GetType().Name)
    };

    public void Clear() => _items.Clear();
}
