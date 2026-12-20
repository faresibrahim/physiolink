using System.Text.Json;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Tests.Assistant;

public class FakeTool(string name, Func<JsonElement, Task<string>> run) : IAssistantTool
{
    public ToolDefinition Definition { get; } = new(name, "fake", """{"type":"object","properties":{}}""");
    public Task<string> ExecuteAsync(JsonElement input, CancellationToken ct) => run(input);
}
