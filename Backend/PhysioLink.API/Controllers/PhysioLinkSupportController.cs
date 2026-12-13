using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PhysioLink.API.RateLimiting;
using PhysioLink.API.Support;
using PhysioLink.Application.DTOs.Support;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.API.Controllers
{
    // For the PhysioLink team only: creates a clinic's owner profile and resets a
    // forgotten owner password. See docs/profiles-rbac/DEPLOY.md.
    //
    // Opened by the support key, not by a clinic or patient login. AllowAnonymous
    // only means "no login": RequireSupportKey still applies.
    [AllowAnonymous]
    [RequireSupportKey]
    [EnableRateLimiting(RateLimitingExtensions.SupportPolicy)]
    [ApiController]
    [Route("api/internal/support")]
    public class PhysioLinkSupportController : ControllerBase
    {
        private readonly ISupportService _support;

        public PhysioLinkSupportController(ISupportService support)
        {
            _support = support;
        }

        [HttpGet("clinics")]
        public async Task<IActionResult> GetClinics(CancellationToken ct) =>
            Ok(await _support.GetClinicsAsync(ct));

        [HttpPost("clinics/{clinicId:guid}/owners")]
        public async Task<IActionResult> CreateOwner(Guid clinicId, [FromBody] CreateOwnerDto dto, CancellationToken ct)
        {
            var result = await _support.CreateOwnerAsync(clinicId, dto, ct);
            return result.Outcome switch
            {
                SupportOutcome.Ok => StatusCode(StatusCodes.Status201Created, result.Owner),
                SupportOutcome.Conflict => Conflict(new { message = "This clinic already has an active owner with this name." }),
                _ => NotFound(new { message = "Clinic not found." })
            };
        }

        [HttpPost("owners/{profileId:guid}/reset-password")]
        public async Task<IActionResult> ResetOwnerPassword(Guid profileId, [FromBody] ResetOwnerPasswordDto dto, CancellationToken ct)
        {
            var result = await _support.ResetOwnerPasswordAsync(profileId, dto, ct);
            return result.Outcome switch
            {
                SupportOutcome.Ok => Ok(result.Owner),
                SupportOutcome.Conflict => Conflict(new { message = "This owner profile is inactive." }),
                _ => NotFound(new { message = "Owner profile not found." })
            };
        }
    }
}
