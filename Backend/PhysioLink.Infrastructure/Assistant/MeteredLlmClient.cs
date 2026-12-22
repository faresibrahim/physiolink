using Microsoft.Extensions.Logging;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Infrastructure.Assistant;

// Wraps the real model client and adds each call's tokens to the clinic's usage as soon
// as the call returns, so a question that times out in a later round is still paid for.
public class MeteredLlmClient(ILlmClient inner, IAssistantUsage usage, ILogger<MeteredLlmClient> logger) : ILlmClient
{
    // The service key of the model client this one wraps (Program.cs).
    public const string ModelKey = "model";

    public async Task<ChatTurn> CompleteAsync(
        string systemPrompt, IReadOnlyList<ChatTurn> history, IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
    {
        var turn = await inner.CompleteAsync(systemPrompt, history, tools, ct);
        if (turn.Usage is not { } spent)
            return turn;

        try
        {
            // Not the request's token: the tokens were spent even if the request is
            // being cancelled.
            await usage.AddTokensAsync(spent, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A missed count must not cost the user the answer.
            logger.LogError(ex, "Could not record assistant token usage");
        }

        return turn;
    }
}
