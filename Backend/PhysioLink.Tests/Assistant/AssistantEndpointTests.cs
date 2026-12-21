using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Tests.Assistant;

public class AssistantEndpointTests
{
    [Fact]
    public async Task Gives_up_with_a_504_after_the_configured_timeout()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILlmClient>();
            services.AddSingleton<ILlmClient>(new NeverAnswers());
            services.PostConfigure<AssistantOptions>(o => o.TimeoutSeconds = 1);
        }));
        var client = api.CreateClient();
        // Well under the usual 30 s: if the setting were ignored, this gives up first.
        client.Timeout = TimeSpan.FromSeconds(15);
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var response = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_clinic_with_the_switch_off_gets_a_403_and_the_model_is_never_called(bool owner)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = owner
            ? await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)
            : await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var llm = new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "should not happen"));
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILlmClient>();
            services.AddSingleton<ILlmClient>(llm);
        }));
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        // Off: refused, and nothing reaches the model.
        var off = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });
        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
        Assert.Contains("assistant_disabled", await off.Content.ReadAsStringAsync());
        Assert.Equal(0, llm.Calls);

        // The control: the same call goes through once the owner turns it on.
        await clinic.SetAssistantAsync(true);
        var on = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(1, llm.Calls);
    }

    [Fact]
    public async Task Earlier_messages_reach_the_model_and_a_broken_history_is_refused()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var llm = new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "Tomorrow you have 2."));
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILlmClient>();
            services.AddSingleton<ILlmClient>(llm);
        }));
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        var history = new[]
        {
            new { role = "user", text = "How many appointments today?" },
            new { role = "assistant", text = "You have 3 today." }
        };
        var ok = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "and tomorrow?", history });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var sent = Assert.Single(llm.Seen);
        Assert.Equal(["How many appointments today?", "You have 3 today.", "and tomorrow?"], sent.Select(t => t.Text));
        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], sent.Select(t => t.Role));
        Assert.Contains("\"historyText\":\"Tomorrow you have 2.\"", await ok.Content.ReadAsStringAsync());

        // Half an exchange: refused before the model.
        var broken = await client.PostAsJsonAsync("api/v1/admin/assistant/messages",
            new { message = "and tomorrow?", history = history.Take(1) });
        Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
        Assert.Equal(1, llm.Calls);
    }

    // Nothing checks this at startup, so that a typo can't take the whole API down.
    [Fact]
    public async Task The_shipped_settings_name_a_model()
    {
        await using var api = new ApiFactory();

        var settings = api.Services.GetRequiredService<IOptions<AssistantOptions>>().Value;

        Assert.StartsWith("claude-", settings.Model);
    }

    // A model that only cancellation can stop.
    private sealed class NeverAnswers : ILlmClient
    {
        public async Task<ChatTurn> CompleteAsync(string systemPrompt, IReadOnlyList<ChatTurn> history,
            IReadOnlyList<ToolDefinition> tools, CancellationToken ct)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Only cancellation ends the wait.");
        }
    }
}
