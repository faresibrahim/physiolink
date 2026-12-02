using PhysioLink.AdminPanel.Services;

namespace PhysioLink.AdminPanel.ViewModels
{
    public class DashboardViewModel
    {
        public int PatientCount { get; set; }
        public int TherapistCount { get; set; }
        public int ActiveAssignment { get; set; }
        public int TodayAppointments { get; set; }
        public List<AppointmentSummaryResponse> UpcomingAppointments { get; set; } = [];
        public List<PatientResponse> RecentPatients { get; set; } = [];

        // Modern dashboard only. Null Insights = the API could not provide them;
        // the page then leaves the charts out.
        public DashboardInsightsResponse? Insights { get; set; }
        public List<AppointmentRequestResponse> PendingRequests { get; set; } = [];
    }
}
