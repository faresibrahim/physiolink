using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.Assistant;
using PhysioLink.Infrastructure.Assistant;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests.Assistant;

// The daily cap per clinic, the per-profile limit, and the token counts (task 4b).
public class AssistantUsageTests
{
    private static readonly ChatTurn Question = new(ChatRole.User, Text: "hi");

    // ── the metered client (no database) ────────────────────────────────────

    [Fact]
    public async Task The_metered_client_adds_each_calls_tokens_and_passes_the_turn_on()
    {
        var answer = new ChatTurn(ChatRole.Assistant, Text: "3 today", Usage: new TokenUsage(120, 30));
        var usage = new FakeUsage();
        var metered = new MeteredLlmClient(new FakeLlmClient(answer), usage, NullLogger<MeteredLlmClient>.Instance);

        var turn = await metered.CompleteAsync("system", [Question], [], default);
        await metered.CompleteAsync("system", [Question], [], default);

        Assert.Same(answer, turn);
        Assert.Equal([new TokenUsage(120, 30), new TokenUsage(120, 30)], usage.Added);
    }

    [Fact]
    public async Task A_turn_without_usage_records_nothing()
    {
        var usage = new FakeUsage();
        var metered = new MeteredLlmClient(
            new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "hi")), usage, NullLogger<MeteredLlmClient>.Instance);

        await metered.CompleteAsync("system", [Question], [], default);

        Assert.Empty(usage.Added);
    }

    [Fact]
    public async Task A_count_that_fails_still_returns_the_answer()
    {
        var usage = new FakeUsage { Fails = true };
        var metered = new MeteredLlmClient(
            new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "3 today", Usage: new TokenUsage(1, 1))),
            usage, NullLogger<MeteredLlmClient>.Instance);

        var turn = await metered.CompleteAsync("system", [Question], [], default);

        Assert.Equal("3 today", turn.Text);
    }

    // ── AssistantUsageService (database) ────────────────────────────────────

    [Fact]
    public async Task The_cap_counts_up_to_the_limit_then_refuses_without_counting()
    {
        await using var clinics = await Clinics.CreateAsync(1);
        var usage = clinics.Usage(clinics[0], cap: 3);

        var answers = new List<bool>();
        for (var i = 0; i < 5; i++) answers.Add(await usage.TryCountMessageAsync());

        Assert.Equal([true, true, true, false, false], answers);
        Assert.Equal(3, (await clinics.RowAsync(clinics[0])).MessageCount);
    }

    [Fact]
    public async Task Questions_arriving_together_never_pass_the_cap()
    {
        await using var clinics = await Clinics.CreateAsync(1);

        // Each on its own connection, as separate requests would be.
        var answers = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => clinics.Usage(clinics[0], cap: 5).TryCountMessageAsync())));

        Assert.Equal(5, answers.Count(a => a));
        Assert.Equal(5, (await clinics.RowAsync(clinics[0])).MessageCount);
    }

    [Fact]
    public async Task Each_clinic_has_its_own_count_and_a_new_day_starts_again()
    {
        await using var clinics = await Clinics.CreateAsync(2);
        var today = new FixedClock(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var tomorrow = new FixedClock(today.Now.AddDays(1));

        Assert.True(await clinics.Usage(clinics[0], cap: 1, today).TryCountMessageAsync());
        Assert.False(await clinics.Usage(clinics[0], cap: 1, today).TryCountMessageAsync());

        Assert.True(await clinics.Usage(clinics[1], cap: 1, today).TryCountMessageAsync());
        Assert.True(await clinics.Usage(clinics[0], cap: 1, tomorrow).TryCountMessageAsync());
    }

    // 22:30 UTC in December is 00:30 the next day in Hebron (UTC+2).
    [Fact]
    public async Task The_day_is_the_clinics_local_day()
    {
        await using var clinics = await Clinics.CreateAsync(1);
        var lateEvening = new FixedClock(new DateTimeOffset(2026, 12, 22, 22, 30, 0, TimeSpan.Zero));

        await clinics.Usage(clinics[0], cap: 5, lateEvening).TryCountMessageAsync();

        Assert.Equal(new DateOnly(2026, 12, 23), (await clinics.RowAsync(clinics[0])).Day);
    }

    [Fact]
    public async Task Tokens_add_up_on_the_days_row_even_before_a_question_is_counted()
    {
        await using var clinics = await Clinics.CreateAsync(1);
        var usage = clinics.Usage(clinics[0], cap: 5);

        await usage.AddTokensAsync(new TokenUsage(1000, 200));
        await usage.TryCountMessageAsync();
        await usage.AddTokensAsync(new TokenUsage(500, 50));

        var row = await clinics.RowAsync(clinics[0]);
        Assert.Equal((1, 1500, 250), (row.MessageCount, row.InputTokens, row.OutputTokens));
    }

    [Fact]
    public async Task A_cap_of_zero_refuses_everything()
    {
        await using var clinics = await Clinics.CreateAsync(1);

        Assert.False(await clinics.Usage(clinics[0], cap: 0).TryCountMessageAsync());
        await using var db = clinics.Db();
        Assert.False(await db.AssistantUsage.AnyAsync(u => u.ClinicId == clinics[0]));
    }

    // ── the endpoint ────────────────────────────────────────────────────────

    [Fact]
    public async Task After_the_daily_cap_the_api_answers_429_and_the_model_is_not_called()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        // Only the model is replaced: the metering around it is the API's own.
        var llm = new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "3 today", Usage: new TokenUsage(100, 20)));
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddKeyedSingleton<ILlmClient>(MeteredLlmClient.ModelKey, llm);
            services.PostConfigure<AssistantOptions>(o => o.DailyMessagesPerClinic = 2);
        }));
        var client = Client(api, session.AccessToken);

        var first = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });
        var second = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });
        var third = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Contains("assistant_daily_limit", await third.Content.ReadAsStringAsync());
        Assert.Equal(2, llm.Calls);

        await using var db = clinic.Db();
        var row = await db.AssistantUsage.SingleAsync(u => u.ClinicId == clinic.ClinicId);
        Assert.Equal((2, 200, 40), (row.MessageCount, row.InputTokens, row.OutputTokens));
    }

    [Fact]
    public async Task A_bad_request_takes_no_place_under_the_cap()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddKeyedSingleton<ILlmClient>(MeteredLlmClient.ModelKey, new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "ok")))));
        var client = Client(api, session.AccessToken);

        var empty = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = " " });

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        await using var db = clinic.Db();
        Assert.False(await db.AssistantUsage.AnyAsync(u => u.ClinicId == clinic.ClinicId));
    }

    [Fact]
    public async Task A_profile_sending_too_fast_gets_429_while_another_profile_still_can()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var therapist = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddKeyedSingleton<ILlmClient>(MeteredLlmClient.ModelKey, new FakeLlmClient(new ChatTurn(ChatRole.Assistant, Text: "ok")));
            services.PostConfigure<AssistantOptions>(o => o.MessagesPerMinutePerProfile = 2);
        }));
        // With the internal key, as the panel sends it: that must not exempt this limit.
        var fast = Client(api, therapist.AccessToken);

        var answers = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
            answers.Add((await fast.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" })).StatusCode);
        var other = await Client(api, owner.AccessToken).PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "hi" });

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], answers);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        // Refused before the controller: not counted against the clinic.
        await using var db = clinic.Db();
        Assert.Equal(3, (await db.AssistantUsage.SingleAsync(u => u.ClinicId == clinic.ClinicId)).MessageCount);
    }

    private static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, string accessToken)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    // Throwaway clinics with nothing in them but usage rows (removed with the clinic).
    private sealed class Clinics : IAsyncDisposable
    {
        private readonly List<Guid> _ids;

        private Clinics(List<Guid> ids) => _ids = ids;

        public Guid this[int i] => _ids[i];

        public static async Task<Clinics> CreateAsync(int count)
        {
            var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
            await using var db = new PhysioLinkDbContext(Options(), new FakeClinicService(ids[0]));
            db.Clinics.AddRange(ids.Select(id => TestClinic.New(id, "Assistant usage test")));
            await db.SaveChangesAsync();
            return new Clinics(ids);
        }

        // A new context each time, as each request has its own.
        public AssistantUsageService Usage(Guid clinicId, int cap, TimeProvider? clock = null) =>
            new(new PhysioLinkDbContext(Options(), new FakeClinicService(clinicId)),
                new FakeClinicService(clinicId),
                Microsoft.Extensions.Options.Options.Create(new AssistantOptions { DailyMessagesPerClinic = cap }),
                clock ?? TimeProvider.System);

        public PhysioLinkDbContext Db() => new(Options(), new FakeClinicService(_ids[0]));

        public async Task<Domain.Entities.AssistantUsage> RowAsync(Guid clinicId)
        {
            await using var db = Db();
            return await db.AssistantUsage.AsNoTracking().SingleAsync(u => u.ClinicId == clinicId);
        }

        public async ValueTask DisposeAsync()
        {
            await using var db = Db();
            await TestClinic.RemoveAsync(db, [.. _ids]);
        }

        private static DbContextOptions<PhysioLinkDbContext> Options() =>
            new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now => now;
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeUsage : IAssistantUsage
    {
        public bool Fails { get; init; }
        public List<TokenUsage> Added { get; } = [];

        public Task<bool> TryCountMessageAsync(CancellationToken ct = default) => Task.FromResult(true);

        public Task<bool> TryCountSpeechAsync(int characters, CancellationToken ct = default) => Task.FromResult(true);

        public Task AddTokensAsync(TokenUsage usage, CancellationToken ct = default)
        {
            if (Fails) throw new InvalidOperationException("database down");
            Added.Add(usage);
            return Task.CompletedTask;
        }
    }
}
