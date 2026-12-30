namespace PhysioLink.Application.Assistant;

/// <summary>Turns one of Sina's answers into speech.</summary>
public interface ISpeechClient
{
    /// <summary>The company that receives the text, as Settings names it.</summary>
    string Provider { get; }

    /// <summary>False without a key: the panel then uses the browser's own voice.</summary>
    bool IsConfigured { get; }

    /// <summary>The text (already plain, see SpeechText) as MP3. Throws when the provider fails.</summary>
    Task<byte[]> SpeakAsync(string text, CancellationToken ct);
}
