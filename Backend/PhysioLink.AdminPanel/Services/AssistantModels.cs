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
}
