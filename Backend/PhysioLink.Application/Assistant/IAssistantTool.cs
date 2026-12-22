using System.Text.Json;

namespace PhysioLink.Application.Assistant;

public interface IAssistantTool
{
    ToolDefinition Definition { get; }

    /// <summary>
    /// The profile roles the tool is offered to; null for every profile. Only decides what
    /// the model is shown: a tool that needs a role must still check it when it runs.
    /// </summary>
    IReadOnlyCollection<string>? Roles => null;

    /// <summary>Runs the tool as the current user and returns text for the model.</summary>
    Task<string> ExecuteAsync(JsonElement input, CancellationToken ct);
}