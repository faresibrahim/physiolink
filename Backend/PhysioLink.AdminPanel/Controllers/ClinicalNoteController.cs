using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Helpers;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers;

// Clinical notes in the admin panel: the list on the patient page and creating a
// note. Note content is clinical data: never log it or put it in TempData.
[Authorize]
public class ClinicalNoteController : BaseController
{
    // Note content is capped at 256 KB by the API; leave room for the rest.
    private const long MaxEditorRequestBytes = 512 * 1024;

    // Same limit as the API's addendum validator.
    private const int MaxAddendumLength = 4000;
    private const int MaxFeedbackLength = 2000;

    private readonly ApiClient _apiClient;

    public ClinicalNoteController(ApiClient apiClient)
    {
        _apiClient = apiClient;
    }

    // GET /ClinicalNote/List?patientId=&noteType=&page= — the card's list, re-rendered
    // when the type filter or page changes.
    [HttpGet]
    public async Task<IActionResult> List(Guid patientId, string? noteType = null, int page = 1)
    {
        var model = await LoadListAsync(_apiClient, patientId, noteType, page);
        return PartialView("_ClinicalNotesList", model);
    }

    // Shared with PatientsController.Detail so the first render and the refreshes match.
    internal static async Task<ClinicalNotesListViewModel> LoadListAsync(
        ApiClient apiClient, Guid patientId, string? noteType, int page)
    {
        noteType = ClinicalNoteTypes.IsKnown(noteType) ? noteType : null;
        page = Math.Max(1, page);

        var result = await apiClient.GetClinicalNotesAsync(patientId, noteType, null, page, ClinicalNotesListViewModel.PageSize);
        return ToListModel(patientId, noteType, page, result);
    }

    internal static ClinicalNotesListViewModel ToListModel(
        Guid patientId, string? noteType, int page, ClinicalNoteApiResult<PagedResult<ClinicalNoteSummaryResponse>> result)
    {
        var model = new ClinicalNotesListViewModel { PatientId = patientId, NoteType = noteType, Page = page };
        if (!result.Succeeded || result.Value == null)
        {
            model.LoadFailed = true;
            return model;
        }

        model.Notes = result.Value.Items;
        model.TotalCount = result.Value.TotalCount;
        model.TotalPages = result.Value.TotalPages;
        return model;
    }

