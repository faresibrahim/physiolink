using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.AdminPanel.Services;
using PhysioLink.AdminPanel.ViewModels;

namespace PhysioLink.AdminPanel.Controllers;

// Clinical notes in the admin panel: the list on the patient page and creating a
// note. Note content is clinical data: never log it or put it in TempData.
[Authorize]
public class ClinicalNoteController : BaseController
{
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
            CopyFromNoteId = form.CopyFromNoteId
        });

        if (result.Succeeded && result.Value != null)
            return Json(new { redirectUrl = Url.Action(nameof(Edit), new { id = result.Value.ClinicalNoteId }) });

        return ApiError(result);
    }

    // GET /ClinicalNote/Edit/{id} — placeholder until the editor (task 6).
    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var result = await _apiClient.GetClinicalNoteAsync(id);
        if (!result.Succeeded || result.Value == null)
        {
            TempData["ErrorMessage"] = result.IsNotFound
                ? "This note no longer exists."
                : "Could not load the note. Please try again.";
            return RedirectToAction("Index", "Patients");
        }

        return View(new ClinicalNoteEditViewModel { Note = result.Value });
    }

    // Turns an API failure into JSON for the page script. Messages come from the API
    // in English and are translated here; they never contain note content.
    private IActionResult ApiError<T>(ClinicalNoteApiResult<T> result)
    {
        var problem = result.Problem;

        if (result.IsValidationError)
        {
            var errors = (problem?.Errors ?? new(StringComparer.OrdinalIgnoreCase))
                .ToDictionary(e => e.Key, e => e.Value.Select(m => L[m].Value).ToArray(), StringComparer.OrdinalIgnoreCase);
            return BadRequest(new { message = L["Check the highlighted fields."].Value, errors });
        }

        if (result.IsConflict && problem?.Code == "appointment_has_note" && problem.NoteId is { } noteId)
        {
            return Conflict(new
            {
                message = L["This appointment already has a clinical note."].Value,
                noteUrl = Url.Action(nameof(Edit), new { id = noteId })
            });
        }

        if (result.IsConflict)
            return Conflict(new { message = L[problem?.Title ?? "This note was changed elsewhere. Reload the page."].Value });

        if (result.IsNotFound)
            return NotFound(new { message = L["This patient, therapist or note no longer exists. Reload the page and try again."].Value });

        return StatusCode(StatusCodes.Status502BadGateway,
            new { message = L["Something went wrong. Please try again."].Value });
    }
}
