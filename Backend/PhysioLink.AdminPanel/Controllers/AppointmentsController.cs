using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Localization;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;
using PhysioLink.AdminPanel.ViewModels.Shared;

namespace PhysioLink.AdminPanel.Controllers;

[Authorize]
public class AppointmentsController : BaseController
{
    private readonly ApiClient _apiClient;

    public AppointmentsController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    private const int CalendarPageSize = 500;
    // A month on the calendar is at most six whole weeks.
    private const int CalendarMaxDays = 42;
    private const int HistoryPageSize = 20;

    private static readonly string[] CalendarViews = ["month", "week", "list"];

    // GET /Appointments?view=week&date=2026-12-23
    [HttpGet]
    public async Task<IActionResult> Index(string? view = null, DateTime? date = null)
    {
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        var patientsTask = _apiClient.GetPatientsAsync(1, 200, null);
        var clinicTask = _apiClient.GetClinicSettingsAsync();

        await Task.WhenAll(therapistsTask, patientsTask, clinicTask);

        var therapists = await therapistsTask;
        var patients = await patientsTask;
        var clinic = await clinicTask ?? new ClinicSettingsResponse();

        return View(new AppointmentCalendarViewModel
        {
            Date = date?.Date ?? ClinicTime.Today,
            Today = ClinicTime.Today,
            View = CalendarViews.Contains(view) ? view : null,
            OpenHour = clinic.OpenHour,
            CloseHour = clinic.CloseHour,
            Therapists = therapists?.Items ?? [],
            Patients = patients?.Items ?? [],
        });
    }

    // GET /Appointments/Calendar?from=2026-11-30&to=2027-01-04 (to is exclusive): the
    // calendar's appointments, as JSON. Only what it draws; the dialog loads the rest.
    [HttpGet]
    public async Task<IActionResult> Calendar(DateTime from, DateTime to)
    {
        from = from.Date;
        to = to.Date;
        if (to <= from || (to - from).TotalDays > CalendarMaxDays) return BadRequest();

        var appointments = new List<AppointmentSummaryResponse>();
        for (var page = 1; ; page++)
        {
            var result = await _apiClient.GetAppointmentsAsync(
                page, CalendarPageSize, from: ClinicTime.ToUtc(from), to: ClinicTime.ToUtc(to));
            // A calendar with a page missing would look complete, so show none of it.
            if (result == null) return StatusCode(StatusCodes.Status502BadGateway);

            appointments.AddRange(result.Items);
            if (page >= result.TotalPages) break;
        }

        return Json(appointments.Select(a =>
        {
            var local = ClinicTime.ToLocal(a.AppointmentTime);
            return new CalendarAppointment(
                a.AppointmentId,
                local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                local.ToString("HH:mm", CultureInfo.InvariantCulture),
                a.PatientName,
                a.TherapistName,
                a.TherapistId,
                a.Title,
                a.Status,
                AppointmentNoteRules.IsMissing(a));
        }));
    }

    // Back to the calendar as it was when the form was sent.
    private RedirectToActionResult RedirectToCalendar(string? view, DateTime? date) =>
        RedirectToAction(nameof(Index), new
        {
            view,
            date = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        });

