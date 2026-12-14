using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers
{
    // Clinic-wide numbers, so the owner's only. A therapist is sent to the appointments.
    [Authorize(Roles = PanelUser.Owner)]
    public class DashboardController : BaseController
    {
        private readonly ApiClient _apiClient;
        private readonly IConfiguration _configuration;
        public DashboardController(ApiClient apiClient, IConfiguration configuration)
        {
            _apiClient = apiClient;
            _configuration = configuration;
        }

        
        public async Task<IActionResult> Index()
        {
            ViewData["Title"] = "Dashboard";
            var viewModel = new DashboardViewModel();

            var dashboard          = await _apiClient.GetDashboardStatsAsync();
            var appointments       = await _apiClient.GetUpcomingAppointmentsAsync(5);
            var recentPatients     = await _apiClient.GetRecentPatientsAsync(5);

            if (dashboard != null)
            {
                viewModel.TherapistCount       = dashboard.TherapistCount;
                viewModel.PatientCount         = dashboard.PatientCount;
                viewModel.TodayAppointments = dashboard.AppointmentsToday;
                viewModel.ActiveAssignment     = dashboard.ActiveAssignmentCount;
            }

            viewModel.UpcomingAppointments = appointments?.Items ?? [];
            viewModel.RecentPatients       = recentPatients?.Items ?? [];

            // DashboardDesign=Classic (appsettings or environment variable) brings back
            // the previous dashboard, Index.cshtml, without a code change.
            if (string.Equals(_configuration["DashboardDesign"], "Classic", StringComparison.OrdinalIgnoreCase))
                return View(viewModel);

            viewModel.Insights        = await _apiClient.GetDashboardInsightsAsync();
            viewModel.PendingRequests = await _apiClient.GetAppointmentRequestsAsync(null) ?? [];

            return View("Modern", viewModel);
        }

        // The live feed's rows, fetched by the dashboard every few seconds. On 401 the
        // page reloads itself, which refreshes the session the normal way.
        [HttpGet]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Activity()
        {
            var (status, items) = await _apiClient.GetDashboardActivityAsync();
            if (status != System.Net.HttpStatusCode.OK)
                return StatusCode((int)status);

            return PartialView("_ActivityFeed", items);
        }
    }
}
