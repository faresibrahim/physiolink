using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.Controllers;

// The assistant panel in the layout (_AssistantPanel.cshtml, wwwroot/js/assistant.js)
// posts here. The panel only forwards: the API runs the agent as the unlocked profile,
// so it sees exactly what that profile sees.
public class AssistantController : BaseController
{
    // The API refuses anything longer.
    public const int MaxMessageLength = 2000;

    private readonly ApiClient _apiClient;

    public AssistantController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    public record SendForm(string? Message);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Send([FromBody] SendForm? form)
    {
        var message = form?.Message?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > MaxMessageLength)
            return BadRequest(new { message = L["Write a message of up to 2000 characters."].Value });

        var reply = await _apiClient.AskAssistantAsync(message);
        if (reply is null)
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = L["Something went wrong. Please try again."].Value });

        return Json(new { text = reply.Text });
    }
}