    // POST /ClinicalNote/Create — JSON from the create dialog. Answers with
    // { redirectUrl } on success, or { message, errors } / { message, noteUrl }.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([FromBody] CreateClinicalNoteForm form)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (!ClinicalNoteTypes.IsKnown(form.NoteType))
            errors["noteType"] = [L["Choose a note type."].Value];
        if (form.TherapistId is not { } therapistId || therapistId == Guid.Empty)
            errors["therapistId"] = [L["Choose a therapist."].Value];
        if (!DateOnly.TryParseExact(form.VisitDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var visitDate))
            errors["visitDate"] = [L["Visit date is required."].Value];
        if (errors.Count > 0)
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });

        var result = await _apiClient.CreateClinicalNoteAsync(form.PatientId, new CreateClinicalNoteRequest
        {
            NoteType = form.NoteType!,
            TherapistId = form.TherapistId!.Value,
            VisitDate = visitDate,
            AppointmentId = form.AppointmentId,
            CopyFromNoteId = form.CopyFromNoteId
        });

        if (result.Succeeded && result.Value != null)
            return Json(new { redirectUrl = Url.Action(nameof(Edit), new { id = result.Value.ClinicalNoteId }) });

        return ApiError(result);
    }

    // GET /ClinicalNote/NewNoteDefaults?patientId= — what the create dialog needs when
    // it opens from an appointment: the type to start with (an assessment until the
    // patient has a signed one, then SOAP notes) and the newest signed SOAP note to
    // offer as "Start from previous note".
    [HttpGet]
    public async Task<IActionResult> NewNoteDefaults(Guid patientId)
    {
        var assessmentTask = _apiClient.GetLatestSignedClinicalNoteAsync(patientId, ClinicalNoteTypes.InitialAssessment);
        var soapTask = _apiClient.GetLatestSignedClinicalNoteAsync(patientId, ClinicalNoteTypes.SoapNote);
        var patientTask = _apiClient.GetPatientByIdAsync(patientId);
        var therapistsTask = _apiClient.GetTherapistsAsync(1, 100);
        await Task.WhenAll(assessmentTask, soapTask, patientTask, therapistsTask);

        var assessment = await assessmentTask;
        var soap = await soapTask;
        if (!assessment.Succeeded) return ApiError(assessment);
        if (!soap.Succeeded) return ApiError(soap);

        // The note is written by the patient's assigned therapist (null: none yet).
        var patient = await patientTask;
        var therapists = await therapistsTask;
        if (patient == null || therapists == null)
            return StatusCode(StatusCodes.Status502BadGateway, new { message = L["Something went wrong. Please try again."].Value });
        var assigned = therapists.Items.FirstOrDefault(t => t.Id == patient.TherapistId);

        return Json(new
        {
            noteType = assessment.Value == null ? ClinicalNoteTypes.InitialAssessment : ClinicalNoteTypes.SoapNote,
            latestSoap = soap.Value is { } latest
                ? new
                {
                    id = latest.ClinicalNoteId,
                    visitDate = latest.VisitDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    therapistName = latest.TherapistName
                }
                : null,
            assignedTherapist = assigned == null
                ? null
                : new
                {
                    id = assigned.Id,
                    name = $"{assigned.FirstName.Trim()} {assigned.LastName.Trim()}".Trim(),
                    isActive = assigned.IsActive
                }
        });
    }

    // GET /ClinicalNote/Edit/{id} — the draft editor. Signed notes go to Details.
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var noteResult = await _apiClient.GetClinicalNoteAsync(id);
        if (noteResult.Value is not { } note)
            return NoteMissing(noteResult);
        if (note.IsSigned)
            return RedirectToAction(nameof(Details), new { id });

        // Everything else the page needs, in parallel: the note's own template
        // version, the patient (name + assigned exercises), therapists, and the
        // patient's latest signed note for the side panel.
        var templateTask   = _apiClient.GetClinicalNoteTemplateAsync(note.TemplateKey, note.TemplateVersion);
        var patientTask    = _apiClient.GetPatientByIdAsync(note.PatientId);
        var latestTask     = _apiClient.GetLatestSignedClinicalNoteAsync(note.PatientId, null);
        await Task.WhenAll(templateTask, patientTask, latestTask);

        var template = (await templateTask).Value;
        var patient  = await patientTask;
        if (template == null || patient == null)
        {
            TempData["ErrorMessage"] = "Could not load the note. Please try again.";
            return RedirectToAction("Detail", "Patients", new { id = note.PatientId });
        }

        var model = new ClinicalNoteEditorViewModel
        {
            Note        = note,
            Template    = template,
            PatientId   = note.PatientId,
            PatientName = $"{patient.FirstName} {patient.LastName}".Trim(),
            Exercises   = patient.Exercises.Where(e => e.Status == "Active").ToList()
        };

        // The last signed note, shown read-only with its own template version.
        if ((await latestTask).Value is { } latest)
        {
            var lastNote = (await _apiClient.GetClinicalNoteAsync(latest.ClinicalNoteId)).Value;
            if (lastNote != null)
            {
                model.LastSigned = lastNote;
                model.LastSignedTemplate = lastNote.TemplateKey == template.Key && lastNote.TemplateVersion == template.Version
                    ? template
                    : (await _apiClient.GetClinicalNoteTemplateAsync(lastNote.TemplateKey, lastNote.TemplateVersion)).Value;
            }
        }

        return View(model);
    }

    // GET /ClinicalNote/Details/{id} — a signed note, read-only, with its addenda.
    // Drafts go to the editor: a signed note has no way back into it.
    [HttpGet]
    public async Task<IActionResult> Details(Guid id)
    {
        var noteResult = await _apiClient.GetClinicalNoteAsync(id);
        if (noteResult.Value is not { } note)
            return NoteMissing(noteResult);
        if (!note.IsSigned)
            return RedirectToAction(nameof(Edit), new { id });

        var templateTask   = _apiClient.GetClinicalNoteTemplateAsync(note.TemplateKey, note.TemplateVersion);
        var patientTask    = _apiClient.GetPatientByIdAsync(note.PatientId);
        await Task.WhenAll(templateTask, patientTask);

        var template = (await templateTask).Value;
        if (template == null)
        {
            TempData["ErrorMessage"] = "Could not load the note. Please try again.";
            return RedirectToAction("Detail", "Patients", new { id = note.PatientId });
        }

        var patient = await patientTask;
        return View(new ClinicalNoteDetailsViewModel
        {
            Note        = note,
            Template    = template,
            PatientId   = note.PatientId,
            PatientName = patient == null ? string.Empty : $"{patient.FirstName} {patient.LastName}".Trim()
        });
    }

    // GET /ClinicalNote/Print/{id} — the note as a printable report (own layout, no
    // navigation). Drafts print too, under a DRAFT watermark.
    [HttpGet]
    public async Task<IActionResult> Print(Guid id)
    {
        var noteResult = await _apiClient.GetClinicalNoteAsync(id);
        if (noteResult.Value is not { } note)
            return NoteMissing(noteResult);

        var templateTask   = _apiClient.GetClinicalNoteTemplateAsync(note.TemplateKey, note.TemplateVersion);
        var patientTask    = _apiClient.GetPatientByIdAsync(note.PatientId);
        var letterheadTask = _apiClient.GetClinicLetterheadAsync();
        await Task.WhenAll(templateTask, patientTask, letterheadTask);

        var template = (await templateTask).Value;
        if (template == null)
        {
            TempData["ErrorMessage"] = "Could not load the note. Please try again.";
            return RedirectToAction("Detail", "Patients", new { id = note.PatientId });
        }

        var patient = await patientTask;
        var letterhead = (await letterheadTask).Value;

        // The logo is only fetched when the clinic has one; a failed fetch prints
        // the letterhead without it.
        string? logoDataUri = null;
        if (letterhead?.HasLogo == true && await _apiClient.GetClinicLogoAsync() is { } logo)
            logoDataUri = $"data:{logo.ContentType};base64,{Convert.ToBase64String(logo.Bytes)}";

        return View(new ClinicalNotePrintViewModel
        {
            Note          = note,
            Template      = template,
            PatientId     = note.PatientId,
            PatientName   = patient == null ? string.Empty : $"{patient.FirstName} {patient.LastName}".Trim(),
            PatientPhone  = patient?.PhoneNumber ?? string.Empty,
            // The letterhead call failing shouldn't stop a print: fall back to the
            // clinic name from the login.
            ClinicName    = letterhead?.Name ?? User.FindFirst("ClinicName")?.Value ?? string.Empty,
            ClinicAddress = letterhead?.Address ?? string.Empty,
            ClinicPhone   = letterhead?.PhoneNumber ?? string.Empty,
            ClinicEmail   = letterhead?.Email ?? string.Empty,
            ClinicLogoDataUri = logoDataUri
        });
    }

    // POST /ClinicalNote/AddAddendum/{id} — appends a correction to a signed note.
    // Answers { redirectUrl } or { message, code, errors }.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddAddendum(Guid id, [FromBody] AddClinicalNoteAddendumForm form)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (form.TherapistId is not { } therapistId || therapistId == Guid.Empty)
            errors["therapistId"] = [L["Choose a therapist."].Value];
        if (string.IsNullOrWhiteSpace(form.Text))
            errors["text"] = [L["Addendum text is required."].Value];
        else if (form.Text.Trim().Length > MaxAddendumLength)
            errors["text"] = [L["Must be at most {0} characters.", MaxAddendumLength].Value];
        if (errors.Count > 0)
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });

        var result = await _apiClient.AddClinicalNoteAddendumAsync(id, new AddClinicalNoteAddendumRequest
        {
            TherapistId = form.TherapistId!.Value,
            Text = form.Text!.Trim()
        });
        if (result.Succeeded)
        {
            TempData["SuccessMessage"] = "Addendum added.";
            return Json(new { redirectUrl = Url.Action(nameof(Details), "ClinicalNote", new { id }, null, null, "addenda") });
        }

        return ApiError(result);
    }

    // POST /ClinicalNote/Feedback — "Suggest a change to this form" from the editor.
    // Answers { message } (the thank-you) or { message, errors }.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Feedback([FromBody] TemplateFeedbackForm form)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var message = form.Message?.Trim() ?? string.Empty;
        if (message.Length == 0)
            errors["message"] = [L["Write your suggestion."].Value];
        else if (message.Length > MaxFeedbackLength)
            errors["message"] = [L["Must be at most {0} characters.", MaxFeedbackLength].Value];
        if (string.IsNullOrWhiteSpace(form.TemplateKey) || form.TemplateVersion is not > 0)
            return BadRequest(new { message = L["Something went wrong. Please try again."].Value });
        if (errors.Count > 0)
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });

        var result = await _apiClient.SubmitTemplateFeedbackAsync(new TemplateFeedbackRequest
        {
            TemplateKey = form.TemplateKey,
            TemplateVersion = form.TemplateVersion.Value,
            SectionKey = string.IsNullOrWhiteSpace(form.SectionKey) ? null : form.SectionKey,
            Message = message
        });
        if (result.Succeeded)
            return Json(new { message = L["Thanks! Your suggestion was sent."].Value });

        return ApiError(result);
    }

    // POST /ClinicalNote/Save/{id} — autosave / "Save draft" from the editor (JSON).
    // Answers { version, savedAt } or { message, code, errors }.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxEditorRequestBytes)]
    public async Task<IActionResult> Save(Guid id, [FromBody] SaveClinicalNoteForm form)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (form.TherapistId is not { } therapistId || therapistId == Guid.Empty)
            errors["therapistId"] = [L["Choose a therapist."].Value];
        if (!DateOnly.TryParseExact(form.VisitDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var visitDate))
            errors["visitDate"] = [L["Visit date is required."].Value];
        if (form.Version is null)
            errors["version"] = [L["Reload the page and try again."].Value];
        if (errors.Count > 0)
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });

        var result = await _apiClient.SaveClinicalNoteDraftAsync(id, new SaveClinicalNoteDraftRequest
        {
            TherapistId = form.TherapistId!.Value,
            VisitDate = visitDate,
            Content = form.Content,
            Version = form.Version!.Value
        });

        if (result.Succeeded && result.Value != null)
        {
            var savedAt = ClinicTime.ToLocal(DateTime.SpecifyKind(result.Value.UpdatedAt, DateTimeKind.Utc));
            return Json(new
            {
                version = result.Value.Version,
                savedAt = savedAt.ToString("HH:mm", CultureInfo.InvariantCulture)
            });
        }

        return ApiError(result);
    }

    // POST /ClinicalNote/Sign/{id} — locks the note. Answers { redirectUrl } or
    // { message, code, errors } (400 lists the fields still missing).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Sign(Guid id, [FromBody] SignClinicalNoteForm form)
    {
        if (form.TherapistId is not { } therapistId || therapistId == Guid.Empty || form.Version is not { } version)
        {
            return BadRequest(new
            {
                message = L["Check the highlighted fields."].Value,
                errors = new Dictionary<string, string[]> { ["therapistId"] = [L["Choose the therapist who signs the note."].Value] }
            });
        }

        var result = await _apiClient.SignClinicalNoteAsync(id, new SignClinicalNoteRequest { TherapistId = therapistId, Version = version });
        if (result.Succeeded)
        {
            TempData["SuccessMessage"] = "Note signed.";
            return Json(new { redirectUrl = Url.Action(nameof(Details), new { id }) });
        }

        return ApiError(result);
    }

    // POST /ClinicalNote/Delete/{id} — deletes a draft, as long as it hasn't changed
    // since the editor's last save (409 otherwise). Answers { redirectUrl }.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, Guid patientId, [FromBody] DeleteClinicalNoteForm form)
    {
        if (form.Version is not { } version)
            return BadRequest(new { message = L["Reload the page and try again."].Value });

        var result = await _apiClient.DeleteClinicalNoteDraftAsync(id, version);
        if (result.Succeeded)
        {
            TempData["SuccessMessage"] = "Draft deleted.";
            return Json(new { redirectUrl = Url.Action("Detail", "Patients", new { id = patientId }, null, null, "clinical-notes") });
        }

        return ApiError(result);
    }

    private IActionResult NoteMissing<T>(ClinicalNoteApiResult<T> result)
    {
        TempData["ErrorMessage"] = result.IsNotFound
            ? "This note no longer exists."
            : "Could not load the note. Please try again.";
        return RedirectToAction("Index", "Patients");
    }

    // Turns an API failure into JSON for the page script. Messages come from the API
    // in English and are translated here; they never contain note content.
    private IActionResult ApiError<T>(ClinicalNoteApiResult<T> result)
    {
        var problem = result.Problem;

        if (result.IsValidationError)
        {
            var errors = (problem?.Errors ?? new(StringComparer.OrdinalIgnoreCase))
                .ToDictionary(e => e.Key, e => e.Value.Select(Translate).ToArray(), StringComparer.OrdinalIgnoreCase);
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });
        }

        if (result.IsConflict && problem?.Code == "appointment_has_note" && problem.NoteId is { } noteId)
        {
            return Conflict(new
            {
                code = problem.Code,
                message = L["This appointment already has a clinical note."].Value,
                noteUrl = Url.Action(nameof(Edit), new { id = noteId })
            });
        }

        if (result.IsConflict)
        {
            return Conflict(new
            {
                code = problem?.Code,
                message = L[problem?.Title ?? "This note was changed elsewhere. Reload the page."].Value
            });
        }

        if (result.IsNotFound)
            return NotFound(new { message = L["This patient, therapist or note no longer exists. Reload the page and try again."].Value });

        return StatusCode(StatusCodes.Status502BadGateway,
            new { message = L["Something went wrong. Please try again."].Value });
    }

    // The API's field messages, some with numbers in them ("Must be at most 300
    // characters."), as the Arabic table's keys with {0} placeholders.
    private static readonly (Regex Pattern, string Key)[] ParameterisedMessages =
    [
        (new Regex(@"^Must be at most (\S+) characters\.$"), "Must be at most {0} characters."),
        (new Regex(@"^Must be between (\S+) and (\S+)\.$"), "Must be between {0} and {1}."),
        (new Regex(@"^Must be a whole number from (\S+) to (\S+)\.$"), "Must be a whole number from {0} to {1}."),
        (new Regex(@"^Must be at least (\S+)\.$"), "Must be at least {0}."),
        (new Regex(@"^Must be at most (\S+)\.$"), "Must be at most {0}."),
        (new Regex(@"^Must have at most (\S+) rows\.$"), "Must have at most {0} rows."),
        (new Regex(@"^Content must be at most (\S+) KB\.$"), "Content must be at most {0} KB."),
    ];

    private string Translate(string message)
    {
        foreach (var (pattern, key) in ParameterisedMessages)
        {
            var match = pattern.Match(message);
            if (match.Success)
                return L[key, match.Groups.Values.Skip(1).Select(g => (object)g.Value).ToArray()].Value;
        }
        return L[message].Value;
    }
}
