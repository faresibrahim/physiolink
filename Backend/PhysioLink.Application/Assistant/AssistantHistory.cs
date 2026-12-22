using System.Globalization;
using PhysioLink.Application.Common;

namespace PhysioLink.Application.Assistant;

// One earlier message of the chat, as the panel sends it back: "user" or "assistant".
public record HistoryTurn(string Role, string Text);

// The earlier messages that come with a new question, so follow-ups work ("and tomorrow?",
// "the second Ahmad"). Only the words that were on screen: the user's questions and Sina's
// answers, each answer with one line naming its cards. Never tool calls or tool results:
// the context stays small, and an id is looked up again rather than trusted from the
// client. The panel keeps these in the page only; nothing is stored here.
public static class AssistantHistory
{
    public const string User = "user";
    public const string Assistant = "assistant";

    // Five questions and their answers.
    public const int MaxTurns = 10;
    public const int MaxTextLength = 4000;
    public const int MaxTotalLength = 16000;

    // Null when the history is fine, otherwise why not. It must be whole exchanges: a
    // question, its answer, and so on, so the new question follows an answer.
    public static string? Validate(IReadOnlyList<HistoryTurn>? history)
    {
        if (history is null || history.Count == 0) return null;
        if (history.Count > MaxTurns || history.Count % 2 != 0)
            return $"History must be at most {MaxTurns / 2} questions, each with its answer.";

        var total = 0;
        for (var i = 0; i < history.Count; i++)
        {
            var turn = history[i];
            if (turn?.Role != (i % 2 == 0 ? User : Assistant))
                return "History must alternate a question and its answer, starting with a question.";
            if (string.IsNullOrWhiteSpace(turn.Text) || turn.Text.Length > MaxTextLength)
                return $"Each history message must have text of at most {MaxTextLength} characters.";
            total += turn.Text.Length;
        }
        return total > MaxTotalLength ? $"History must be at most {MaxTotalLength} characters in all." : null;
    }

    // Call Validate first. Earlier answers become plain text turns: the model's own
    // blocks from back then (tool calls) are gone, which is the point.
    public static List<ChatTurn> ToTurns(IReadOnlyList<HistoryTurn>? history) =>
        (history ?? [])
            .Select(t => new ChatTurn(t.Role == User ? ChatRole.User : ChatRole.Assistant, Text: t.Text))
            .ToList();

    // The answer as the panel keeps it for next time: the text, plus what the cards held.
    // Whether each card was then confirmed is not known here, so the line says so.
    public static string ForHistory(string text, IReadOnlyList<AssistantProposal> proposals)
    {
        if (proposals.Count == 0) return text;
        var cards = string.Join("; ", proposals.Select(Describe));
        return $"{text}\n\n[Cards shown with this answer (each saved only if the user confirmed it): {cards}.]";
    }

    private static string Describe(AssistantProposal proposal) => proposal switch
    {
        AssignmentProposal a =>
            $"assign {a.ExerciseName} to {a.PatientName}, {a.Sets} x {a.Reps}, {a.FrequencyPerWeek} days a week",
        RequestDecisionProposal d =>
            $"{d.Decision} {d.Request.PatientName}'s request for {Local(d.Request.ScheduledAt)} with {d.Request.TherapistName}",
        RequestQueueProposal q =>
            $"{q.Requests.Count} of {q.Total} pending requests with Accept and Reject: " +
            string.Join(", ", q.Requests.Select(r => $"{r.PatientName} {Local(r.ScheduledAt)}")),
        OpeningsProposal o =>
            $"{o.Action} {o.TherapistName}'s hours on {o.Day}: " + string.Join(", ", o.Hours.Select(h => $"{h.Hour:00}:00")),
        AppointmentProposal b =>
            $"book {b.PatientName} with {b.TherapistName} on {Local(b.ScheduledAt)} ({b.Title})",
        _ => proposal.GetType().Name
    };

    private static string Local(DateTime utc) =>
        ClinicTime.ToLocal(utc).ToString("ddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
