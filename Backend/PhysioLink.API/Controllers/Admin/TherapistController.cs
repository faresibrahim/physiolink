using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.API.Controllers
{
    [Authorize(Policy = AuthPolicies.Profile)]
    [ApiController]
    [Route("api/v1")]
    public class TherapistController : ControllerBase
    {
        private readonly IAdminTherapistService _adminTherapistService;
        public TherapistController(IAdminTherapistService adminTherapistService)
        {
            _adminTherapistService = adminTherapistService;
        }

        [HttpGet("admin/therapists")]
        public async Task<IActionResult> GetAllTherapists(int page = 1, int pageSize = 10)
        {
            var result = await _adminTherapistService.GetAllAsync(page, pageSize);
            return Ok(result);
        }


        [HttpGet("admin/therapists/{id}")]
        public async Task<IActionResult> GetTherapistById (Guid id)
        {
            var result = await _adminTherapistService.GetByIdAsync(id);
            if (result == null ) return NotFound();
            return Ok(result);
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPost("admin/therapists")]
        public async Task<IActionResult> CreateTherapist([FromBody] CreateTherapistDto createTherapistDto)
        {
            var result = await _adminTherapistService.CreateAsync(createTherapistDto);
            return CreatedAtAction(nameof(GetTherapistById), new { id = result.TherapistId }, result);
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpPut("admin/therapists/{id}")]
        public async Task<IActionResult> UpdateTherapist(Guid id, [FromBody] UpdateTherapistDto updateTherapistDto)
        {
            var result = await _adminTherapistService.UpdateAsync(id, updateTherapistDto);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpDelete("admin/therapists/{id}")]
        // ?moveTo=<therapistId> hands their patients to that therapist; without it they become unassigned.
        public async Task<IActionResult> DeleteAsync(Guid id, [FromQuery] Guid? moveTo = null)
        {
            var result = await _adminTherapistService.DeleteAsync(id, moveTo);
            return result.Outcome switch
            {
                DeleteTherapistOutcome.Removed => NoContent(),
                DeleteTherapistOutcome.TargetNotFound => NotFound(new
                {
                    message = "The therapist to move the patients to was not found.",
                    code = "target_not_found"
                }),
                _ => NotFound()
            };
        }


    }



}