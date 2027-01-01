using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Infrastructure.Assistant;

/// <summary>The Speechify API key (SPEECHIFY_API_KEY).</summary>
public record SpeechifyKey(string? Key);

// Sina's voice: Speechify's text to speech. The text it is sent can name patients, and
// Speechify stores it unless a contract with them says otherwise. Never log the text.
// https://docs.speechify.ai/build/api-reference/v1/audio/stream.md
public class SpeechifySpeechClient(HttpClient http, SpeechifyKey key, IOptions<AssistantOptions> options) : ISpeechClient
{
    // The audio itself; /v1/audio/speech wraps the same in base64 and takes less text.
    private const string Url = "https://api.speechify.ai/v1/audio/stream";
    private const string Model = "simba-3.5";   // the only one that speaks Arabic

    // "SEE-na". Left to itself the English voice says "SIGH-na"; the Arabic is right already.
    private static readonly object[] EnglishPronunciations = [new { text = "Sina", ipa = "s ˈiː n ə" }];

    public string Provider => "Speechify";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(key.Key);

    public async Task<byte[]> SpeakAsync(string text, CancellationToken ct)
    {
        if (!IsConfigured) throw new InvalidOperationException("SPEECHIFY_API_KEY is not configured.");

        var arabic = SpeechText.IsArabic(text);
        using var request = new HttpRequestMessage(HttpMethod.Post, Url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Key!.Trim());
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("audio/mpeg"));
        request.Content = JsonContent.Create(new
        {
            // Text that starts with <speak> would be read as markup.
            input = text.TrimStart('<'),
            voice_id = arabic ? options.Value.SpeechifyArabicVoice : options.Value.SpeechifyEnglishVoice,
            model = Model,
            language = arabic ? "ar" : "en",
            // Times and counts, which most answers have, as words.
            options = new { text_normalization = true },
            pronunciations = arabic ? [] : EnglishPronunciations
        });

        // Read to the end here, so audio that breaks off is an error and is never played.
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
}
