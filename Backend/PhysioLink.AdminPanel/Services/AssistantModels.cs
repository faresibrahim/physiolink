using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// The API's answer from POST api/v1/admin/assistant/messages.
public class AssistantReplyResponse
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("toolsUsed")]
    public List<string> ToolsUsed { get; set; } = [];

    // Cards for the user to confirm, each with a "kind" ("assignment"). Passed to the
    // script as they came: the panel saves nothing until Confirm posts to its own action.
    [JsonPropertyName("proposals")]
    public List<JsonElement> Proposals { get; set; } = [];

    // The answer as the script keeps it for the next question: the text plus a line naming
    // the cards. Empty from an older API: the script then keeps Text.
    [JsonPropertyName("historyText")]
    public string HistoryText { get; set; } = string.Empty;
}

// One earlier message of the chat, sent back with a new question: "user" or "assistant".
// The script keeps the chat in the page only; nothing is stored.
public record AssistantHistoryItem(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("text")] string Text);

// Why ApiClient.AskAssistantAsync has no reply.
public enum AssistantRefusal
{
    None,
    // The clinic asked as many questions today as its cap allows.
    DailyLimit,
    // This profile sent too many in the last minute.
    TooFast,
    // The owner turned Sina off (the button can still be on a page opened before that).
    TurnedOff,
    // Anything else: an error, the time limit.
    Failed
}

public record AssistantAskResult(AssistantReplyResponse? Reply, AssistantRefusal Refusal);
