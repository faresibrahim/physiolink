using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.Assistant;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Tests.Assistant;

public class AssistantServiceTests
{
    // An assistant turn that asks for one tool.
    private static ChatTurn Asks(string tool, object? input = null) => new(
        ChatRole.Assistant,
        ToolCalls: [new ToolCall("call-1", tool, JsonSerializer.SerializeToElement(input ?? new { }))]);

    private static ChatTurn Says(string text) => new(ChatRole.Assistant, Text: text);

    private static AssistantService Service(ILlmClient llm, params IAssistantTool[] tools) =>
        new(llm, tools, new FakeClinicService(Guid.NewGuid(), role: ProfileRoles.Owner), new AssistantProposals(), NullLogger<AssistantService>.Instance);

    // The tool result the model was sent on its second round.
    private static ToolResult SentBack(FakeLlmClient llm) => Assert.Single(llm.Seen[1][^1].ToolResults!);

    [Fact]
    public async Task Returns_final_text_when_model_calls_no_tools()
    {
        var llm = new FakeLlmClient(Says("Hello"));

        var reply = await Service(llm).AskAsync("hi", "system", default);

        Assert.Equal("Hello", reply.Text);
        Assert.Empty(reply.ToolsUsed);
    }

    [Fact]
    public async Task Sends_an_error_result_when_model_asks_for_an_unknown_tool()
    {
        var llm = new FakeLlmClient(Asks("delete_everything"), Says("I can't do that."));

        var reply = await Service(llm).AskAsync("delete it all", "system", default);

        var result = SentBack(llm);
        Assert.True(result.IsError);
        Assert.Equal("call-1", result.ToolCallId);
        Assert.Equal("I can't do that.", reply.Text);
    }

    [Fact]
    public async Task Keeps_exception_details_from_the_model_when_a_tool_throws()
    {
        var llm = new FakeLlmClient(Asks("broken"), Says("I couldn't get that."));
        var broken = new FakeTool("broken", _ => throw new Exception("secret db detail"));

        await Service(llm, broken).AskAsync("how many today?", "system", default);

        var result = SentBack(llm);
        Assert.True(result.IsError);
        Assert.DoesNotContain("secret db detail", result.Content);
    }

    [Fact]
    public async Task Logs_the_real_error_when_a_tool_throws_but_not_what_the_model_sent()
    {
        var logs = new ApiFactory.LogCapture();
        using var loggers = new LoggerFactory([logs]);
        var llm = new FakeLlmClient(Asks("broken", new { patient = "Ahmad" }), Says("I couldn't get that."));
        var broken = new FakeTool("broken", _ => throw new Exception("secret db detail"));
        var service = new AssistantService(llm, [broken], new FakeClinicService(Guid.NewGuid(), role: ProfileRoles.Owner), new AssistantProposals(), loggers.CreateLogger<AssistantService>());

        await service.AskAsync("how is Ahmad?", "system", default);

        Assert.Contains("Error: Assistant tool broken failed (call call-1)", logs.Text);
        Assert.Contains("secret db detail", logs.Text);
        Assert.DoesNotContain("Ahmad", logs.Text);
    }

    [Fact]
    public async Task Gives_up_after_six_rounds_when_model_never_stops_asking_for_tools()
    {
        var llm = new FakeLlmClient(Asks("ping"));
        var ping = new FakeTool("ping", _ => Task.FromResult("pong"));

        var reply = await Service(llm, ping).AskAsync("loop", "system", default);

        Assert.Equal(6, llm.Calls);
        Assert.StartsWith("I couldn't finish that request.", reply.Text);
    }
}
