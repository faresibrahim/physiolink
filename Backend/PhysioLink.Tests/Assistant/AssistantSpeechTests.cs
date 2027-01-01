using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.Assistant;
using PhysioLink.Infrastructure.Assistant;

namespace PhysioLink.Tests.Assistant;

// Sina's voice: what is read, by which voice, and who may ask for it.
public class AssistantSpeechTests
{
    // ── the words ───────────────────────────────────────────────────────────

    [Theory]
    [InlineData("You have **3** appointments.", "You have 3 appointments.")]
    [InlineData("Today:\n- Ahmad at 10:00\n- Omar at 11:00", "Today: Ahmad at 10:00. Omar at 11:00.")]
    [InlineData("## Requests\n\nNone", "Requests. None.")]
    [InlineData("Done 👍\u0007", "Done.")]
    [InlineData("هل تريد المتابعة؟", "هل تريد المتابعة؟")]
    [InlineData("  \n ", "")]
    public void An_answer_is_read_without_its_formatting(string answer, string spoken) =>
        Assert.Equal(spoken, SpeechText.Plain(answer));

    [Fact]
    public void A_long_answer_stops_at_the_end_of_a_sentence()
    {
        var spoken = SpeechText.Plain(string.Concat(Enumerable.Repeat("Ahmad is coming today. ", 200)));

        Assert.InRange(spoken.Length, 1400, SpeechText.MaxLength);
        Assert.EndsWith("today.", spoken);
    }

    [Theory]
    [InlineData("لديك ثلاثة مواعيد اليوم", true)]
    [InlineData("جهّزت بطاقة تمرين Squat للمريض أحمد", true)]
    [InlineData("Ahmad has 3 exercises", false)]
    [InlineData("Your next patient is أحمد at ten", false)]
    [InlineData("10:00", false)]
    public void The_voice_follows_the_language_of_the_answer(string text, bool arabic) =>
        Assert.Equal(arabic, SpeechText.IsArabic(text));

    // ── the provider's request ──────────────────────────────────────────────

    [Theory]
    [InlineData("لديك موعد", "ar-JO-SanaNeural", "ar-JO")]
    [InlineData("Tom & <break/> \"Jerry\"", "en-US-AvaMultilingualNeural", "en-US")]
    public async Task The_text_goes_to_the_real_time_api_as_text_in_the_right_voice(string text, string voice, string lang)
    {
        var provider = new StubProvider();
        var client = new AzureSpeechClient(new HttpClient(provider), new AzureSpeechKey("k", "westeurope"),
            Options.Create(new AssistantOptions()));

        Assert.Equal([1, 2, 3], await client.SpeakAsync(text, default));

        Assert.Equal("https://westeurope.tts.speech.microsoft.com/cognitiveservices/v1", provider.Url);
        var ssml = XDocument.Parse(provider.Body).Root!;
        Assert.Equal(lang, ssml.Attribute(XNamespace.Xml + "lang")!.Value);
        var spoken = Assert.Single(ssml.Elements());
        Assert.Equal(voice, spoken.Attribute("name")!.Value);
        // Nothing in the answer becomes a tag.
        Assert.Empty(spoken.Elements());
        Assert.Equal(text, spoken.Value);
    }

    [Theory]
    [InlineData("لديك موعد الساعة 10:00", "لديك موعد الساعة 10:00", "ar", "voice-ar")]
    [InlineData("Tom & \"Jerry\" at 5", "Tom & \"Jerry\" at 5", "en", "voice-en")]
    [InlineData("<speak>Hi</speak>", "speak>Hi</speak>", "en", "voice-en")]   // never markup
    public async Task Speechify_gets_the_text_the_language_and_the_right_voice(string text, string input, string language, string voice)
    {
        var provider = new StubProvider();
        var client = new SpeechifySpeechClient(new HttpClient(provider), new SpeechifyKey("test-key"),
            Options.Create(new AssistantOptions { SpeechifyArabicVoice = "voice-ar", SpeechifyEnglishVoice = "voice-en" }));

        Assert.Equal([1, 2, 3], await client.SpeakAsync(text, default));

        Assert.Equal("https://api.speechify.ai/v1/audio/stream", provider.Url);
        Assert.Equal("Bearer test-key", provider.Authorization);
        Assert.Equal("audio/mpeg", provider.Accept);
        var body = System.Text.Json.JsonDocument.Parse(provider.Body).RootElement;
        Assert.Equal(input, body.GetProperty("input").GetString());
        Assert.Equal(language, body.GetProperty("language").GetString());
        Assert.Equal(voice, body.GetProperty("voice_id").GetString());
        Assert.Equal("simba-3.5", body.GetProperty("model").GetString());
    }

