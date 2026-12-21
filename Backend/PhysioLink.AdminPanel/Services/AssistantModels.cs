using System.Text.Json.Serialization;

namespace PhysioLink.AdminPanel.Services;

// The API's answer from POST api/v1/admin/assistant/messages.
public class AssistantReplyResponse
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;

    [JsonPropertyName("toolsUsed")]
    public List<string> ToolsUsed { get; set; } = [];
}
