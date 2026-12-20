using PhysioLink.Application.Assistant;

namespace PhysioLink.Tests.Assistant;

// Plays the scripted turns in order. After the script runs out, it repeats the last turn forever.
public class FakeLlmClient(params ChatTurn[] script) : ILlmClient
{
    private int _next;
    public int Calls => _next;
    public List<IReadOnlyList<ChatTurn>> Seen { get; } = new();   // what the model was sent each round

    public Task<ChatTurn> CompleteAsync(string systemPrompt, IReadOnlyList<ChatTurn> history,
        IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
    {
        Seen.Add(history.ToList());   // copy, because the loop keeps adding to the same list
        return Task.FromResult(script[Math.Min(_next++, script.Length - 1)]);
    }
}