    [Theory]
    [InlineData("Hello, I'm Sina.", true)]
    [InlineData("مرحبا، أنا سينا.", false)]   // already right in Arabic
    public async Task Speechify_is_told_how_to_say_her_name_in_English(string text, bool told)
    {
        var provider = new StubProvider();
        var client = new SpeechifySpeechClient(new HttpClient(provider), new SpeechifyKey("test-key"),
            Options.Create(new AssistantOptions()));

        await client.SpeakAsync(text, default);

        var list = System.Text.Json.JsonDocument.Parse(provider.Body).RootElement.GetProperty("pronunciations");
        Assert.Equal(told ? 1 : 0, list.GetArrayLength());
        if (!told) return;
        Assert.Equal("Sina", list[0].GetProperty("text").GetString());
        Assert.Equal("s ˈiː n ə", list[0].GetProperty("ipa").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.PaymentRequired)]   // the month's free characters are used up
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_refusal_from_Speechify_is_an_error_without_the_text(HttpStatusCode status)
    {
        var client = new SpeechifySpeechClient(new HttpClient(new StubProvider { Status = status }), new SpeechifyKey("test-key"),
            Options.Create(new AssistantOptions()));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.SpeakAsync("Ahmad is next", default));

        Assert.Equal(status, error.StatusCode);
        Assert.DoesNotContain("Ahmad", error.ToString());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("k", true)]
    public void Speechify_speaks_only_with_a_key(string? key, bool configured) =>
        Assert.Equal(configured, new SpeechifySpeechClient(new HttpClient(), new SpeechifyKey(key),
            Options.Create(new AssistantOptions())).IsConfigured);

    [Theory]
    [InlineData(null, "westeurope", false)]
    [InlineData("k", null, false)]
    [InlineData("k", "evil.test/", false)]
    [InlineData("k", "westeurope", true)]
    public void There_is_a_voice_only_with_a_key_and_a_region(string? key, string? region, bool configured) =>
        Assert.Equal(configured, new AzureSpeechClient(new HttpClient(), new AzureSpeechKey(key, region),
            Options.Create(new AssistantOptions())).IsConfigured);

    // ── the endpoint ────────────────────────────────────────────────────────

    [Fact]
    public async Task An_answer_comes_back_as_mp3_until_the_clinics_daily_cap()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var voice = new FakeVoice();
        await using var api = Api(clinic, voice, cap: 15);
        var client = Client(api, (await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);

        var first = await SpeakAsync(client, "**Ten chars");   // "Ten chars." is 10
        var second = await SpeakAsync(client, "Ten chars");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("audio/mpeg", first.Content.Headers.ContentType!.MediaType);
        Assert.Equal([9, 9], await first.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("speech_daily_limit", await second.Content.ReadAsStringAsync());
        Assert.Equal(["Ten chars."], voice.Spoken);

        await using var db = clinic.Db();
        var row = await db.AssistantUsage.SingleAsync(u => u.ClinicId == clinic.ClinicId);
        Assert.Equal((10, 0), (row.SpeechCharacters, row.MessageCount));
        var settings = await client.GetStringAsync("api/v1/admin/settings/clinic");
        Assert.Contains("\"assistantSpeaks\":true", settings);
        Assert.Contains("\"assistantVoiceProvider\":\"Fake\"", settings);
    }

    [Fact]
    public async Task With_the_switch_off_or_no_key_nothing_is_read()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var voice = new FakeVoice { IsConfigured = false };
        await using var api = Api(clinic, voice);
        var client = Client(api, session.AccessToken);

        var off = await SpeakAsync(client, "Hello");
        await clinic.SetAssistantAsync(true);
        var noKey = await SpeakAsync(client, "Hello");
        var empty = await SpeakAsync(client, " ** ");

        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, noKey.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Empty(voice.Spoken);
        Assert.Contains("\"assistantSpeaks\":false", await client.GetStringAsync("api/v1/admin/settings/clinic"));
    }

    [Fact]
    public async Task A_provider_that_fails_is_a_502()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        await using var api = Api(clinic, new FakeVoice { Fails = true });
        var client = Client(api, (await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);

        Assert.Equal(HttpStatusCode.BadGateway, (await SpeakAsync(client, "Hello")).StatusCode);
    }

    private static Task<HttpResponseMessage> SpeakAsync(HttpClient client, string text) =>
        client.PostAsJsonAsync("api/v1/admin/assistant/speech", new { text });

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Api(
        SignInFixture clinic, ISpeechClient voice, int cap = 1000) =>
        clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISpeechClient>();
            services.AddSingleton(voice);
            services.PostConfigure<AssistantOptions>(o => o.DailySpeechCharactersPerClinic = cap);
        }));

    private static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, string accessToken)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private sealed class FakeVoice : ISpeechClient
    {
        public string Provider => "Fake";
        public bool IsConfigured { get; init; } = true;
        public bool Fails { get; init; }
        public List<string> Spoken { get; } = [];

        public Task<byte[]> SpeakAsync(string text, CancellationToken ct)
        {
            if (Fails) throw new HttpRequestException("no", null, HttpStatusCode.Unauthorized);
            Spoken.Add(text);
            return Task.FromResult<byte[]>([9, 9]);
        }
    }

    private sealed class StubProvider : HttpMessageHandler
    {
        public string Url { get; private set; } = "";
        public string Body { get; private set; } = "";
        public string? Authorization { get; private set; }
        public string? Accept { get; private set; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri!.ToString();
            Body = await request.Content!.ReadAsStringAsync(ct);
            Authorization = request.Headers.Authorization?.ToString();
            Accept = request.Headers.Accept.ToString();
            return new HttpResponseMessage(Status) { Content = new ByteArrayContent([1, 2, 3]) };
        }
    }
}
