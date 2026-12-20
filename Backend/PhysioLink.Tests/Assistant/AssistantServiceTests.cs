using System.Text.Json;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Tests.Assistant;

public class AssistantServiceTests
{
    // An assistant turn that asks for one tool.
    private static ChatTurn Asks(string tool) => new(
        ChatRole.Assistant,
        ToolCalls: [new ToolCall("call-1", tool, JsonSerializer.SerializeToElement(new { }))]);

    private static ChatTurn Says(string text) => new(ChatRole.Assistant, Text: text);

    // The tool result the model was sent on its second round.
    private static ToolResult SentBack(FakeLlmClient llm) => Assert.Single(llm.Seen[1][^1].ToolResults!);

    [Fact]
    public async Task Returns_final_text_when_model_calls_no_tools()
    {
        var llm = new FakeLlmClient(Says("Hello"));
        var service = new AssistantService(llm, []);

        var reply = await service.AskAsync("hi", "system", default);

        Assert.Equal("Hello", reply.Text);
        Assert.Empty(reply.ToolsUsed);
    }

    [Fact]
    public async Task Sends_an_error_result_when_model_asks_for_an_unknown_tool()
    {
        var llm = new FakeLlmClient(Asks("delete_everything"), Says("I can't do that."));
        var service = new AssistantService(llm, []);

        var reply = await service.AskAsync("delete it all", "system", default);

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
        var service = new AssistantService(llm, [broken]);

        await service.AskAsync("how many today?", "system", default);

        var result = SentBack(llm);
        Assert.True(result.IsError);
        Assert.DoesNotContain("secret db detail", result.Content);
    }

    [Fact]
    public async Task Gives_up_after_six_rounds_when_model_never_stops_asking_for_tools()
    {
        var llm = new FakeLlmClient(Asks("ping"));
        var ping = new FakeTool("ping", _ => Task.FromResult("pong"));
        var service = new AssistantService(llm, [ping]);

        var reply = await service.AskAsync("loop", "system", default);

        Assert.Equal(6, llm.Calls);
        Assert.StartsWith("I couldn't finish that request.", reply.Text);
    }
}
