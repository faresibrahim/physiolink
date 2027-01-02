using PhysioLink.AdminPanel.Helpers;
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

        // Slots are hourly, so a session counts as running for an hour.
        public static readonly TimeSpan SessionLength = TimeSpan.FromHours(1);

        // Modern dashboard only: every confirmed appointment of one clinic day, in order.
        public List<AppointmentSummaryResponse> Schedule { get; set; } = [];

        // The day to show out of the confirmed appointments from today on: today until its
        // last session is over, then the next booked day.
        public static List<AppointmentSummaryResponse> ScheduleOf(
            IReadOnlyCollection<AppointmentSummaryResponse> fromToday, DateTime utcNow)
        {
            var shown = fromToday.OrderBy(a => a.AppointmentTime)
                            .FirstOrDefault(a => a.AppointmentTime + SessionLength > utcNow)
                        ?? fromToday.MaxBy(a => a.AppointmentTime);
            if (shown == null) return [];

            var day = ClinicTime.ToLocal(shown.AppointmentTime).Date;
            return fromToday.Where(a => ClinicTime.ToLocal(a.AppointmentTime).Date == day)
                .OrderBy(a => a.AppointmentTime).ThenBy(a => a.TherapistName)
                .ToList();
        }

        // Modern dashboard only. Null Insights = the API could not provide them;
        // the page then leaves the charts out.
        public DashboardInsightsResponse? Insights { get; set; }
        public List<AppointmentRequestResponse> PendingRequests { get; set; } = [];
    }
}
