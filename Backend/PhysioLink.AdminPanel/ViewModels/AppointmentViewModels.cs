using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels.Shared;

namespace PhysioLink.AdminPanel.ViewModels
{
    // The calendar page. Its appointments come separately, a month at a time, from
    // Appointments/Calendar.
    public class AppointmentCalendarViewModel
    {
        // The day the calendar opens on, and "today", as clinic calendar dates.
        public DateTime Date { get; set; }
        public DateTime Today { get; set; }
        // "month", "week" or "list"; null leaves it to the browser's last choice.
        public string? View { get; set; }
        public int OpenHour { get; set; }
        public int CloseHour { get; set; }
        public List<TherapistResponse> Therapists { get; set; } = [];
        public List<PatientResponse> Patients { get; set; } = [];
    }

    // One appointment on the calendar. Times are clinic wall-clock.
    public record CalendarAppointment(
        Guid Id,
        string Date,
        string Time,
        string Patient,
        string? Therapist,
        Guid? TherapistId,
        string Title,
        string Status,
        bool MissingNote);

    public class AppointmentHistoryViewModel
    {
        public List<AppointmentSummaryResponse> Appointments { get; set; } = [];
        public int TotalCount { get; set; }
        public int PageSize { get; set; }
        public string? StatusFilter { get; set; }
        public string? TherapistFilter { get; set; }
        public List<TherapistResponse> Therapists { get; set; } = [];
        public PaginationViewModel Pagination { get; set; } = new();
    }

    public class CreateAppointmentViewModel
    {
        public Guid PatientId { get; set; }
        public string? TherapistName { get; set; }
        public required string Title { get; set; }
        public string? Notes { get; set; }
        public DateTime AppointmentTime { get; set; }
        // The open slot the admin picked in the modal; drives the booking server-side.
        public Guid? SlotId { get; set; }
    }

    public class EditAppointmentViewModel
    {
        public Guid AppointmentId { get; set; }
        // PatientId intentionally omitted - the hidden patient picker submits as ""
        // which fails Guid binding and makes ModelState invalid. The API's update
        // endpoint doesn't need it - the appointment is keyed by AppointmentId.
        // Both arrive null when the modal has locked (disabled) them — a disabled
        // input isn't submitted — and null tells the API to leave them unchanged.
        public string? TherapistName { get; set; }
        public required string Title { get; set; }
        public string? Notes { get; set; }
        public DateTime? AppointmentTime { get; set; }
        public string Status { get; set; } = "Pending";
    }
}
