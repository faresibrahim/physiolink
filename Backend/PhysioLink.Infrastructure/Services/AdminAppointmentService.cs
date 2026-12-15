using FirebaseAdmin.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.Appointments;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    public class AdminAppointmentService : IAdminAppointmentService
    {
        private readonly PhysioLinkDbContext _dbContext;
        private readonly ICurrentClinicService _currentClinicService;
        private readonly ISlotExpiryService _expiryService;
        private readonly IPushNotificationSender _pushSender;
        private readonly ILogger<AdminAppointmentService> _logger;

        public AdminAppointmentService(
            PhysioLinkDbContext dbContext,
            ICurrentClinicService currentClinicService,
            ISlotExpiryService expiryService,
            IPushNotificationSender pushSender,
            ILogger<AdminAppointmentService> logger)
        {
            _dbContext = dbContext;
            _currentClinicService = currentClinicService;
            _expiryService = expiryService;
            _pushSender = pushSender;
            _logger = logger;
        }

        public async Task<PagedResult<AdminAppointmentDto>> GetAllAsync(int page, int pageSize, DateTime? from = null, DateTime? to = null, string? status = null, string? therapistName = null)
        {
            var clinicId = _currentClinicService.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            // Materialize time-driven transitions first so the board reflects reality:
            // past-due requests read as Expired and past-due confirmed as Completed
            // (the latter then falls out of any upcoming window the caller passes).
            await _expiryService.SweepAsync();

            var baseQuery = _dbContext.Appointments.AsNoTracking()
                .Where(a => a.ClinicId == clinicId);

            if (from.HasValue)
                baseQuery = baseQuery.Where(a => a.AppointmentTime >= DateTime.SpecifyKind(from.Value, DateTimeKind.Utc));

            if (to.HasValue)
                baseQuery = baseQuery.Where(a => a.AppointmentTime < DateTime.SpecifyKind(to.Value, DateTimeKind.Utc));

            if (!string.IsNullOrEmpty(status) && Enum.TryParse<AppointmentStatus>(status, true, out var parsedStatus))
                baseQuery = baseQuery.Where(a => a.Status == parsedStatus);

            // Same exact-name match as History, so both filters behave identically.
            if (!string.IsNullOrEmpty(therapistName))
                baseQuery = baseQuery.Where(a => a.TherapistName == therapistName);

            var query = WithClinicalNotes(baseQuery).OrderBy(a => a.AppointmentTime);

            var totalCount = await query.CountAsync();

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResult<AdminAppointmentDto>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalRecordCount = totalCount,
                TotalPages = (int)Math.Ceiling((double)totalCount / pageSize)
            };
        }

        public async Task<PagedResult<AdminAppointmentDto>> GetHistoryAsync(int page, int pageSize, string? status = null, string? therapistName = null)
        {
            var clinicId = _currentClinicService.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            // Settle time-driven transitions so past-due confirmed/requested rows are
            // already Completed/Expired before we read the archive.
            await _expiryService.SweepAsync();

            // History = every appointment whose due date is in the past. Using the same
            // date boundary the board uses keeps the two views complementary: an
            // appointment shows on the board OR in History, never both.
            var todayUtc = ClinicTime.TodayStartUtc;

            var baseQuery = _dbContext.Appointments.AsNoTracking()
                .Where(a => a.ClinicId == clinicId && a.AppointmentTime < todayUtc);

            if (!string.IsNullOrEmpty(status) && Enum.TryParse<AppointmentStatus>(status, true, out var parsedStatus))
                baseQuery = baseQuery.Where(a => a.Status == parsedStatus);

            if (!string.IsNullOrEmpty(therapistName))
                baseQuery = baseQuery.Where(a => a.TherapistName == therapistName);

            var query = WithClinicalNotes(baseQuery).OrderByDescending(a => a.AppointmentTime);

            var totalCount = await query.CountAsync();

            var items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PagedResult<AdminAppointmentDto>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalRecordCount = totalCount,
                TotalPages = (int)Math.Ceiling((double)totalCount / pageSize)
            };
        }

        public async Task<AdminAppointmentDto?> GetByIdAsync(Guid id)
        {
            return await WithClinicalNotes(_dbContext.Appointments.AsNoTracking()
                    .Where(a => a.AppointmentId == id))
                .FirstOrDefaultAsync();
        }

        // The admin read model, with the appointment's clinical note (if any) joined
        // in one query: a LEFT JOIN, not a lookup per row. The notes' query filter
        // keeps it to the current clinic and drops deleted drafts, and the unique
        // index on ClinicalNotes.AppointmentId means a row never doubles up.
        private IQueryable<AdminAppointmentDto> WithClinicalNotes(IQueryable<Appointment> appointments) =>
            from a in appointments
            join n in _dbContext.ClinicalNotes on (Guid?)a.AppointmentId equals n.AppointmentId into notes
            from n in notes.DefaultIfEmpty()
            select new AdminAppointmentDto
            {
                AppointmentId = a.AppointmentId,
                Title = a.Title,
                Notes = a.Notes,
                PatientId = a.PatientId,
                PatientName = _dbContext.Patients
                    .Where(p => p.PatientId == a.PatientId)
                    .Select(p => p.FirstName + " " + p.LastName)
                    .FirstOrDefault() ?? string.Empty,
                TherapistId = a.TherapistId == Guid.Empty ? null : a.TherapistId,
                TherapistName = a.TherapistName,
                AppointmentTime = a.AppointmentTime,
                Status = a.Status,
                ClinicalNoteId = n == null ? null : n.ClinicalNoteId,
                ClinicalNoteStatus = n == null ? null : n.Status,
                DecidedByName = _dbContext.ClinicProfiles
                    .Where(cp => cp.ClinicProfileId == a.DecidedByProfileId)
                    .Select(cp => cp.DisplayName)
                    .FirstOrDefault()
            };

        private const string InactiveTherapistMessage =
            "This therapist is currently unavailable and can't be booked.";

        private const string InactivePatientMessage =
            "This patient is inactive and can't be booked.";

        public async Task<AdminAppointmentDto?> CreateAsync(CreateAppointmentDto dto)
        {
            var clinicId = _currentClinicService.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            var patient = await _dbContext.Patients.AsNoTracking()
                .Where(p => p.PatientId == dto.PatientId)
                .Select(p => new { Name = p.FirstName + " " + p.LastName, p.IsActive })
                .FirstOrDefaultAsync();

            // Scoped by the global filter: another clinic's patient, or another
            // therapist's, is not found.
            if (patient == null) return null;

            if (!patient.IsActive)
                throw new SlotConflictException(InactivePatientMessage);

            var patientName = patient.Name;

            // Set when a therapist is booking: only into their own schedule.
            var ownTherapistId = _currentClinicService.GetTherapistScope();

            // Slot-driven booking (the "New Appointment" modal): claim a specific open
            // slot so this path and the slot grid can never double-book. The slot is
            // the source of truth for time + therapist, and the appointment is created
            // already Confirmed (an admin booking on the patient's behalf is firm).
            if (dto.SlotId is Guid slotId)
            {
                var slotTherapistActive = await _dbContext.AppointmentSlots.AsNoTracking()
                    .Where(s => s.Id == slotId && (ownTherapistId == null || s.TherapistId == ownTherapistId))
                    .Select(s => (bool?)s.Therapist!.IsActive)
                    .FirstOrDefaultAsync();
                if (slotTherapistActive == false)
                    throw new SlotConflictException(InactiveTherapistMessage);

                await using var tx = await _dbContext.Database.BeginTransactionAsync();

                // Race-safe: only succeeds while the slot is still Available (clinic-
                // scoped by the global filter). The loser sees 0 rows. The slot's owner is
                // checked here because the filter also shows a therapist some slots that
                // aren't theirs; those answer the same as a slot that doesn't exist.
                var claimed = await _dbContext.AppointmentSlots
                    .Where(s => s.Id == slotId
                                && (ownTherapistId == null || s.TherapistId == ownTherapistId)
                                && s.Status == SlotStatus.Available
                                && s.ScheduledAt > DateTime.UtcNow)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, SlotStatus.Booked));

                if (claimed == 0)
                    throw new SlotConflictException("That time was just taken. Please pick another open slot.");

                var slot = await _dbContext.AppointmentSlots.AsNoTracking()
                    .Where(s => s.Id == slotId)
                    .Select(s => new { s.ScheduledAt, s.TherapistId })
                    .FirstAsync();

                var slotTherapist = await _dbContext.Therapists.AsNoTracking()
                    .Where(t => t.TherapistId == slot.TherapistId)
                    .Select(t => new { t.FirstName, t.LastName })
                    .FirstAsync();

                var booked = new Appointment
                {
                    Status = AppointmentStatus.Confirmed,
                    AppointmentTime = slot.ScheduledAt,
                    PatientId = dto.PatientId,
                    TherapistId = slot.TherapistId,
                    TherapistName = slotTherapist.FirstName + " " + slotTherapist.LastName,
                    AppointmentSlotId = slotId,
                    ClinicId = clinicId,
                    Notes = dto.Notes,
                    Title = dto.Title,
                    // Booked straight to Confirmed: whoever booked it decided it.
                    DecidedByProfileId = _currentClinicService.GetCurrentProfileId(),
                    DecidedAtUtc = DateTime.UtcNow
                };

                _dbContext.Appointments.Add(booked);
                await _dbContext.SaveChangesAsync();
                await tx.CommitAsync();

                // Booked straight to Confirmed, so there is no later Accept step to
                // notify the patient — tell them now.
                await SendAppointmentConfirmedPushAsync(booked, CancellationToken.None);

                return new AdminAppointmentDto
                {
                    AppointmentId = booked.AppointmentId,
                    Title = booked.Title,
                    Notes = booked.Notes,
                    PatientId = booked.PatientId,
                    PatientName = patientName,
                    TherapistName = booked.TherapistName,
                    AppointmentTime = booked.AppointmentTime,
                    Status = booked.Status
                };
            }

            var appointmentTimeUtc = DateTime.SpecifyKind(dto.AppointmentTime, DateTimeKind.Utc);

            // TherapistId is a non-null FK now (spec 1.4). Resolve one within the
            // clinic: prefer a name match, otherwise fall back to the patient's
            // assigned therapist so the appointment always references a real row. A
            // therapist books for themselves, whatever name was sent.
            var therapist = await _dbContext.Therapists.AsNoTracking()
                .Where(t => ownTherapistId != null
                    ? t.TherapistId == ownTherapistId
                    : !string.IsNullOrEmpty(dto.TherapistName)
                      && (t.FirstName + " " + t.LastName) == dto.TherapistName)
                .Select(t => new { t.TherapistId, t.FirstName, t.LastName, t.IsActive })
                .FirstOrDefaultAsync();

            if (therapist == null)
            {
                var assignedTherapistId = await _dbContext.Patients.AsNoTracking()
                    .Where(p => p.PatientId == dto.PatientId)
                    .Select(p => p.TherapistId)
                    .FirstOrDefaultAsync();

                therapist = await _dbContext.Therapists.AsNoTracking()
                    .Where(t => assignedTherapistId != null && t.TherapistId == assignedTherapistId)
                    .Select(t => new { t.TherapistId, t.FirstName, t.LastName, t.IsActive })
                    .FirstOrDefaultAsync();
            }

            if (therapist == null)
                throw new InvalidOperationException("No therapist could be resolved for this appointment.");

            if (!therapist.IsActive)
                throw new SlotConflictException(InactiveTherapistMessage);

            var appointment = new Appointment
            {
                Status = AppointmentStatus.Requested,
                AppointmentTime = appointmentTimeUtc,
                PatientId = dto.PatientId,
                TherapistId = therapist.TherapistId,
                TherapistName = therapist.FirstName + " " + therapist.LastName,
                ClinicId = clinicId,
                Notes = dto.Notes,
                Title = dto.Title
            };

            _dbContext.Appointments.Add(appointment);
            await _dbContext.SaveChangesAsync();

            return new AdminAppointmentDto
            {
                AppointmentId = appointment.AppointmentId,
                Title = appointment.Title,
                Notes = appointment.Notes,
                PatientId = appointment.PatientId,
                PatientName = patientName,
                TherapistName = appointment.TherapistName,
                AppointmentTime = appointment.AppointmentTime,
                Status = appointment.Status
            };
        }

        public async Task<AdminAppointmentDto?> UpdateAsync(Guid id, UpdateAppointmentDto dto)
        {
            var appointment = await _dbContext.Appointments
                .SingleOrDefaultAsync(a => a.AppointmentId == id);

            if (appointment == null) return null;

            var patientName = await _dbContext.Patients.AsNoTracking()
                .Where(p => p.PatientId == appointment.PatientId)
                .Select(p => p.FirstName + " " + p.LastName)
                .FirstOrDefaultAsync() ?? string.Empty;

            appointment.Title = dto.Title;
            appointment.Notes = dto.Notes;
            if (dto.TherapistName != null)
                appointment.TherapistName = dto.TherapistName;
            if (dto.AppointmentTime is DateTime appointmentTime)
                appointment.AppointmentTime = DateTime.SpecifyKind(appointmentTime, DateTimeKind.Utc);
            appointment.Status = dto.Status;

            await _dbContext.SaveChangesAsync();

            return new AdminAppointmentDto
            {
                AppointmentId = appointment.AppointmentId,
                Title = appointment.Title,
                Notes = appointment.Notes,
                PatientId = appointment.PatientId,
                PatientName = patientName,
                TherapistName = appointment.TherapistName,
                AppointmentTime = appointment.AppointmentTime,
                Status = appointment.Status
            };
        }

        public async Task<bool> DeleteAsync(Guid id)
        {
            var appointment = await _dbContext.Appointments
                .FirstOrDefaultAsync(a => a.AppointmentId == id);

            if (appointment == null) return false;

            appointment.IsDeleted = true;
            await _dbContext.SaveChangesAsync();
            return true;
        }

        public async Task<List<AppointmentRequestQueueDto>> GetRequestsAsync(Guid? therapistId, CancellationToken ct = default)
        {
            // Expired requests must never appear in the live queue (spec 4.1).
            await _expiryService.SweepAsync(ct);

            var query = _dbContext.Appointments.AsNoTracking()
                .Where(a => a.Status == AppointmentStatus.Requested);

            if (therapistId.HasValue)
                query = query.Where(a => a.TherapistId == therapistId.Value);

            return await query
                .OrderBy(a => a.AppointmentTime)
                .Select(a => new AppointmentRequestQueueDto
                {
                    AppointmentId = a.AppointmentId,
                    PatientId = a.PatientId,
                    PatientName = _dbContext.Patients
                        .Where(p => p.PatientId == a.PatientId)
                        .Select(p => p.FirstName + " " + p.LastName)
                        .FirstOrDefault() ?? string.Empty,
                    TherapistId = a.TherapistId,
                    TherapistName = a.TherapistName,
                    ScheduledAt = a.AppointmentTime,
                    Type = a.Title,
                    Notes = a.Notes,
                    RequestedAt = a.CreatedAt,
                    Status = a.Status,
                    RescheduleFrom = _dbContext.Appointments
                        .Where(o => o.AppointmentId == a.RescheduleOfAppointmentId)
                        .Select(o => (DateTime?)o.AppointmentTime)
                        .FirstOrDefault()
                })
                .ToListAsync(ct);
        }

        public async Task<AppointmentActionOutcome> AcceptAsync(Guid appointmentId, CancellationToken ct = default)
        {
            // Accept -> Confirmed / slot Booked (spec 4.2). Accepting a reschedule
            // request also retires the session it replaces and frees that slot, in
            // the same SaveChanges.
            var replacedOriginal = false;
            var (outcome, appointment) = await TransitionAsync(
                appointmentId,
                required: AppointmentStatus.Requested,
                next: AppointmentStatus.Confirmed,
                slotNext: SlotStatus.Booked,
                ct,
                beforeSave: async accepted =>
                {
                    var original = await LoadPendingOriginalAsync(accepted, ct);
                    if (original == null) return;
                    original.Status = AppointmentStatus.Rescheduled;
                    if (original.AppointmentSlot is { Status: SlotStatus.Booked })
                        original.AppointmentSlot.Status = SlotStatus.Available;
                    replacedOriginal = true;
                });

            if (outcome == AppointmentActionOutcome.Ok && appointment != null)
            {
                if (replacedOriginal)
                    await SendAppointmentPushAsync(
                        appointment,
                        "Appointment rescheduled",
                        $"Your session has moved to {ClinicTime.ToLocal(appointment.AppointmentTime):MMM d 'at' h:mm tt}.",
                        ct);
                else
                    await SendAppointmentConfirmedPushAsync(appointment, ct);
            }

            return outcome;
        }

        public async Task<AppointmentActionOutcome> RejectAsync(Guid appointmentId, CancellationToken ct = default)
        {
            // Reject -> slot back in the pool (spec 4.3 / D6). A rejected reschedule
            // request leaves the original session booked as it was.
            Appointment? keptOriginal = null;
            var (outcome, appointment) = await TransitionAsync(
                appointmentId,
                required: AppointmentStatus.Requested,
                next: AppointmentStatus.Rejected,
                slotNext: SlotStatus.Available,
                ct,
                beforeSave: async rejected => keptOriginal = await LoadPendingOriginalAsync(rejected, ct));

            if (outcome == AppointmentActionOutcome.Ok && appointment != null && keptOriginal != null)
                await SendAppointmentPushAsync(
                    appointment,
                    "Reschedule request declined",
                    $"We couldn't move your session to {ClinicTime.ToLocal(appointment.AppointmentTime):MMM d 'at' h:mm tt}. Your appointment on {ClinicTime.ToLocal(keptOriginal.AppointmentTime):MMM d 'at' h:mm tt} is still booked.",
                    ct);
            else if (outcome == AppointmentActionOutcome.Ok && appointment != null)
                await SendAppointmentPushAsync(
                    appointment,
                    "Appointment request declined",
                    $"Your request for {ClinicTime.ToLocal(appointment.AppointmentTime):MMM d 'at' h:mm tt} couldn't be accepted. Please pick another time.",
                    ct);

            return outcome;
        }

        public async Task<AppointmentActionOutcome> CancelAsync(Guid appointmentId, CancellationToken ct = default)
        {
            // Cancel a confirmed booking -> CancelledByClinic / slot freed (spec 4.4 / D8).
            // Default to freeing the slot; taking the therapist off entirely is a
            // separate concern left to the toggle-off grid.
            var (outcome, appointment) = await TransitionAsync(
                appointmentId,
                required: AppointmentStatus.Confirmed,
                next: AppointmentStatus.CancelledByClinic,
                slotNext: SlotStatus.Available,
                ct);

            if (outcome == AppointmentActionOutcome.Ok && appointment != null)
                await SendAppointmentPushAsync(
                    appointment,
                    "Appointment cancelled",
                    $"Your appointment on {ClinicTime.ToLocal(appointment.AppointmentTime):MMM d 'at' h:mm tt} has been cancelled by the clinic.",
                    ct);

            return outcome;
        }

        // Shared guarded transition: load the appointment (clinic-scoped) with its
        // slot, verify the required current state, then flip appointment + slot in one
        // SaveChanges (a single transaction). Also loads Patient so a successful
        // transition can push-notify without a second round trip.
        private async Task<(AppointmentActionOutcome Outcome, Appointment? Appointment)> TransitionAsync(
            Guid appointmentId,
            AppointmentStatus required,
            AppointmentStatus next,
            SlotStatus slotNext,
            CancellationToken ct,
            Func<Appointment, Task>? beforeSave = null)
        {
            var appointment = await _dbContext.Appointments
                .Include(a => a.AppointmentSlot)
                .Include(a => a.Patient)
                .FirstOrDefaultAsync(a => a.AppointmentId == appointmentId, ct);

            if (appointment == null) return (AppointmentActionOutcome.NotFound, null);
            if (appointment.Status != required) return (AppointmentActionOutcome.InvalidState, null);

            appointment.Status = next;
            // Accepted, declined or cancelled: who, and when.
            appointment.DecidedByProfileId = _currentClinicService.GetCurrentProfileId();
            appointment.DecidedAtUtc = DateTime.UtcNow;
            if (appointment.AppointmentSlot != null)
                appointment.AppointmentSlot.Status = slotNext;

            if (beforeSave != null)
                await beforeSave(appointment);

            await _dbContext.SaveChangesAsync(ct);
            return (AppointmentActionOutcome.Ok, appointment);
        }

        // The still-confirmed session a reschedule request would replace, or null
        // when this isn't a reschedule request or the original has since changed
        // (e.g. the clinic cancelled it meanwhile).
        private async Task<Appointment?> LoadPendingOriginalAsync(Appointment request, CancellationToken ct)
        {
            if (request.RescheduleOfAppointmentId is not Guid originalId) return null;
            return await _dbContext.Appointments
                .Include(a => a.AppointmentSlot)
                .FirstOrDefaultAsync(a => a.AppointmentId == originalId
                                          && a.Status == AppointmentStatus.Confirmed, ct);
        }

        private Task SendAppointmentConfirmedPushAsync(Appointment appointment, CancellationToken ct) =>
            SendAppointmentPushAsync(
                appointment,
                "Appointment confirmed",
                $"Your appointment on {ClinicTime.ToLocal(appointment.AppointmentTime):MMM d 'at' h:mm tt} has been confirmed.",
                ct);

        // Best-effort — a dead token or FCM outage must never fail the appointment
        // action itself, which already committed before this is called.
        private async Task SendAppointmentPushAsync(Appointment appointment, string title, string body, CancellationToken ct)
        {
            // A freshly created appointment has no Patient navigation loaded.
            var patient = appointment.Patient
                ?? await _dbContext.Patients.FirstOrDefaultAsync(p => p.PatientId == appointment.PatientId, ct);
            var deviceToken = patient?.DeviceToken;
            if (string.IsNullOrWhiteSpace(deviceToken))
            {
                _logger.LogInformation("Push skipped: no device token for patient {PatientId} ({Title})", appointment.PatientId, title);
                return;
            }

            try
            {
                await _pushSender.SendAsync(
                    deviceToken,
                    title,
                    body,
                    new Dictionary<string, string>
                    {
                        ["type"] = "appointment",
                        ["id"] = appointment.AppointmentId.ToString(),
                    },
                    ct);
            }
            catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
            {
                patient!.DeviceToken = null;
                await _dbContext.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Push notification failed for patient {PatientId}", appointment.PatientId);
            }
        }
    }
}
