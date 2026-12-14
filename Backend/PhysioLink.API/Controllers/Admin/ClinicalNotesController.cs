using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;

namespace PhysioLink.API.Controllers.Admin
{
    // Clinical notes (initial assessments and SOAP notes). Unlocked profiles only: patients
    // also hold a JWT with a ClinicId, and these notes are not visible in the app. The
    // owner reads; only the patient's therapist writes.
    // Errors are ProblemDetails; 409s carry a "code" extension so the panel can tell
    // a locked note from a stale save from a duplicate.
    [Authorize(Policy = AuthPolicies.Profile)]
    [ApiController]
    [Route("api/v1/admin")]
    public class ClinicalNotesController : ControllerBase
    {
        // Content is capped at 256 KB by the validator; this leaves room for the
        // rest of the request and rejects anything absurd before it is parsed.
        private const long MaxSaveRequestBytes = 512 * 1024;

        private readonly IClinicalNoteService _notes;

        public ClinicalNotesController(IClinicalNoteService notes)
        {
            _notes = notes;
        }

        [HttpGet("patients/{patientId:guid}/clinical-notes")]
        public async Task<IActionResult> GetForPatient(
            Guid patientId,
            [FromQuery] ClinicalNoteType? type,
            [FromQuery] ClinicalNoteStatus? status,
            int page = 1,
            int pageSize = 20,
            CancellationToken ct = default)
        {
            var result = await _notes.GetForPatientAsync(patientId, type, status, page, pageSize, ct);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpPost("patients/{patientId:guid}/clinical-notes")]
        public async Task<IActionResult> Create(Guid patientId, [FromBody] CreateClinicalNoteDto request, CancellationToken ct)
        {
            var result = await _notes.CreateAsync(patientId, request, ct);
            if (!result.Succeeded) return ToErrorResult(result);

            return CreatedAtAction(nameof(GetById), new { id = result.Value!.ClinicalNoteId }, result.Value);
        }

        // So the panel can decide whether to offer "Start from previous note".
        // 204 when the patient has no signed note (of that type).
        [HttpGet("patients/{patientId:guid}/clinical-notes/latest-signed")]
        public async Task<IActionResult> GetLatestSigned(Guid patientId, [FromQuery] ClinicalNoteType? type, CancellationToken ct)
        {
            var result = await _notes.GetLatestSignedAsync(patientId, type, ct);
            if (!result.Succeeded) return ToErrorResult(result);
            if (result.Value == null) return NoContent();
            return Ok(result.Value);
        }

        // The current clinic's name, address and phone for the printed note's letterhead.
        [HttpGet("clinical-notes/letterhead")]
        public async Task<IActionResult> GetLetterhead(CancellationToken ct)
        {
            var letterhead = await _notes.GetLetterheadAsync(ct);
            if (letterhead == null) return NotFound();
            return Ok(letterhead);
        }

        [HttpGet("clinical-notes/{id:guid}")]
        public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
        {
            var note = await _notes.GetByIdAsync(id, ct);
            if (note == null) return NotFound();
            return Ok(note);
        }

        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpPut("clinical-notes/{id:guid}")]
        [RequestSizeLimit(MaxSaveRequestBytes)]
        public async Task<IActionResult> SaveDraft(Guid id, [FromBody] SaveClinicalNoteDraftDto request, CancellationToken ct)
        {
            var result = await _notes.SaveDraftAsync(id, request, ct);
            if (!result.Succeeded) return ToErrorResult(result);
            return Ok(result.Value);
        }

        // ?version= is the draft version the client last saw (required): deleting a
        // draft that changed since then answers 409, like a stale save.
        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpDelete("clinical-notes/{id:guid}")]
        public async Task<IActionResult> DeleteDraft(Guid id, [FromQuery] uint? version, CancellationToken ct)
        {
            if (version is not { } seen)
            {
                return ToErrorResult(ClinicalNoteResult<bool>.Invalid("version", "Version is required."));
            }

            var result = await _notes.DeleteDraftAsync(id, seen, ct);
            if (!result.Succeeded) return ToErrorResult(result);
            return NoContent();
        }

        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpPost("clinical-notes/{id:guid}/sign")]
        public async Task<IActionResult> Sign(Guid id, [FromBody] SignClinicalNoteDto request, CancellationToken ct)
        {
            var result = await _notes.SignAsync(id, request, ct);
            if (!result.Succeeded) return ToErrorResult(result);
            return Ok(result.Value);
        }

        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpPost("clinical-notes/{id:guid}/addenda")]
        public async Task<IActionResult> AddAddendum(Guid id, [FromBody] AddClinicalNoteAddendumDto request, CancellationToken ct)
        {
            var result = await _notes.AddAddendumAsync(id, request, ct);
            if (!result.Succeeded) return ToErrorResult(result);
            return CreatedAtAction(nameof(GetById), new { id }, result.Value);
        }

        // Built directly (not via ProblemDetailsFactory) so the mapping is easy to
        // test without a running host. Never include note content here.
        [NonAction]
        public static IActionResult ToErrorResult<T>(ClinicalNoteResult<T> result)
        {
            switch (result.Outcome)
            {
                case ClinicalNoteOutcome.NotFound:
                    return new NotFoundResult();

                case ClinicalNoteOutcome.ValidationFailed:
                    return new BadRequestObjectResult(new ValidationProblemDetails(result.Errors ?? new())
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "The note has invalid fields."
                    });

                case ClinicalNoteOutcome.NoteLocked:
                    return ConflictWithCode("note_locked", "This note is signed and can no longer be changed.");

                case ClinicalNoteOutcome.VersionConflict:
                    return ConflictWithCode("version_conflict", "This note was changed in another tab. Reload to see the latest version.");

                case ClinicalNoteOutcome.AppointmentHasNote:
                    var problem = ConflictProblem("appointment_has_note", "This appointment already has a clinical note.");
                    problem.Extensions["noteId"] = result.ExistingNoteId;
                    return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict };

                case ClinicalNoteOutcome.NoteNotSigned:
                    return ConflictWithCode("note_not_signed", "Addenda can only be added to a signed note.");

                default:
                    throw new InvalidOperationException($"Unexpected clinical note outcome {result.Outcome}.");
            }
        }

        private static ObjectResult ConflictWithCode(string code, string title) =>
            new(ConflictProblem(code, title)) { StatusCode = StatusCodes.Status409Conflict };

        private static ProblemDetails ConflictProblem(string code, string title)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = title,
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.10"
            };
            problem.Extensions["code"] = code;
            return problem;
        }
    }
}
