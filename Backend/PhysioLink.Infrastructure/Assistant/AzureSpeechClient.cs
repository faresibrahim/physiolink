using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Options;
using PhysioLink.Application.Assistant;

namespace PhysioLink.Infrastructure.Assistant;

/// <summary>The key and region of the Azure Speech resource (AZURE_SPEECH_KEY, AZURE_SPEECH_REGION).</summary>
public record AzureSpeechKey(string? Key, string? Region);

// Sina's voice when there is an Azure key and no Speechify one: Azure's real-time text to
// speech, which doesn't store the text. Answers name patients: never log the text, and don't move this to the batch
// API, which does store it.
// https://learn.microsoft.com/azure/ai-services/speech-service/rest-text-to-speech
public partial class AzureSpeechClient(HttpClient http, AzureSpeechKey key, IOptions<AssistantOptions> options) : ISpeechClient
{
    // 48 kHz: the provider's clearest voice model.
    private const string Format = "audio-48khz-96kbitrate-mono-mp3";
    private static readonly XNamespace Ssml = "http://www.w3.org/2001/10/synthesis";

    public string Provider => "Microsoft Azure";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(key.Key) && key.Region is { } region && RegionName().IsMatch(region);

    public async Task<byte[]> SpeakAsync(string text, CancellationToken ct)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("AZURE_SPEECH_KEY and AZURE_SPEECH_REGION are not configured.");

        var voice = SpeechText.IsArabic(text) ? options.Value.ArabicVoice : options.Value.EnglishVoice;
        using var request = new HttpRequestMessage(
            HttpMethod.Post, $"https://{key.Region}.tts.speech.microsoft.com/cognitiveservices/v1");
        request.Headers.Add("Ocp-Apim-Subscription-Key", key.Key);
        request.Headers.Add("X-Microsoft-OutputFormat", Format);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PhysioLink", "1.0"));
        request.Content = new StringContent(ToSsml(text, voice), Encoding.UTF8, "application/ssml+xml");

        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    // Built as XML, so nothing in the text can be read as a tag.
    private static string ToSsml(string text, string voice) =>
        new XElement(Ssml + "speak",
            new XAttribute("version", "1.0"),
            new XAttribute(XNamespace.Xml + "lang", string.Join('-', voice.Split('-').Take(2))),
            new XElement(Ssml + "voice", new XAttribute("name", voice), text))
        .ToString(SaveOptions.DisableFormatting);

    [GeneratedRegex("^[a-z0-9]+$")]
    private static partial Regex RegionName();
}
