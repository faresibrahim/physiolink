using Microsoft.AspNetCore.Mvc;
using PhysioLink.Infrastructure.Assistant;
using PhysioLink.Application.Assistant;
using System;
using System.Threading;
using System.Threading.Tasks;


[ApiController]
[Route("api/v1/admin/assistant")]
public class AssistantController(AssistantService assistant) : ControllerBase
{
    public record AskRequest(string Message);

    [HttpPost("messages")]
    public async Task<IActionResult> Ask(AskRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 2000)
            return BadRequest("Message is required and must be at most 2000 characters.");

        // The whole request gets 30 seconds, then we give up.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));

        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Hebron");
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);

            var reply = await assistant.AskAsync(
                request.Message, AssistantPrompts.Build(now), timeout.Token);

            return Ok(reply);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return StatusCode(504, "The assistant took too long. Please try again.");
        }
    }
}