using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.API.Controllers.Admin
{
    [Authorize(Policy = AuthPolicies.Profile, Roles = ProfileRoles.Owner)]
    [ApiController]
    [Route("api/v1/admin/dashboard")]
    public class AdminDashboardController : ControllerBase
    {
        private readonly IAdminDashboardService _adminDashboardService;

        public AdminDashboardController(IAdminDashboardService adminDashboardService)
        {
            _adminDashboardService = adminDashboardService;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var result = await _adminDashboardService.GetAsync();
            return Ok(result);
        }

        [HttpGet("insights")]
        public async Task<IActionResult> GetInsights()
        {
            var result = await _adminDashboardService.GetInsightsAsync();
            return Ok(result);
        }

        [HttpGet("activity")]
        public async Task<IActionResult> GetActivity()
        {
            var result = await _adminDashboardService.GetActivityAsync();
            return Ok(result);
        }
    }
}
