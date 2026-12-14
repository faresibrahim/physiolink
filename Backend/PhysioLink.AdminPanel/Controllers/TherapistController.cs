using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;
using PhysioLink.AdminPanel.ViewModels.Shared;

namespace PhysioLink.AdminPanel.Controllers;

// The therapist list is the owner's. A therapist opens only their own schedule.
[Authorize]
public class TherapistsController : BaseController
{
    private readonly ApiClient _apiClient;

    public TherapistsController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    private const int TherapistsPageSize = 10;

    // GET /Therapists?page=1
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1)
    {
        //if there are no therapists, the call will return an empty list, not null
        var therapists = await _apiClient.GetTherapistsAsync(page, TherapistsPageSize);
        if (therapists == null)
        {
            TempData["ErrorMessage"] = "Failed to load therapists. Please try again.";
            return RedirectHome();
        }

        var filters = new Dictionary<string, string>();
        

        var viewModel = new TherapistListViewModel
        {
            Therapists = therapists.Items,
            TotalCount = therapists.TotalCount,
            TotalPages = therapists.TotalPages,
            PageSize = TherapistsPageSize,
            CurrentPage = page,
            Pagination = new PaginationViewModel
            {
                TotalPages = therapists.TotalPages,
                CurrentPage = page,
                Filters = filters,
            }
        };

        return View(viewModel);
    }

    // GET /Therapists/Detail/{id}
    [Authorize(Roles = PanelUser.Owner)]
    public async Task<IActionResult> Detail(Guid id)
    {
        var therapistDetails = await _apiClient.GetTherapistByIdAsync(id);
        if (therapistDetails == null)
        {
            TempData["ErrorMessage"] = "The details for this therapist don't exist";
            return RedirectToAction("Index", "Therapists");
        }
        var patientsTask   = _apiClient.GetPatientsAsync(1, 100, id);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        await Task.WhenAll(patientsTask, therapistsTask);

        var patients   = await patientsTask;
        var therapists = await therapistsTask;

        var viewModel = new TherapistDetailViewModel
        {
            Therapist = therapistDetails,
            AssignedPatients = patients?.Items ?? [],
            Therapists = therapists?.Items ?? []
        };

        return View(viewModel);
    }

    // GET /Therapists/Create
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public IActionResult Create()
    {
        return View(new TherapistFormViewModel { IsEdit = false });
    }

    // POST /Therapists/Create
    // Submitted by the Add Therapist dialog (Therapists list), so failures
    // redirect back to Index with a TempData message rather than re-rendering
    // a form view — the dialog has no full page to redisplay with inline errors.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(TherapistFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill in all required fields.";
            return RedirectToAction(nameof(Index));
        }

        var pin = PinDigits.ToAscii(model.InitialPin);
        if (!PinDigits.IsValid(pin))
        {
            TempData["ErrorMessage"] = "The PIN must be 6 digits.";
            return RedirectToAction(nameof(Index));
        }

        var request = new CreateTherapistRequest
        {
            FirstName   = model.FirstName,
            LastName    = model.LastName,
            Email       = model.Email,
            PhoneNumber = model.PhoneNumber,
            Speciality  = model.Specialty,
            TemporaryPin = pin
        };

        var success = await _apiClient.CreateTherapistAsync(request);
        if (!success)
        {
            TempData["ErrorMessage"] = "Failed to create therapist. Please try again.";
            return RedirectToAction(nameof(Index));
        }

        TempData["SuccessMessage"] = "Therapist created successfully.";
        return RedirectToAction(nameof(Index));
    }

    // GET /Therapists/Edit/{id}
    [Authorize(Roles = PanelUser.Owner)]
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var therapist = await _apiClient.GetTherapistByIdAsync(id);
        if (therapist == null)
        {
            TempData["ErrorMessage"] = "Therapist not found.";
            return RedirectToAction(nameof(Index));
        }

        var viewModel = new TherapistFormViewModel
        {
            TherapistId = therapist.Id,
            FirstName   = therapist.FirstName,
            LastName    = therapist.LastName,
            Email       = therapist.Email,
            PhoneNumber = therapist.PhoneNumber,
            Specialty   = therapist.Specialty,
            IsEdit      = true
        };

        return View(viewModel);
    }

    // POST /Therapists/Edit/{id}
    // Submitted by the Edit Therapist dialog (Therapists list or Therapist detail
    // page; returnTo says which), so failures redirect back there with a TempData
    // message rather than re-rendering a form view — the dialog has no full page
    // to redisplay with inline errors.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, TherapistFormViewModel model, string? returnTo)
    {
        IActionResult Back() => returnTo == nameof(Detail)
            ? RedirectToAction(nameof(Detail), new { id })
            : RedirectToAction(nameof(Index));

        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill in all required fields.";
            return Back();
        }

        // The API's update replaces every field, IsActive included, and the edit
        // dialog doesn't carry it, so read the current value to keep it as is.
        var current = await _apiClient.GetTherapistByIdAsync(id);
        if (current == null)
        {
            TempData["ErrorMessage"] = "Therapist not found.";
            return RedirectToAction(nameof(Index));
        }

        var request = new UpdateTherapistRequest
        {
            FirstName   = model.FirstName,
            LastName    = model.LastName,
            Email       = model.Email,
            PhoneNumber = model.PhoneNumber,
            Speciality  = model.Specialty,
            IsActive    = current.IsActive
        };

        var success = await _apiClient.UpdateTherapistAsync(id, request);
        if (!success)
        {
            TempData["ErrorMessage"] = "Failed to update therapist. Please try again.";
            return Back();
        }

        TempData["SuccessMessage"] = "Therapist updated successfully.";
        return Back();
    }

    // POST /Therapists/SetActive/{id}
    // The Active switch on the therapists list and detail page. Inactive means
    // temporarily unavailable (vacation, leave): the therapist stays in the
    // clinic, but no new appointments can be booked with them until switched back.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(Guid id, bool isActive, string? returnUrl)
    {
        IActionResult Back() => Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));

        var therapist = await _apiClient.GetTherapistByIdAsync(id);
        if (therapist == null)
        {
            TempData["ErrorMessage"] = "Therapist not found.";
            return RedirectToAction(nameof(Index));
        }

        var request = new UpdateTherapistRequest
        {
            FirstName   = therapist.FirstName,
            LastName    = therapist.LastName,
            Email       = therapist.Email,
            PhoneNumber = therapist.PhoneNumber,
            Speciality  = therapist.Specialty,
            IsActive    = isActive
        };

        if (!await _apiClient.UpdateTherapistAsync(id, request))
        {
            TempData["ErrorMessage"] = "Failed to update the therapist's status. Please try again.";
            return Back();
        }

        TempData["SuccessMessage"] = isActive
            ? "Therapist is active and can be booked again."
            : "Therapist is inactive. No new appointments can be booked with them.";
        return Back();
    }

    // POST /Therapists/Deactivate/{id}
    // Destructive, so the owner enters the management password to confirm
    // (same gate as deactivating a patient). Failures return to Detail — the
    // therapist is still there and the user stays in context.
    [Authorize(Roles = PanelUser.Owner)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Deactivate(Guid id, string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            TempData["ErrorMessage"] = "Enter the management password to confirm.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        if (!await _apiClient.VerifyPasswordAsync(password))
        {
            TempData["ErrorMessage"] = "Incorrect password. The therapist was not deactivated.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        var result = await _apiClient.DeactivateTherapistAsync(id);
        if (!result.Success)
        {
            TempData["ErrorMessage"] = result.Patients > 0
                ? L["Patients still assigned to this therapist: {0}. Move them to another therapist, then deactivate.", result.Patients].Value
                : "Failed to deactivate therapist. Please try again.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        TempData["SuccessMessage"] = "Therapist deactivated successfully.";
        // They know the clinic's shared password: the list asks whether to change it.
        TempData["ClinicPasswordPrompt"] = true;
        return RedirectToAction(nameof(Index));
    }

    // GET /Therapists/Schedule/{id}?weekStart=  — a therapist's own one needs no id.
    [HttpGet]
    public async Task<IActionResult> Schedule(Guid? id, DateTime? weekStart)
    {
        if ((User.TherapistId() ?? id) is not { } therapistId)
            return RedirectToAction(nameof(Index));

        var therapist = await _apiClient.GetTherapistByIdAsync(therapistId);
        if (therapist == null)
        {
            TempData["ErrorMessage"] = "Therapist not found.";
            return RedirectHome();
        }

        var start = (weekStart ?? StartOfWeek(ClinicTime.Today)).Date;
        var grid = await _apiClient.GetTherapistScheduleAsync(therapistId, start);
        if (grid == null)
        {
            TempData["ErrorMessage"] = "Failed to load the schedule. Please try again.";
            return User.IsOwner() ? RedirectToAction(nameof(Detail), new { id = therapistId }) : RedirectHome();
        }

        var viewModel = new TherapistScheduleViewModel
        {
            TherapistId = therapistId,
            TherapistName = therapist.FirstName + " " + therapist.LastName,
            WeekStart = grid.WeekStart,
            OpenHour = grid.OpenHour,
            CloseHour = grid.CloseHour,
            Cells = grid.Cells
        };

        return View(viewModel);
    }

    // POST /Therapists/AddSlot — toggle a cell on
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSlot(Guid therapistId, DateTime scheduledAt, DateTime weekStart)
    {
        var success = await _apiClient.CreateSlotAsync(therapistId, scheduledAt);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Slot opened."
            : "Failed to open the slot. Please try again.";

        return RedirectToAction(nameof(Schedule), new { id = therapistId, weekStart = weekStart.ToString("yyyy-MM-dd") });
    }

    // POST /Therapists/RemoveSlot — toggle a cell off (refused server-side if live)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSlot(Guid therapistId, DateTime scheduledAt, DateTime weekStart)
    {
        var success = await _apiClient.DeleteSlotAsync(therapistId, scheduledAt);
        TempData[success ? "SuccessMessage" : "ErrorMessage"] = success
            ? "Slot removed."
            : "Could not remove the slot — it may have a live request or booking. Cancel that first.";

        return RedirectToAction(nameof(Schedule), new { id = therapistId, weekStart = weekStart.ToString("yyyy-MM-dd") });
    }

    private static DateTime StartOfWeek(DateTime date)
    {
        var diff = (7 + (date.DayOfWeek - DayOfWeek.Monday)) % 7;
        return date.AddDays(-diff);
    }
}