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
}
