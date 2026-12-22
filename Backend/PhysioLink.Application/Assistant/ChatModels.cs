using System.Text.Json;

namespace PhysioLink.Application.Assistant;

/// <summary>A tool call the model asked for.</summary>
public record ToolCall(string Id, string Name, JsonElement Input);

/// <summary>Our answer to a tool call, sent back to the model.</summary>
public record ToolResult(string ToolCallId, string Content, bool IsError = false);

public record ToolDefinition(string Name, string Description, string InputSchemaJson);

public enum ChatRole { User, Assistant }

/// <summary>
/// One entry in the conversation.
/// User turn: Text is the question. Assistant turn: Text and/or ToolCalls.
/// User turn answering tool calls: ToolResults.
/// ProviderState is opaque: the LLM adapter stores its own data there and replays it.
/// The loop never looks inside it.
/// </summary>
public record ChatTurn(
    ChatRole Role,
    string? Text = null,
    IReadOnlyList<ToolCall>? ToolCalls = null,
    IReadOnlyList<ToolResult>? ToolResults = null,
    object? ProviderState = null,
    TokenUsage? Usage = null);

/// <summary>What one model call cost, on an assistant turn the adapter made. Input is
/// everything the model read, cached or not.</summary>
public record TokenUsage(long InputTokens, long OutputTokens);