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

        // A therapist's PIN or an owner's password, their own. Refusals carry a code for the
        // panel. A wrong current one is a 400, not a 401: the panel treats 401 as an expired
        // access token and would refresh and retry.
        [Authorize(Policy = AuthPolicies.Profile)]
        [AllowTemporarySecret]
        [EnableRateLimiting(RateLimitingExtensions.AuthPolicy)]
        [HttpPost("me/secret")]
        public async Task<IActionResult> ChangeSecret([FromBody] ChangeSecretDto request, CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();

            var result = await _profiles.ChangeSecretAsync(profileId, request, ct);
            return result.Outcome switch
            {
                ChangeSecretOutcome.Ok => Ok(result.Session),
                ChangeSecretOutcome.WrongSecret => BadRequest(new { message = "The current PIN or password is wrong.", code = "wrong_secret" }),
                ChangeSecretOutcome.Locked => StatusCode(StatusCodes.Status423Locked, new { message = "This profile is locked.", code = "locked" }),
                ChangeSecretOutcome.InvalidSecret => BadRequest(new { message = "The new PIN must be 6 digits, and a password 8 to 128 characters.", code = "invalid_secret" }),
                ChangeSecretOutcome.WeakSecret => BadRequest(new { message = "The new PIN is too easy to guess.", code = "weak_secret" }),
                ChangeSecretOutcome.SameSecret => BadRequest(new { message = "The new PIN or password must be different.", code = "same_secret" }),
                _ => Unauthorized()
            };
        }

        // Back to the picker. Other devices stay signed in, and so does the clinic.
        [Authorize(Policy = AuthPolicies.Profile)]
        [AllowTemporarySecret]
        [HttpPost("switch")]
        public async Task<IActionResult> Switch([FromBody] RefreshRequestDto request, CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();

            await _profiles.SwitchAsync(profileId, request.RefreshToken, ct);
            return NoContent();
        }
    }
}
