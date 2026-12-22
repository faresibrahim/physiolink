using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Infrastructure.Assistant;

/// <summary>The only class that knows about the Anthropic SDK.</summary>
public class AnthropicLlmClient(AnthropicClient client, IOptions<AssistantOptions> options) : ILlmClient
{
   //builds the request from our history and tools, sends it, and converts the reply back into our ChatTurn.
    public async Task<ChatTurn> CompleteAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        IReadOnlyList<ToolDefinition> tools,
        CancellationToken ct)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Model))
            throw new InvalidOperationException("Assistant:Model is not configured.");

        var request = new MessageCreateParams
        {
            Model = settings.Model,
            MaxTokens = settings.MaxTokens,
            System = systemPrompt,
            Tools = ToSdkTools(tools),
            Messages = ToSdkMessages(history),
        };

        var response = await client.Messages.Create(request, ct);
        return ToChatTurn(response);
    }

    // Our tool definitions -> the SDK's tools
    // turns our tool definitions into the SDK's version.
    private static List<ToolUnion> ToSdkTools(IReadOnlyList<ToolDefinition> tools)
    {
        var result = new List<ToolUnion>();

        foreach (var tool in tools)
        {
            using var doc = JsonDocument.Parse(tool.InputSchemaJson);
            var root = doc.RootElement;

            var props = new Dictionary<string, JsonElement>();
            foreach (var p in root.GetProperty("properties").EnumerateObject())
                props[p.Name] = p.Value.Clone();   // Clone: the document is disposed afterwards

            var required = root.TryGetProperty("required", out var r)
                ? r.EnumerateArray().Select(x => x.GetString()!).ToList()
                : new List<string>();

            result.Add(new ToolUnion(new Tool()
            {
                Name = tool.Name,
                Description = tool.Description,
                InputSchema = new InputSchema()
                {
                    Properties = props,
                    Required = required,
                },
            }));
        }

        return result;
    }

    // Our conversation -> the SDK's messages

    //turns our conversation into the SDK's messages. Model turns are replayed from ProviderState, 
    //tool answers become one user message, and plain questions are text.
    private static List<MessageParam> ToSdkMessages(IReadOnlyList<ChatTurn> history)
    {
        var messages = new List<MessageParam>();

        foreach (var turn in history)
        {
            if (turn.Role == ChatRole.Assistant && turn.ProviderState is List<ContentBlockParam> blocks)
            {
                // Replay exactly what the model sent us (see ToChatTurn).
                messages.Add(new AssistantMessageParam { Content = blocks });
            }
            else if (turn.Role == ChatRole.Assistant)
            {
                // An earlier answer in the chat (AssistantHistory): only its words came back.
                messages.Add(new AssistantMessageParam { Content = turn.Text ?? "" });
            }
            else if (turn.ToolResults is { Count: > 0 })
            {
                // Answers to the model's tool requests: one user message holding all results.
                var results = turn.ToolResults
                    .Select(r => new ContentBlockParam(new ToolResultBlockParam
                    {
                        ToolUseID = r.ToolCallId,
                        Content = r.Content,
                        IsError = r.IsError,
                    }))
                    .ToList();
                messages.Add(new UserMessageParam { Content = results });
            }
            else
            {
                messages.Add(new UserMessageParam { Content = turn.Text ?? "" });
            }
        }

        return messages;
    }

    // The SDK's response -> our assistant turn
    // reads the reply: text goes into Text, tool requests become ToolCalls, and the SDK's own blocks are saved in ProviderState.
    private static ChatTurn ToChatTurn(Message response)
    {
        var texts = new List<string>();
        var calls = new List<ToolCall>();

        foreach (var block in response.Content)
        {
            if (block.TryPickText(out var text))
                texts.Add(text.Text);
            else if (block.TryPickToolUse(out var toolUse))
                calls.Add(new ToolCall(toolUse.ID, toolUse.Name, JsonSerializer.SerializeToElement(toolUse.Input)));
        }

        // Keep the SDK's own blocks so we can replay them on the next request.
        var replay = response.Content.Select(b => new ContentBlockParam(b.Json)).ToList();

        // Everything the model read counts as input, from the cache or not.
        var usage = response.Usage;
        var spent = new TokenUsage(
            usage.InputTokens + (usage.CacheCreationInputTokens ?? 0) + (usage.CacheReadInputTokens ?? 0),
            usage.OutputTokens);

        return new ChatTurn(
            ChatRole.Assistant,
            Text: texts.Count > 0 ? string.Join("\n", texts) : null,
            ToolCalls: calls,
            ProviderState: replay,
            Usage: spent);
    }
}