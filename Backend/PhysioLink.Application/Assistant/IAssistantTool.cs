using System.Text.Json;

namespace PhysioLink.Application.Assistant;

public interface IAssistantTool
{
    ToolDefinition Definition { get; }

    /// <summary>Runs the tool as the current user and returns text for the model.</summary>
    Task<string> ExecuteAsync(JsonElement input, CancellationToken ct);
}