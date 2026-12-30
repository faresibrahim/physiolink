using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.API.Extensions;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.DTOs.Clinics;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.API.Controllers.Admin
{
    // The admin panel's Settings page: the current clinic's details and logo, and the
    // password of the shared clinic login. Unlocked profiles only (patients' JWTs carry a
    // ClinicId too). The clinic always comes from the JWT. Errors are { message } bodies;
    // validation failures are the usual ValidationProblemDetails. Only the owner changes
    // anything; a therapist can read, because printed notes show the details and logo.
    [Authorize(Policy = AuthPolicies.Profile)]
    [ApiController]
    [Route("api/v1/admin/settings")]
    public class AdminSettingsController : ControllerBase
    {
        private readonly IClinicSettingsService _settings;
        private readonly IAuthService _authService;

        public AdminSettingsController(IClinicSettingsService settings, IAuthService authService)
        {
            _settings = settings;
            _authService = authService;
        }

        [HttpGet("clinic")]
        public async Task<IActionResult> GetClinic([FromServices] ISpeechClient speech, CancellationToken ct)
        {
            var result = await _settings.GetAsync(ct);
            if (result == null) return NotFound();
            result.AssistantSpeaks = speech.IsConfigured;
            result.AssistantVoiceProvider = speech.IsConfigured ? speech.Provider : null;
            return Ok(result);
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPut("clinic")]
        public async Task<IActionResult> UpdateClinic([FromBody] UpdateClinicSettingsDto request, CancellationToken ct)
        {
            var result = await _settings.UpdateAsync(request, ct);
            if (result == null) return NotFound();
            return Ok(result);
        }

        // The clinic's working hours, in clinic-local hours. A 409 means booked or requested
        // slots sit outside the new window; it carries how many, nothing about whose.
        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPut("clinic/hours")]
        public async Task<IActionResult> SetWorkingHours([FromBody] UpdateWorkingHoursDto request, CancellationToken ct)
        {
            try
            {
                var result = await _settings.SetWorkingHoursAsync(request, ct);
                if (result == null) return NotFound();
                return Ok(result);
            }
            catch (WorkingHoursConflictException ex)
            {
                return Conflict(new
                {
                    message = "Move or cancel the upcoming appointments outside these hours first.",
                    code = "slots_outside_hours",
                    slots = ex.Slots
                });
            }
        }

        // The owner's switch for the AI assistant. While it is off the assistant endpoint
        // refuses the clinic.
        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPut("clinic/assistant")]
        public async Task<IActionResult> SetAssistant([FromBody] UpdateAssistantSettingsDto request, CancellationToken ct)
        {
            var result = await _settings.SetAssistantEnabledAsync(request.Enabled!.Value, ct);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpGet("clinic/logo")]
        public async Task<IActionResult> GetLogo(CancellationToken ct)
        {
            var logo = await _settings.GetLogoAsync(ct);
            if (logo == null) return NotFound();
            return File(logo.Content, logo.ContentType);
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPut("clinic/logo")]
        [RequestSizeLimit(ClinicSettingsService.MaxLogoRequestBytes)]
        public async Task<IActionResult> SetLogo(IFormFile file, CancellationToken ct)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "No file was uploaded." });

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);

            try
            {
                var result = await _settings.SetLogoAsync(stream.ToArray(), ct);
                if (result == null) return NotFound();
                return Ok(result);
            }
            catch (LogoValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpDelete("clinic/logo")]
        public async Task<IActionResult> RemoveLogo(CancellationToken ct)
        {
            var removed = await _settings.RemoveLogoAsync(ct);
            if (!removed) return NotFound();
            return NoContent();
        }

        // Signs every other device out, open profiles included, and returns a new clinic
        // session for this one.
        // A wrong current password is a 400, not a 401: the panel treats 401 as an
        // expired access token and would refresh and retry.
        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPost("password")]
        public async Task<IActionResult> ChangePassword([FromBody] ChangeAdminPasswordDto request)
        {
            var userId = User.GetApplicationUserId();
            if (userId == null) return Unauthorized();

            var result = await _authService.ChangePasswordWithCurrentAsync(
                userId.Value, request.CurrentPassword, request.NewPassword, request.RefreshToken);
            if (result == null)
                return BadRequest(new { message = "The current password is incorrect." });

            return Ok(result);
        }
    }
}
