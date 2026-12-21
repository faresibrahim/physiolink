using Microsoft.Extensions.Logging;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Application.Assistant;

// Proposals: what the user is asked to confirm (cards in the panel). Empty for most replies.
// HistoryText: the answer as the panel sends it back with the next question (the text plus
// a line naming the cards; see AssistantHistory).
public record AssistantReply(
    string Text, IReadOnlyList<string> ToolsUsed, IReadOnlyList<AssistantProposal> Proposals, string HistoryText);

public class AssistantService(
    ILlmClient llm,
    IEnumerable<IAssistantTool> tools,
    ICurrentClinicService current,
    AssistantProposals proposals,
    ILogger<AssistantService> logger)
{
    private const int MaxRounds = 6;   // safety cap: a confused model can't loop forever

    // Name -> tool, only those offered to the signed-in role. ToDictionary throws if two
    // tools share a name. A call to a tool left out here is answered as unknown.
    private readonly Dictionary<string, IAssistantTool> _tools = tools
        .Where(t => t.Roles is not { } roles || roles.Contains(current.GetCurrentRole() ?? ""))
        .ToDictionary(t => t.Definition.Name);

    public Task<AssistantReply> AskAsync(string userText, string systemPrompt, CancellationToken ct) =>
        AskAsync([], userText, systemPrompt, ct);

    // earlier: the chat so far, whole exchanges (AssistantHistory.ToTurns), oldest first.
    public async Task<AssistantReply> AskAsync(
        IReadOnlyList<ChatTurn> earlier, string userText, string systemPrompt, CancellationToken ct)
    {
        var definitions = _tools.Values.Select(t => t.Definition).ToList();
        var history = new List<ChatTurn>(earlier) { new(ChatRole.User, Text: userText) };
        var toolsUsed = new List<string>();
        proposals.Clear();

        for (var round = 0; round < MaxRounds; round++)
        {
            // 1. Ask the model for its next turn, and remember it.
            var turn = await llm.CompleteAsync(systemPrompt, history, definitions, ct);
            history.Add(turn);

            // 2. No tool requests means this is the final answer.
            if (turn.ToolCalls is not { Count: > 0 })
            {
                var text = turn.Text ?? "";
                var cards = proposals.Items.ToList();
                return new AssistantReply(text, toolsUsed, cards, AssistantHistory.ForHistory(text, cards));
            }

            // 3. Run every requested tool and collect the results.
            var results = new List<ToolResult>();
            foreach (var call in turn.ToolCalls)
            {
                toolsUsed.Add(call.Name);
                results.Add(await RunToolAsync(call, ct));
            }

            // 4. Send all results back together as one user turn, then loop.
            history.Add(new ChatTurn(ChatRole.User, ToolResults: results));
        }

        // No cards from an unfinished answer: the user could not tell what they were for.
        const string unfinished = "I couldn't finish that request. Please try again with a simpler question.";
        return new AssistantReply(unfinished, toolsUsed, [], unfinished);
    }

    private async Task<ToolResult> RunToolAsync(ToolCall call, CancellationToken ct)
    {
        if (!_tools.TryGetValue(call.Name, out var tool))
            return new ToolResult(call.Id, $"Unknown tool: {call.Name}", IsError: true);

        try
        {
            var output = await tool.ExecuteAsync(call.Input, ct);
            return new ToolResult(call.Id, output);
        }
        catch (OperationCanceledException)
        {
            throw;   // the request was cancelled or timed out: not a tool failure
        }
        catch (Exception ex)
        {
            // The log gets the real error, the model none of it. The input stays out of the
            // log: it can name a patient.
            logger.LogError(ex, "Assistant tool {Tool} failed (call {CallId})", call.Name, call.Id);
            return new ToolResult(call.Id, "The tool failed. Tell the user you could not get that information.", IsError: true);
        }
    }
}