namespace PhysioLink.Application.Assistant;

public interface ILlmClient
{
    /// <summary>Returns the model's next (assistant) turn.</summary>
    Task<ChatTurn> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        IReadOnlyList<ToolDefinition> tools,
        CancellationToken ct);
}