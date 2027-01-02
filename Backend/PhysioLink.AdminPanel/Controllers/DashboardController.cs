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
        private readonly PendingRequests _requests;
        private readonly IConfiguration _configuration;
        public DashboardController(ApiClient apiClient, PendingRequests requests, IConfiguration configuration)
        {
            _apiClient = apiClient;
            _requests = requests;
            _configuration = configuration;
        }

        
        public async Task<IActionResult> Index()
        {
            ViewData["Title"] = "Dashboard";
            var viewModel = new DashboardViewModel();

            // DashboardDesign=Classic (appsettings or environment variable) brings back
            // the previous dashboard, Index.cshtml, without a code change.
            var classic = string.Equals(_configuration["DashboardDesign"], "Classic", StringComparison.OrdinalIgnoreCase);

            // Asked for together, so the page waits for the slowest answer and not for their sum.
            var dashboardTask    = _apiClient.GetDashboardStatsAsync();
            var appointmentsTask = classic
                ? _apiClient.GetUpcomingAppointmentsAsync(5)
                : _apiClient.GetConfirmedAppointmentsFromTodayAsync();
            var patientsTask     = _apiClient.GetRecentPatientsAsync(5);
            var insightsTask     = classic ? null : _apiClient.GetDashboardInsightsAsync();
            var requestsTask     = classic ? null : _requests.GetAsync();
            await Task.WhenAll(new Task?[] { dashboardTask, appointmentsTask, patientsTask, insightsTask, requestsTask }.OfType<Task>());

            var dashboard      = await dashboardTask;
            var appointments   = await appointmentsTask;
            var recentPatients = await patientsTask;

            if (dashboard != null)
            {
                viewModel.TherapistCount       = dashboard.TherapistCount;
                viewModel.PatientCount         = dashboard.PatientCount;
                viewModel.TodayAppointments = dashboard.AppointmentsToday;
                viewModel.ActiveAssignment     = dashboard.ActiveAssignmentCount;
            }

            viewModel.UpcomingAppointments = appointments?.Items ?? [];
            viewModel.RecentPatients       = recentPatients?.Items ?? [];

            if (insightsTask == null || requestsTask == null)
                return View(viewModel);

            var now = DateTime.UtcNow;
            viewModel.Schedule             = DashboardViewModel.ScheduleOf(viewModel.UpcomingAppointments, now);
            viewModel.UpcomingAppointments = viewModel.UpcomingAppointments.Where(a => a.AppointmentTime >= now).ToList();

            viewModel.Insights        = await insightsTask;
            viewModel.PendingRequests = await requestsTask ?? [];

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
