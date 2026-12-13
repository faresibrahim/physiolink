using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PhysioLink.API.Authorization;
using PhysioLink.API.Extensions;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.API.Controllers
{
    // The profile picker. Listing and unlocking are the only two things the shared
    // clinic login can do.
    [ApiController]
    [Route("api/v1/profiles")]
    public class ProfilesController : ControllerBase
    {
        private readonly IProfileAccessService _profiles;

        public ProfilesController(IProfileAccessService profiles)
        {
            _profiles = profiles;
        }

        [Authorize(Policy = AuthPolicies.ClinicSession)]
        [HttpGet]
        public async Task<IActionResult> GetProfiles(CancellationToken ct) =>
            Ok(await _profiles.GetProfilesAsync(ct));

        // Limited like the login, on top of the lockout.
        [Authorize(Policy = AuthPolicies.ClinicSession)]
        [EnableRateLimiting(RateLimitingExtensions.AuthPolicy)]
        [HttpPost("{id:guid}/unlock")]
        public async Task<IActionResult> Unlock(Guid id, [FromBody] UnlockProfileDto request, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();

            var result = await _profiles.UnlockAsync(userId, id, request, ct);
            return result.Outcome switch
            {
                UnlockOutcome.Ok => Ok(result.Session),
                UnlockOutcome.Locked => StatusCode(StatusCodes.Status423Locked, new { message = "This profile is locked." }),
                UnlockOutcome.NotSet => Conflict(new { message = "This profile has no PIN or password yet." }),
                UnlockOutcome.MalformedPin => BadRequest(new { message = "The PIN must be 6 digits." }),
                // An unknown profile gets exactly this too.
                _ => Unauthorized(new { message = "Wrong PIN or password." })
            };
        }

        // Anonymous because the 15-minute access token has usually run out by now: the
        // refresh token in the body is the proof.
        [AllowAnonymous]
        [HttpPost("refresh")]
        public async Task<IActionResult> Refresh([FromBody] RefreshRequestDto request, CancellationToken ct)
        {
            var session = await _profiles.RefreshAsync(request.RefreshToken, ct);
            return session == null ? Unauthorized() : Ok(session);
        }

        // Back to the picker. Other devices stay signed in, and so does the clinic.
        [Authorize(Policy = AuthPolicies.Profile)]
        [HttpPost("switch")]
        public async Task<IActionResult> Switch([FromBody] RefreshRequestDto request, CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();

            await _profiles.SwitchAsync(profileId, request.RefreshToken, ct);
            return NoContent();
        }
    }
}
