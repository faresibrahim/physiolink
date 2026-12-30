namespace PhysioLink.Application.Assistant;

/// <summary>
/// The signed-in clinic's use of the assistant today (clinic local time): the daily cap
/// and the token counts (AssistantUsage rows).
/// </summary>
public interface IAssistantUsage
{
    /// <summary>
    /// Counts one question, unless the clinic has had its daily cap. False: refuse it,
    /// and nothing was counted. Safe when several questions arrive at once.
    /// </summary>
    Task<bool> TryCountMessageAsync(CancellationToken ct = default);

    /// <summary>
    /// Counts characters about to be read aloud, unless they would pass the clinic's daily
    /// cap. False: don't read them, and nothing was counted.
    /// </summary>
    Task<bool> TryCountSpeechAsync(int characters, CancellationToken ct = default);

    /// <summary>Adds one model call's tokens to today's row.</summary>
    Task AddTokensAsync(TokenUsage usage, CancellationToken ct = default);
}
