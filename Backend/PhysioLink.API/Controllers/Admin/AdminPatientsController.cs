using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Authorization;
using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.API.Controllers.Admin
{
    [Authorize(Policy = AuthPolicies.Profile)]
    [ApiController]
    [Route("api/v1/admin/patients")]
    public class AdminPatientsController : ControllerBase
    {
        private readonly IAdminPatientService _adminPatientService;
        private readonly IPatientAttachmentService _attachmentService;
        private readonly IPatientProgressService _progressService;
        private readonly ITherapistReminderService _reminderService;

        public AdminPatientsController(
            IAdminPatientService adminPatientService,
            IPatientAttachmentService attachmentService,
            IPatientProgressService progressService,
            ITherapistReminderService reminderService)
        {
            _adminPatientService = adminPatientService;
            _attachmentService = attachmentService;
            _progressService = progressService;
            _reminderService = reminderService;
        }

        // Exercise adherence for the patient progress page. weekOffset picks the
        // week shown in detail: 0 = this week, -1 = last week (clamped server-side).
        [HttpGet("{id:guid}/progress")]
        public async Task<IActionResult> GetProgress(Guid id, int weekOffset = 0)
        {
            var result = await _progressService.GetAsync(id, weekOffset);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpGet]
        public async Task<IActionResult> GetAll(int page = 1, int pageSize = 10, Guid? therapistId = null, [FromQuery] string? search = null)
        {
            var result = await _adminPatientService.GetAllAsync(page, pageSize, therapistId, search);
            return Ok(result);
        }

        [HttpGet("{id:guid}")]
        public async Task<IActionResult> GetById(Guid id)
        {
            var result = await _adminPatientService.GetByIdAsync(id);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] CreatePatientDto createPatientDto)
        {
            try
            {
                var result = await _adminPatientService.CreateAsync(createPatientDto);
                return CreatedAtAction(nameof(GetById), new { id = result.PatientId }, result);
            }
            catch (EmailInUseException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (UsernameInUseException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (TherapistNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        [HttpPut("{id:guid}")]
        public async Task<IActionResult> Update(Guid id, [FromBody] UpdatePatientDto updatePatientDto)
        {
            try
            {
                var result = await _adminPatientService.UpdateAsync(id, updatePatientDto);
                if (result == null) return NotFound();
                return Ok(result);
            }
            catch (EmailInUseException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (UsernameInUseException ex)
            {
                return Conflict(new { message = ex.Message });
            }
            catch (TherapistNotFoundException ex)
            {
                return NotFound(new { message = ex.Message });
            }
        }

        [HttpPut("{id:guid}/active")]
        public async Task<IActionResult> SetActive(Guid id, [FromBody] SetPatientActiveDto dto)
        {
            var result = await _adminPatientService.SetActiveAsync(id, dto.IsActive!.Value);
            if (!result) return NotFound();
            return NoContent();
        }

        // Pushes "your therapist is reminding you" to the patient's phone, once per clinic
        // day. Therapist only: that is who the message says it is from.
        [Authorize(Roles = ProfileRoles.Therapist)]
        [HttpPost("{id:guid}/exercise-reminder")]
        public async Task<IActionResult> SendExerciseReminder(Guid id) =>
            await _reminderService.SendAsync(id) switch
            {
                TherapistReminderResult.Sent => NoContent(),
                TherapistReminderResult.PatientNotFound => NotFound(),
                TherapistReminderResult.PatientInactive =>
                    Conflict(new { message = "This patient is inactive, so no reminder was sent." }),
                TherapistReminderResult.NoActiveExercises =>
                    Conflict(new { message = "This patient has no active exercises to be reminded about." }),
                TherapistReminderResult.NoDevice =>
                    Conflict(new { message = "This patient can't get notifications yet. They need to sign in to the app and allow notifications." }),
                TherapistReminderResult.AlreadySentToday =>
                    Conflict(new { message = "A reminder was already sent today. You can send another one tomorrow." }),
                _ => StatusCode(StatusCodes.Status502BadGateway, new { message = "The notification could not be sent." })
            };

        [Authorize(Roles = ProfileRoles.Owner)]
        [HttpDelete("{id:guid}")]
        public async Task<IActionResult> Delete(Guid id)
        {
            var result = await _adminPatientService.DeleteAsync(id);
            if (!result) return NotFound();
            return NoContent();
        }

        // ── Attachments ──────────────────────────────────────────────────────

        [HttpGet("{id:guid}/attachments")]
        public async Task<IActionResult> GetAttachments(Guid id)
        {
            var result = await _attachmentService.GetForPatientAsync(id);
            if (result == null) return NotFound();
            return Ok(result);
        }

        [HttpPost("{id:guid}/attachments")]
        [RequestSizeLimit(PatientAttachmentService.MaxUploadRequestBytes)]
        public async Task<IActionResult> UploadAttachment(Guid id, IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { message = "No file was uploaded." });

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream);

            var uploadedBy = User.FindFirstValue(ClaimTypes.Email);

            try
            {
                var result = await _attachmentService.UploadAsync(
                    id, file.FileName, file.ContentType, stream.ToArray(), uploadedBy);
                if (result == null) return NotFound();
                return CreatedAtAction(nameof(GetAttachments), new { id }, result);
            }
            catch (AttachmentValidationException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpGet("{id:guid}/attachments/{attachmentId:guid}/download")]
        public async Task<IActionResult> DownloadAttachment(Guid id, Guid attachmentId)
        {
            var content = await _attachmentService.GetContentAsync(id, attachmentId);
            if (content == null) return NotFound();
            return File(content.Content, content.ContentType, content.FileName);
        }

        [HttpDelete("{id:guid}/attachments/{attachmentId:guid}")]
        public async Task<IActionResult> DeleteAttachment(Guid id, Guid attachmentId)
        {
            var result = await _attachmentService.DeleteAsync(id, attachmentId);
            if (!result) return NotFound();
            return NoContent();
        }
    }
}
