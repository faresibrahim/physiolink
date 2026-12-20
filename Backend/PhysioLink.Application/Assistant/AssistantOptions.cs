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
}
