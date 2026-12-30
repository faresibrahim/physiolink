namespace PhysioLink.Application.Assistant;

/// <summary>The "Assistant" section of configuration. On a server: Assistant__Model and so on.</summary>
public class AssistantOptions
{
    public const string Section = "Assistant";

    // No default on purpose: the model is chosen in configuration only.
    public string Model { get; set; } = "";
    public int MaxTokens { get; set; } = 1024;

    // For the whole request, every model call and tool included.
    public int TimeoutSeconds { get; set; } = 30;

    // Questions a clinic may ask in one day (clinic local time), all profiles together:
    // the cap on what one clinic can cost. 0 or less turns Sina off for every clinic.
    public int DailyMessagesPerClinic { get; set; } = 200;

    // Questions one profile may send a minute: stops a stuck key or a script, not a
    // person typing.
    public int MessagesPerMinutePerProfile { get; set; } = 10;

    // Sina's voice (SpeechifySpeechClient). Aseel, from the Emirates, is Speechify's only
    // recommended Arabic woman; she speaks English too, so Sina is one person in both.
    public string SpeechifyArabicVoice { get; set; } = "aseel";
    public string SpeechifyEnglishVoice { get; set; } = "aseel";

    // The same with Azure (AzureSpeechClient). Jordanian is the nearest to Palestinian it has.
    public string ArabicVoice { get; set; } = "ar-JO-SanaNeural";
    public string EnglishVoice { get; set; } = "en-US-AvaMultilingualNeural";

    // Characters read aloud for a clinic in one day: the cap on what its voice can cost.
    // 0 or less keeps Sina silent; answers in writing go on.
    public int DailySpeechCharactersPerClinic { get; set; } = 60000;
}
