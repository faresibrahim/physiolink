using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.API.Controllers.Admin
{
    // Clinical note form definitions. Unlocked profiles only: patients also hold a JWT with
    // a ClinicId, and clinical documentation is not visible in the patient app.
    [Authorize(Policy = AuthPolicies.Profile)]
    [ApiController]
    [Route("api/v1/admin/clinical-note-templates")]
    public class ClinicalNoteTemplatesController : ControllerBase
    {
        private readonly IClinicalNoteTemplateRegistry _registry;
        private readonly ITemplateFeedbackService _feedback;

        public ClinicalNoteTemplatesController(IClinicalNoteTemplateRegistry registry, ITemplateFeedbackService feedback)
        {
            _registry = registry;
            _feedback = feedback;
        }

        // The latest version of every template (what a new note starts with).
        [HttpGet]
        public ActionResult<List<ClinicalNoteTemplateDto>> GetAll()
        {
            return Ok(_registry.GetAllLatest().Select(ClinicalNoteTemplateDto.From).ToList());
        }

        // One exact version, for rendering a note written with an older version.
        [HttpGet("{key}/versions/{version:int}")]
        public ActionResult<ClinicalNoteTemplateDto> GetVersion(string key, int version)
        {
            var template = _registry.Get(key, version);
            if (template == null) return NotFound();
            return Ok(ClinicalNoteTemplateDto.From(template));
        }

        // Pilot feedback: a therapist's suggestion for changing a form (or one of its
        // sections), sent from the note editor. 201 with the stored ids; 400 with
        // field-keyed errors when the form version or section doesn't exist.
        [HttpPost("feedback")]
        public async Task<IActionResult> SubmitFeedback([FromBody] CreateTemplateFeedbackDto request, CancellationToken ct)
        {
            var result = await _feedback.SubmitAsync(request, ct);
            if (!result.Succeeded) return ClinicalNotesController.ToErrorResult(result);
            return StatusCode(StatusCodes.Status201Created, result.Value);
        }
    }
}
