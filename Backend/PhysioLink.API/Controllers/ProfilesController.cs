using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PhysioLink.API.Authorization;
using PhysioLink.API.Extensions;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Profiles;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.API.Controllers
{
    // The profile picker. Listing and unlocking are the only two things the shared
    // clinic login can do.
    [ApiController]
    [Route("api/v1/profiles")]
    public class ProfilesController : ControllerBase
    {
        private readonly IProfileAccessService _profiles;
        private readonly IProfileManagementService _management;
        private readonly IProfilePhotoService _photos;

        public ProfilesController(IProfileAccessService profiles, IProfileManagementService management,
            IProfilePhotoService photos)
        {
            _profiles = profiles;
            _management = management;
            _photos = photos;
        }

        [Authorize(Policy = AuthPolicies.ClinicSession)]
        [HttpGet]
        public async Task<IActionResult> GetProfiles(CancellationToken ct)
        {
            if (!await IsClinicSessionCurrentAsync(ct)) return Challenge();

            return Ok(await _profiles.GetProfilesAsync(ct));
        }

        // A profile's picture, for the tiles. Shown to the clinic login like the names are.
        [Authorize(Policy = AuthPolicies.ClinicSession)]
        [HttpGet("{id:guid}/photo")]
        public async Task<IActionResult> GetPhoto(Guid id, CancellationToken ct)
        {
            if (!await IsClinicSessionCurrentAsync(ct)) return Challenge();

            var photo = await _photos.GetAsync(id, ct);
            if (photo == null) return NotFound();
            return File(photo.Content, photo.ContentType);
        }

        // Limited like the login, on top of the lockout.
        [Authorize(Policy = AuthPolicies.ClinicSession)]
        [EnableRateLimiting(RateLimitingExtensions.AuthPolicy)]
        [HttpPost("{id:guid}/unlock")]
        public async Task<IActionResult> Unlock(Guid id, [FromBody] UnlockProfileDto request, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();
            if (!await IsClinicSessionCurrentAsync(ct)) return Challenge();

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

        // The signed-in profile as the picker shows it, for its own Settings page.
        [Authorize(Policy = AuthPolicies.Profile)]
        [HttpGet("me")]
        public async Task<IActionResult> GetMe(CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();

            var me = (await _profiles.GetProfilesAsync(ct)).FirstOrDefault(p => p.ProfileId == profileId);
            return me == null ? NotFound() : Ok(me);
        }

        // Only your own picture: nobody sets someone else's.
        [Authorize(Policy = AuthPolicies.Profile)]
        [HttpPut("me/photo")]
        [RequestSizeLimit(ProfilePhotoService.MaxPhotoRequestBytes)]
        public async Task<IActionResult> SetPhoto(IFormFile file, CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "No file was uploaded." });

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);

            try
            {
                return await _photos.SetAsync(profileId, stream.ToArray(), ct) ? NoContent() : NotFound();
            }
            catch (ProfilePhotoValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [Authorize(Policy = AuthPolicies.Profile)]
        [HttpDelete("me/photo")]
        public async Task<IActionResult> RemovePhoto(CancellationToken ct)
        {
            if (User.GetProfileId() is not { } profileId) return Unauthorized();

            return await _photos.RemoveAsync(profileId, ct) ? NoContent() : NotFound();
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

        // A clinic token lasts an hour and can't be taken back, but it stops opening the
        // picker when the clinic password changes. Challenge() and not a bare 401: that is
        // how the panel tells an ended token from a wrong PIN.
        private async Task<bool> IsClinicSessionCurrentAsync(CancellationToken ct) =>
            User.GetApplicationUserId() is { } userId
            && await _profiles.IsClinicSessionCurrentAsync(userId, User.FindFirst(AuthClaims.PasswordStamp)?.Value, ct);

        // ── Management: the owner, on other people's profiles ────────────────

        [Authorize(Policy = AuthPolicies.Profile, Roles = ProfileRoles.Owner)]
        [HttpGet("therapists")]
        public async Task<IActionResult> GetTherapistPins(CancellationToken ct) =>
            Ok(await _management.GetTherapistPinsAsync(ct));

        [Authorize(Policy = AuthPolicies.Profile, Roles = ProfileRoles.Owner)]
        [HttpPost("{id:guid}/reset-pin")]
        public async Task<IActionResult> ResetPin(Guid id, [FromBody] ResetPinDto request, CancellationToken ct)
        {
            var profile = await _management.ResetPinAsync(id, request.TemporaryPin, ct);
            return profile == null ? NotFound() : Ok(profile);
        }

        // "unlock-account", not "unlock": that one is how a profile is opened.
        [Authorize(Policy = AuthPolicies.Profile, Roles = ProfileRoles.Owner)]
        [HttpPost("{id:guid}/unlock-account")]
        public async Task<IActionResult> UnlockAccount(Guid id, CancellationToken ct)
        {
            var profile = await _management.UnlockAccountAsync(id, ct);
            return profile == null ? NotFound() : Ok(profile);
        }

        // Owner profiles only, and never the last one. A therapist's ends when the
        // therapist is removed. No panel page calls this yet.
        [Authorize(Policy = AuthPolicies.Profile, Roles = ProfileRoles.Owner)]
        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> RemoveOwner(Guid id, CancellationToken ct)
        {
            if (User.GetProfileId() is not { } actingProfileId) return Unauthorized();

            return await _management.RemoveOwnerAsync(actingProfileId, id, ct) switch
            {
                RemoveOwnerOutcome.Ok => NoContent(),
                RemoveOwnerOutcome.Yourself => Conflict(new { message = "You can't remove your own profile.", code = "yourself" }),
                RemoveOwnerOutcome.LastOwner => Conflict(new { message = "A clinic needs at least one owner.", code = "last_owner" }),
                _ => NotFound()
            };
        }
    }
}
