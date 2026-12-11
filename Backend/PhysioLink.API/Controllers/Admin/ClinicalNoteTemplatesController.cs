using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.API.Controllers.Admin
{
    // Clinical note form definitions. ClinicAdmin only: patients also hold a JWT with
    // a ClinicId, and clinical documentation is not visible in the patient app.
    [Authorize(Roles = "ClinicAdmin")]
    [ApiController]
    [Route("api/v1/admin/clinical-note-templates")]
    public class ClinicalNoteTemplatesController : ControllerBase
    {
        private readonly IClinicalNoteTemplateRegistry _registry;

        public ClinicalNoteTemplatesController(IClinicalNoteTemplateRegistry registry)
        {
            _registry = registry;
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
    }
}
