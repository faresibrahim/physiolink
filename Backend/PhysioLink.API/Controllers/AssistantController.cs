using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PhysioLink.API.RateLimiting;
using PhysioLink.Infrastructure.Assistant;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;


[ApiController]
[Route("api/v1/admin/assistant")]
public class AssistantController(
    AssistantService assistant,
    IOptions<AssistantOptions> options,
    IClinicSettingsService clinicSettings,
    IAssistantUsage usage,
    ISpeechClient speech,
    ILogger<AssistantController> logger) : ControllerBase
{
    // History: the chat so far, whole exchanges, oldest first (AssistantHistory). Kept by
    // the panel in the page only.
    public record AskRequest(string Message, List<HistoryTurn>? History = null);

    [HttpPost("messages")]
    [EnableRateLimiting(RateLimitingExtensions.AssistantPolicy)]   // per profile, a minute
    public async Task<IActionResult> Ask(AskRequest request, CancellationToken ct)
    {
        // The owner's switch (Settings). Off by default: the assistant sends clinic data to
        // an outside model provider, so nothing reaches the model until the owner says so.
        if (!await clinicSettings.IsAssistantEnabledAsync(ct))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Sina is turned off for this clinic.",
                code = "assistant_disabled"
            });

        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 2000)
            return BadRequest("Message is required and must be at most 2000 characters.");
        if (AssistantHistory.Validate(request.History) is { } historyError)
            return BadRequest(historyError);

        // The clinic's daily cap, counted before the model is called: a question that fails
        // later still cost tokens. Checked last, so a refused request costs no place.
        if (!await usage.TryCountMessageAsync(ct))
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                message = "Sina has answered as many questions as it can today for this clinic. Try again tomorrow.",
                code = "assistant_daily_limit"
            });

        // The whole request gets a time limit, then we give up.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));

        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Hebron");
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);

            var reply = await assistant.AskAsync(
                AssistantHistory.ToTurns(request.History), request.Message, AssistantPrompts.Build(now), timeout.Token);

            return Ok(reply);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StatusCode(504, "The assistant took too long. Please try again.");
        }
    }

    public record SpeechRequest(string Text);

    // One of Sina's answers read aloud, as MP3. Not stored here or by the provider. The text
    // can name patients: never log it.
    [HttpPost("speech")]
    [EnableRateLimiting(RateLimitingExtensions.AssistantSpeechPolicy)]
    public async Task<IActionResult> Speak(SpeechRequest request, CancellationToken ct)
    {
        if (!await clinicSettings.IsAssistantEnabledAsync(ct))
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                message = "Sina is turned off for this clinic.",
                code = "assistant_disabled"
            });

        if (request.Text.Length > 8000)
            return BadRequest(new { message = "The text is too long to read aloud." });
        var text = SpeechText.Plain(request.Text);
        if (text.Length == 0)
            return BadRequest(new { message = "There is nothing to read aloud." });

        if (!speech.IsConfigured)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                message = "Sina's voice is not set up.",
                code = "speech_unavailable"
            });
        if (!await usage.TryCountSpeechAsync(text.Length, ct))
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                message = "Sina has read aloud as much as it can today for this clinic.",
                code = "speech_daily_limit"
            });

        try
        {
            return File(await speech.SpeakAsync(text, ct), "audio/mpeg");
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            // The status only: a wrong key is 401, a used-up plan 402 (Speechify) or 429.
            logger.LogWarning("Sina's voice failed: {Status}", (ex as HttpRequestException)?.StatusCode?.ToString() ?? ex.GetType().Name);
            return StatusCode(StatusCodes.Status502BadGateway, new { message = "Could not read the answer aloud." });
        }
    }
}