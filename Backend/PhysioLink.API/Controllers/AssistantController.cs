using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PhysioLink.Infrastructure.Assistant;
using PhysioLink.Application.Assistant;
using System;
using System.Threading;
using System.Threading.Tasks;


[ApiController]
[Route("api/v1/admin/assistant")]
public class AssistantController(AssistantService assistant, IOptions<AssistantOptions> options) : ControllerBase
{
    public record AskRequest(string Message);

    [HttpPost("messages")]
    public async Task<IActionResult> Ask(AskRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message) || request.Message.Length > 2000)
            return BadRequest("Message is required and must be at most 2000 characters.");

        // The whole request gets a time limit, then we give up.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));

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