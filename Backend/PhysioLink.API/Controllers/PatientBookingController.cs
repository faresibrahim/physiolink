using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PhysioLink.API.Extensions;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.API.Controllers
{
    // Slot-based booking for the signed-in patient (spec Phase 3 / 5). The patient is
    // always resolved from the JWT identity — never from the URL or body.
    [ApiController]
    [Route("api/v1/patients/me")]
    [Authorize(Roles = "Patient")]
    public class PatientBookingController : ControllerBase
    {
        private readonly IPatientSlotService _patientSlotService;

        public PatientBookingController(IPatientSlotService patientSlotService)
        {
            _patientSlotService = patientSlotService;
        }

        // GET /api/v1/patients/me/slots?from=&to=
        [HttpGet("slots")]
        public async Task<IActionResult> GetMySlots([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();
            var slots = await _patientSlotService.GetMySlotsAsync(userId, from, to, ct);
            return Ok(slots);
        }

        // POST /api/v1/patients/me/appointments  { slotId, type, notes }
        [HttpPost("appointments")]
        public async Task<IActionResult> RequestSlot([FromBody] RequestSlotDto request, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();

            var result = await _patientSlotService.RequestSlotAsync(userId, request, ct);
            return result.Outcome switch
            {
                RequestSlotOutcome.Created => StatusCode(StatusCodes.Status201Created, result.Appointment),
                RequestSlotOutcome.PatientNotFound => NotFound(),
                // Lost the race, slot gone, not their therapist, in the past, or unassigned.
                RequestSlotOutcome.Conflict => Conflict("That slot is no longer available."),
                _ => StatusCode(StatusCodes.Status500InternalServerError)
            };
        }

        // POST /api/v1/patients/me/appointments/{id}/reschedule  { slotId }
        [HttpPost("appointments/{id:guid}/reschedule")]
        public async Task<IActionResult> Reschedule(Guid id, [FromBody] RescheduleAppointmentDto request, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();

            var result = await _patientSlotService.RescheduleAsync(userId, id, request, ct);
            return result.Outcome switch
            {
                RescheduleOutcome.Requested => StatusCode(StatusCodes.Status201Created, result.Appointment),
                RescheduleOutcome.Moved => Ok(result.Appointment),
                RescheduleOutcome.NotFound => NotFound(),
                RescheduleOutcome.SlotUnavailable => Conflict("That slot is no longer available."),
                RescheduleOutcome.TooLate => UnprocessableEntity(
                    $"Sessions can't be rescheduled in the app within {RescheduleResult.Cutoff.TotalHours:0} hours of the start. Please contact your clinic."),
                RescheduleOutcome.NotReschedulable => UnprocessableEntity("This appointment can't be rescheduled."),
                _ => StatusCode(StatusCodes.Status500InternalServerError)
            };
        }

        // POST /api/v1/patients/me/appointments/{id}/cancel
        [HttpPost("appointments/{id:guid}/cancel")]
        public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();

            var result = await _patientSlotService.CancelAsync(userId, id, ct);
            return result.Outcome switch
            {
                CancelOutcome.Cancelled => Ok(result.Appointment),
                CancelOutcome.NotFound => NotFound(),
                CancelOutcome.TooLate => UnprocessableEntity(
                    $"Sessions can't be cancelled in the app within {CancelResult.Cutoff.TotalHours:0} hours of the start. Please contact your clinic."),
                CancelOutcome.NotCancellable => UnprocessableEntity("This appointment can't be cancelled."),
                _ => StatusCode(StatusCodes.Status500InternalServerError)
            };
        }

        // GET /api/v1/patients/me/appointments
        [HttpGet("appointments")]
        public async Task<IActionResult> GetMyAppointments(CancellationToken ct)
        {
            if (User.GetApplicationUserId() is not { } userId) return Unauthorized();
            var appointments = await _patientSlotService.GetMyAppointmentsAsync(userId, ct);
            return Ok(appointments);
        }
    }
}
