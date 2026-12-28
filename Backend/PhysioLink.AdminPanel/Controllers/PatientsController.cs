using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Localization;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;
using PhysioLink.AdminPanel.ViewModels.Shared;

namespace PhysioLink.AdminPanel.Controllers;

[Authorize]
public class PatientsController : BaseController
{
    private readonly ApiClient _apiClient;

    public PatientsController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    private const int PatientsPageSize = 10;

    // GET /Patients?page=1&searchQuery=&therapistId=
    [HttpGet]
    public async Task<IActionResult> Index(int page = 1, string? searchQuery = null, Guid? therapistId = null)
    {
        var patientsTask   = _apiClient.GetPatientsAsync(page, PatientsPageSize, therapistId, searchQuery);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);

        await Task.WhenAll(patientsTask, therapistsTask);

        var patients   = await patientsTask;
        var therapists = await therapistsTask;

        if (patients == null)
        {
            TempData["ErrorMessage"] = "Failed to load patients. Please try again.";
            return RedirectHome();
        }



        var filters = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(searchQuery))
            filters["searchQuery"] = searchQuery;
        if (therapistId.HasValue)
            filters["therapistId"] = therapistId.Value.ToString();


        var viewModel = new PatientListViewModel
        {
            Patients = patients.Items,
            Therapists = therapists?.Items ?? [],
            TotalCount = patients.TotalCount,
            TotalPages = patients.TotalPages,
            CurrentPage = page,
            PageSize = PatientsPageSize,
            SearchQuery = searchQuery,
            SelectedTherapistId = therapistId,
            Pagination = new PaginationViewModel
            {
                TotalPages = patients.TotalPages,
                CurrentPage = page,
                Filters = filters
            }
        }; 

        return View(viewModel);
    }

    // GET /Patients/Detail/{id}
    [HttpGet]
    public async Task<IActionResult> Detail(Guid id)
    {
        var patientTask     = _apiClient.GetPatientByIdAsync(id);
        var therapistsTask  = _apiClient.GetTherapistsAsync(1, 100);
        var exercisesTask   = _apiClient.GetExercisesAsync();
        var attachmentsTask = _apiClient.GetPatientAttachmentsAsync(id);
        var notesTask       = _apiClient.GetClinicalNotesAsync(id, null, null, 1, ClinicalNotesListViewModel.PageSize);
        var latestSoapTask  = _apiClient.GetLatestSignedClinicalNoteAsync(id, ClinicalNoteTypes.SoapNote);

        // Allow exercises/attachments/notes to fail without taking down the whole page
        List<ExerciseResponse> exercises;
        List<PatientAttachmentResponse> attachments;
        try
        {
            await Task.WhenAll(patientTask, therapistsTask, exercisesTask, attachmentsTask, notesTask, latestSoapTask);
            exercises   = exercisesTask.Result ?? [];
            attachments = attachmentsTask.Result ?? [];
        }
        catch
        {
            // If a side list threw, grab what we can
            exercises   = exercisesTask.IsCompletedSuccessfully ? exercisesTask.Result ?? [] : [];
            attachments = attachmentsTask.IsCompletedSuccessfully ? attachmentsTask.Result ?? [] : [];
        }

        var patient    = patientTask.IsCompletedSuccessfully ? patientTask.Result : null;
        var therapists = therapistsTask.IsCompletedSuccessfully ? therapistsTask.Result : null;

        if (patient == null)
        {
            TempData["ErrorMessage"] = "Patient not found.";
            return RedirectToAction(nameof(Index));
        }

        // A failed notes call shows a retry message in the card instead of "no notes".
        var clinicalNotes = notesTask.IsCompletedSuccessfully
            ? ClinicalNoteController.ToListModel(id, null, 1, notesTask.Result)
            : new ClinicalNotesListViewModel { PatientId = id, LoadFailed = true };
        var latestSoap = latestSoapTask.IsCompletedSuccessfully ? latestSoapTask.Result.Value : null;

        var viewModel = new PatientDetailViewModel
        {
            Patient            = patient,
            Therapists         = therapists?.Items ?? [],
            Exercises          = exercises,
            Attachments        = attachments,
            UpcomingVisits     = UpcomingVisits(patient),
            ClinicalNotes      = clinicalNotes,
            LatestSignedSoap   = latestSoap
        };

        return View(viewModel);
    }

    // GET /Patients/Progress/{id}?week=0 — exercise adherence, opened from Detail.
    // week is the offset from this week (0 = this week, -1 = last week, ...).
    [HttpGet]
    public async Task<IActionResult> Progress(Guid id, int week = 0)
    {
        var patientTask  = _apiClient.GetPatientByIdAsync(id);
        var progressTask = _apiClient.GetPatientProgressAsync(id, Math.Min(week, 0));
        await Task.WhenAll(patientTask, progressTask);

        var patient  = await patientTask;
        var progress = await progressTask;

        if (patient == null)
        {
            TempData["ErrorMessage"] = "Patient not found.";
            return RedirectToAction(nameof(Index));
        }

        if (progress == null)
        {
            TempData["ErrorMessage"] = L["Could not load this patient's progress. Please try again."].Value;
            return RedirectToAction(nameof(Detail), new { id });
        }

        return View(new PatientProgressViewModel { Patient = patient, Progress = progress });
    }

    // POST /Patients/UploadAttachment
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)] // headroom over the 10 MB file cap for multipart overhead
    public async Task<IActionResult> UploadAttachment(Guid patientId, IFormFile? file)
    {
        if (file == null || file.Length == 0)
        {
            TempData["ErrorMessage"] = "Choose a file to upload.";
            return RedirectToAction(nameof(Detail), new { id = patientId });
        }

        var (success, error) = await _apiClient.UploadPatientAttachmentAsync(patientId, file);
        if (success)
            TempData["SuccessMessage"] = L["Uploaded \"{0}\".", file.FileName].Value;
        else
            TempData["ErrorMessage"] = error ?? "Upload failed. Please try again.";

        return RedirectToAction(nameof(Detail), new { id = patientId });
    }

    // GET /Patients/ViewAttachment?patientId=&attachmentId= — opened by clicking the
    // filename. Same bytes as DownloadAttachment, but with an "inline" disposition so
    // a browser-renderable file (PDF, image, text) opens in the tab instead of saving.
    // Anything the browser can't render (e.g. .docx) still falls back to a download.
    [HttpGet]
    public async Task<IActionResult> ViewAttachment(Guid patientId, Guid attachmentId)
    {
        var result = await _apiClient.DownloadPatientAttachmentAsync(patientId, attachmentId);
        if (result == null)
        {
            TempData["ErrorMessage"] = "That attachment could not be found.";
            return RedirectToAction(nameof(Detail), new { id = patientId });
        }

        var (bytes, contentType, fileName) = result.Value;
        // The stored Content-Type came from the uploader's browser at upload time and
        // is never verified against the actual bytes. Serving it inline on our own
        // authenticated origin means a mismatched file could otherwise tempt a legacy
        // browser into MIME-sniffing it into something more dangerous than declared
        // (e.g. text/plain reinterpreted as HTML). nosniff pins the browser to the
        // declared type — belt-and-suspenders alongside the upload-time whitelist.
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition =
            new System.Net.Mime.ContentDisposition { Inline = true, FileName = fileName }.ToString();
        return File(bytes, contentType);
    }

    // GET /Patients/DownloadAttachment?patientId=&attachmentId=
    [HttpGet]
    public async Task<IActionResult> DownloadAttachment(Guid patientId, Guid attachmentId)
    {
        var result = await _apiClient.DownloadPatientAttachmentAsync(patientId, attachmentId);
        if (result == null)
        {
            TempData["ErrorMessage"] = "That attachment could not be found.";
            return RedirectToAction(nameof(Detail), new { id = patientId });
        }

        var (bytes, contentType, fileName) = result.Value;
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, contentType, fileName);
    }

    // POST /Patients/DeleteAttachment
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAttachment(Guid patientId, Guid attachmentId)
    {
        var ok = await _apiClient.DeletePatientAttachmentAsync(patientId, attachmentId);
        TempData[ok ? "SuccessMessage" : "ErrorMessage"] =
            ok ? "Attachment removed." : "Could not remove the attachment.";
        return RedirectToAction(nameof(Detail), new { id = patientId });
    }
    // GET /Patients/Edit/{id}
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var patientTask    = _apiClient.GetPatientByIdAsync(id);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        await Task.WhenAll(patientTask, therapistsTask);

        var patient    = await patientTask;
        var therapists = await therapistsTask;

        if (patient == null)
        {
            TempData["ErrorMessage"] = "Patient not found.";
            return RedirectToAction(nameof(Index));
        }

        var viewModel = new PatientFormViewModel
        {
            PatientId   = patient.PatientId,
            FirstName   = patient.FirstName,
            LastName    = patient.LastName,
            Username    = patient.Username,
            Email       = patient.Email,
            PhoneNumber = patient.PhoneNumber,
            Address     = patient.Address,
            Diagnosis   = patient.Diagnosis,
            DateOfBirth = patient.DateOfBirth,
            Gender      = patient.Gender,
            IsActive    = patient.IsActive,
            TherapistId = patient.TherapistId,
            IsEdit      = true,
            Therapists  = therapists?.Items ?? [],
            UpcomingVisits = UpcomingVisits(patient)
        };

        return View(viewModel);
    }

    // GET /Patients/GetById/{id}
    // Backs the Edit Patient dialog on the Patients list, where each row's
    // full data isn't already on the page (unlike the Detail page, which
    // server-renders its own edit modal directly from the loaded patient).
    [HttpGet]
    public async Task<IActionResult> GetById(Guid id)
    {
        var patient = await _apiClient.GetPatientByIdAsync(id);
        if (patient == null) return Json(new { error = "Not found" });

        return Json(new
        {
            patientId   = patient.PatientId,
            firstName   = patient.FirstName,
            lastName    = patient.LastName,
            username    = patient.Username,
            email       = patient.Email,
            phoneNumber = patient.PhoneNumber,
            address     = patient.Address,
            diagnosis   = patient.Diagnosis,
            dateOfBirth = patient.DateOfBirth,
            gender      = patient.Gender,
            therapistId = patient.TherapistId,
            isActive    = patient.IsActive,
            upcomingVisits = UpcomingVisits(patient)
        });
    }

    // POST /Patients/Edit/{id}
    // Submitted by the Edit Patient dialog (Patient Detail page), so failures
    // redirect back to Detail with a TempData message rather than re-rendering
    // a form view — there's no full Edit page to redisplay with inline errors.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, PatientFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill in all required fields.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        if (!PatientDemographics.IsPlausibleBirthDate(model.DateOfBirth))
        {
            TempData["ErrorMessage"] = PatientDemographics.BirthDateError;
            return RedirectToAction(nameof(Detail), new { id });
        }

        var request = new UpdatePatientRequest
        {
            FirstName   = model.FirstName,
            LastName    = model.LastName,
            Username    = model.Username,
            Email       = model.Email,
            PhoneNumber = model.PhoneNumber,
            Address     = model.Address,
            Diagnosis   = model.Diagnosis,
            DateOfBirth = model.DateOfBirth,
            Gender      = model.Gender,
            IsActive    = model.IsActive,
            TherapistId = model.TherapistId
        };

        var (success, error) = await _apiClient.UpdatePatientAsync(id, request);
        if (!success)
        {
            TempData["ErrorMessage"] = error ?? "Failed to update patient. Please try again.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        TempData["SuccessMessage"] = "Patient updated successfully.";
        return RedirectToAction(nameof(Detail), new { id });
    }

    // POST /Patients/SendExerciseReminder/{id}
    // Notifies the patient's phone, once a day (the API keeps count).
    [Authorize(Roles = PanelUser.Therapist)]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendExerciseReminder(Guid id)
    {
        var (success, error) = await _apiClient.SendExerciseReminderAsync(id);
        if (success)
            TempData["SuccessMessage"] = "Reminder sent to the patient's phone.";
        else
            TempData["ErrorMessage"] = error ?? "The reminder couldn't be sent. Please try again.";

        return RedirectToAction(nameof(Detail), new { id });
    }

    // POST /Patients/SetActive/{id}
    // The Active switch on the patients list and patient page. Inactive pauses the
    // patient: no new bookings and no exercise reminders, while their record,
    // login, history and progress all stay. Reversible, so no password gate.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(Guid id, bool isActive, string? returnUrl)
    {
        if (!await _apiClient.SetPatientActiveAsync(id, isActive))
            TempData["ErrorMessage"] = "Failed to update the patient's status. Please try again.";
        else
            TempData["SuccessMessage"] = isActive
                ? "Patient is active and can be booked again."
                : "Patient is inactive. No new appointments can be booked for them.";

        return Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));
    }

    // POST /Patients/Deactivate/{id}
    // Destructive, so the owner enters the management password to confirm.
    // Failures return to Detail — the patient is still there and the user stays in context.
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
            TempData["ErrorMessage"] = "Incorrect password. The patient was not deactivated.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        // Grab the name first, for the confirmation popup on the list page.
        var patient = await _apiClient.GetPatientByIdAsync(id);

        var success = await _apiClient.DeactivatePatientAsync(id);
        if (!success)
        {
            TempData["ErrorMessage"] = "Failed to deactivate patient. Please try again.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        // Shown as a success popup on the list (not the banner); empty name = unknown.
        TempData["PatientDeactivatedName"] = patient == null ? string.Empty : $"{patient.FirstName} {patient.LastName}";
        return RedirectToAction(nameof(Index));
    }

    // POST /Patients/Create
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(PatientFormViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["ErrorMessage"] = "Please fill in all required fields.";
            return RedirectToAction(nameof(Index));
        }

        if (!PatientDemographics.IsPlausibleBirthDate(model.DateOfBirth))
        {
            TempData["ErrorMessage"] = PatientDemographics.BirthDateError;
            return RedirectToAction(nameof(Index));
        }

        var patient = new CreatePatientRequest
        {
            FirstName   = model.FirstName,
            LastName    = model.LastName,
            PhoneNumber = model.PhoneNumber,
            Address     = model.Address,
            Diagnosis   = model.Diagnosis,
            Username    = model.Username,
            Email       = model.Email,
            TherapistId = model.TherapistId,
            DateOfBirth = model.DateOfBirth,
            Gender      = model.Gender
        };

        var (result, error) = await _apiClient.CreatePatientAsync(patient);
        if (result == null)
        {
            TempData["ErrorMessage"] = error ?? "Failed to create patient. Please try again.";
            return RedirectToAction(nameof(Index));
        }

        TempData["PatientCreatedUsername"] = result.Username;
        TempData["PatientCreatedPassword"] = result.TemporaryPassword ?? string.Empty;
        return RedirectToAction(nameof(Index));
    }

    // The visits that stay booked with the therapist they were made with when the owner
    // gives the patient another one. Shown in the edit dialogs before saving.
    private List<string> UpcomingVisits(PatientDetailResponse patient) =>
    [
        .. patient.Appointments
            .Where(a => a.AppointmentTime > DateTime.UtcNow && a.Status is "Requested" or "Confirmed")
            .OrderBy(a => a.AppointmentTime)
            .Select(a => string.Join(" · ",
                ClinicTime.ToLocal(a.AppointmentTime).ToString(DatePatterns.MonthDayTime),
                a.TherapistName.Trim(),
                L[a.Status == "Requested" ? "Pending" : "Confirmed"].Value))
    ];
}