    // What failed, then the API's reason when it gave one (a time that was just taken, an
    // inactive patient), both in the page's language.
    private string WithReason(string failed, string? reason) =>
        reason == null ? L[failed].Value : $"{L[failed].Value} {L[reason].Value}";

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateAppointmentViewModel model, string? view, DateTime? date)
    {
        if (!ModelState.IsValid)
        {
                TempData["ErrorMessage"] = "Please fill in all required fields.";
                return RedirectToCalendar(view, date);
        }

        var appointment = new CreateAppointmentRequest
        {
            PatientId = model.PatientId,
            TherapistName = model.TherapistName,
            Title = model.Title,
            Notes = model.Notes,
            // The modal's datetime-local field is clinic time.
            AppointmentTime = ClinicTime.ToUtc(model.AppointmentTime),
            SlotId = model.SlotId,
        };

        var (ok, error) = await _apiClient.CreateAppointmentAsync(appointment);

        if (!ok)
        {
            TempData["ErrorMessage"] = WithReason("Failed to create a new appointment.", error);
            return RedirectToCalendar(view, date);
        }

        TempData["SuccessMessage"] = "Appointment is created successfully.";
        // Open the calendar on the new booking.
        return RedirectToCalendar(view, model.AppointmentTime);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(EditAppointmentViewModel model, string? view, DateTime? date)
    {
        if (!ModelState.IsValid) 
        {
            TempData["ErrorMessage"] = "Please fill in all required fields.";
            return RedirectToCalendar(view, date);
        }

        var appointment = new UpdateAppointmentRequest
        {
            TherapistName = model.TherapistName,
            Title = model.Title,
            Notes = model.Notes,
            // The modal's datetime-local field is clinic time.
            AppointmentTime = model.AppointmentTime is DateTime local ? ClinicTime.ToUtc(local) : null,
            Status = model.Status,
        };

        var (ok, error) = await _apiClient.UpdateAppointmentAsync(model.AppointmentId, appointment);
        if (!ok)
        {
            TempData["ErrorMessage"] = WithReason("Failed to update the appointment.", error);
            return RedirectToCalendar(view, date);
        }

        TempData["SuccessMessage"] = "Appointment is updated successfully.";
        return RedirectToCalendar(view, date);
    }

    [HttpGet]
    public async Task<IActionResult> GetById(Guid id)
    {
        var appointment = await _apiClient.GetAppointmentByIdAsync(id);
        if (appointment == null) return Json(new { error = "Not found" });

        // The dialog's clinical-note bar; same rules as the tables' Note column.
        var note = new
        {
            takesNote = AppointmentNoteRules.TakesNote(appointment),
            url = appointment.ClinicalNoteId is { } noteId
                ? Url.Action(AppointmentNoteRules.IsDraft(appointment) ? "Edit" : "Details", "ClinicalNote", new { id = noteId })
                : null,
            isDraft = AppointmentNoteRules.IsDraft(appointment),
            canWrite = User.CanWriteNotes() && AppointmentNoteRules.CanWrite(appointment),
            tooEarly = AppointmentNoteRules.IsTooEarly(appointment),
            missing = AppointmentNoteRules.IsMissing(appointment),
            visitDate = AppointmentNoteRules.VisitDate(appointment)
        };

        // The edit modal's datetime-local field shows and submits clinic time.
        appointment.AppointmentTime = ClinicTime.ToLocal(appointment.AppointmentTime);
        return Json(new { appointment, note });
    }

    // GET /Appointments/TherapistSlots?therapistId=  — JSON for the modal's slot
    // picker. Returns the therapist's open slots with clinic-local values and labels.
    [HttpGet]
    public async Task<IActionResult> TherapistSlots(Guid therapistId)
    {
        if (therapistId == Guid.Empty) return Json(Array.Empty<object>());

        var slots = await _apiClient.GetTherapistAvailableSlotsAsync(therapistId);
        if (slots == null) return Json(Array.Empty<object>());

        var options = slots.Select(s => new
        {
            slotId    = s.SlotId,
            // Clinic wall clock for the datetime field (the modal works in clinic time;
            // the server books against slotId and ignores this value).
            local     = ClinicTime.ToLocal(s.ScheduledAt).ToString("yyyy-MM-ddTHH:mm"),
            // Clinic-local calendar day (buckets the slot onto the calendar) and labels.
            date      = ClinicTime.ToLocal(s.ScheduledAt).ToString("yyyy-MM-dd"),
            dayLabel  = ClinicTime.ToLocal(s.ScheduledAt).ToString(DatePatterns.WeekdayMonthDay),
            timeLabel = ClinicTime.ToLocal(s.ScheduledAt).ToString("HH:mm"),
        });

        return Json(options);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelAppointment(Guid id)
    {
        var request = await _apiClient.CancelAppointmentAsync(id);

        if(!request)
        {
            TempData["ErrorMessage"] = "Failed to cancel this appointment.";
            return RedirectToAction("Index", "Appointments");
        }

        TempData["SuccessMessage"] = "Appointment cancelled successfully.";
        return RedirectToAction("Index", "Appointments");
    }

    // GET /Appointments/History?page=1&status=&therapistFilter=
    // The archive of finished appointments (completed, cancelled, rejected, expired),
    // i.e. everything whose due date has passed and left the board.
    [HttpGet]
    public async Task<IActionResult> History(int page = 1, string? status = null, string? therapistFilter = null)
    {
        var historyTask    = _apiClient.GetAppointmentHistoryAsync(page, HistoryPageSize, status: status, therapistName: therapistFilter);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        await Task.WhenAll(historyTask, therapistsTask);

        var history    = await historyTask;
        var therapists = await therapistsTask;

        if (history == null)
        {
            TempData["ErrorMessage"] = "Failed to load appointment history. Please try again.";
            return RedirectToAction("Index", "Appointments");
        }

        var filters = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(status))          filters["status"]          = status;
        if (!string.IsNullOrWhiteSpace(therapistFilter)) filters["therapistFilter"] = therapistFilter;

        var viewModel = new AppointmentHistoryViewModel
        {
            Appointments    = history.Items,
            TotalCount      = history.TotalCount,
            PageSize        = HistoryPageSize,
            StatusFilter    = status,
            TherapistFilter = therapistFilter,
            Therapists      = therapists?.Items ?? [],
            Pagination = new PaginationViewModel
            {
                ActionName  = "History",
                TotalPages  = history.TotalPages,
                CurrentPage = page,
                Filters     = filters,
            },
        };

        return View(viewModel);
    }

    // GET /Appointments/Requests?therapistFilter=
    [HttpGet]
    public async Task<IActionResult> Requests(Guid? therapistFilter = null)
    {
        var requestsTask = _apiClient.GetAppointmentRequestsAsync(therapistFilter);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        await Task.WhenAll(requestsTask, therapistsTask);

        var requests = await requestsTask;
        var therapists = await therapistsTask;

        if (requests == null)
        {
            TempData["ErrorMessage"] = "Failed to load the requests queue. Please try again.";
            return RedirectHome();
        }

        var viewModel = new AppointmentRequestListViewModel
        {
            Requests = requests,
            Therapists = therapists?.Items ?? [],
            TherapistFilter = therapistFilter
        };

        return View(viewModel);
    }

    // POST /Appointments/AcceptRequest
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AcceptRequest(Guid id, Guid? therapistFilter)
    {
        var success = await _apiClient.AcceptAppointmentRequestAsync(id);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Request accepted — the slot is now booked."
            : "Could not accept this request. It may have expired or already been decided.";

        return RedirectToAction(nameof(Requests), new { therapistFilter });
    }

    // POST /Appointments/RejectRequest
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectRequest(Guid id, Guid? therapistFilter)
    {
        var success = await _apiClient.RejectAppointmentRequestAsync(id);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Request rejected — the slot is free again."
            : "Could not reject this request. It may have expired or already been decided.";

        return RedirectToAction(nameof(Requests), new { therapistFilter });
    }

    // POST /Appointments/Confirm — confirm a pending request from the calendar.
    // Mirrors AcceptRequest but returns to the calendar the action came from.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Confirm(Guid id, string? view, DateTime? date)
    {
        var success = await _apiClient.AcceptAppointmentRequestAsync(id);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Appointment confirmed."
            : "Could not confirm this appointment. It may have expired or already been decided.";

        return RedirectToCalendar(view, date);
    }

    // POST /Appointments/Reject — reject a pending request from the calendar.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(Guid id, string? view, DateTime? date)
    {
        var success = await _apiClient.RejectAppointmentRequestAsync(id);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Request rejected — the slot is free again."
            : "Could not reject this appointment. It may have expired or already been decided.";

        return RedirectToCalendar(view, date);
    }

    // POST /Appointments/CancelConfirmed — clinic cancels a confirmed booking (D8)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelConfirmed(Guid id, string? view, DateTime? date)
    {
        var success = await _apiClient.CancelConfirmedAppointmentAsync(id);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Appointment cancelled — the slot is free again."
            : "Could not cancel this appointment. It may not be confirmed.";

        return RedirectToCalendar(view, date);
    }
}
