using FirebaseAdmin.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PhysioLink.Application.Common;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // Separate from ReminderDispatcher, the daily reminder patients turn on for
    // themselves: each has its own date, so neither uses up the other's turn.
    public class TherapistReminderService : ITherapistReminderService
    {
        // Opens the Exercises tab in every released version of the app.
        internal const string PushType = "exercise";

        private readonly PhysioLinkDbContext _dbContext;
        private readonly IPushNotificationSender _pushSender;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<TherapistReminderService> _logger;

        public TherapistReminderService(
            PhysioLinkDbContext dbContext,
            IPushNotificationSender pushSender,
            TimeProvider timeProvider,
            ILogger<TherapistReminderService> logger)
        {
            _dbContext = dbContext;
            _pushSender = pushSender;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public async Task<TherapistReminderResult> SendAsync(Guid patientId)
        {
            var today = DateOnly.FromDateTime(ClinicTime.ToLocal(_timeProvider.GetUtcNow().UtcDateTime));

            // The clinic and therapist query filters apply: anyone else's patient is not found.
            var patient = await _dbContext.Patients.AsNoTracking()
                .Where(p => p.PatientId == patientId)
                .Select(p => new { p.IsActive, p.DeviceToken, p.TherapistReminderSentOn })
                .FirstOrDefaultAsync();

            if (patient == null) return TherapistReminderResult.PatientNotFound;
            if (!patient.IsActive) return TherapistReminderResult.PatientInactive;
            if (patient.TherapistReminderSentOn == today) return TherapistReminderResult.AlreadySentToday;

            var hasExercises = await _dbContext.ExerciseAssignments
                .AnyAsync(a => a.PatientId == patientId && a.Status == AssignmentStatus.Active);
            if (!hasExercises) return TherapistReminderResult.NoActiveExercises;

            if (string.IsNullOrWhiteSpace(patient.DeviceToken)) return TherapistReminderResult.NoDevice;

            // Take today's turn before sending, in one conditional UPDATE, so of two clicks
            // at the same moment only one sends.
            var claimed = await _dbContext.Patients
                .Where(p => p.PatientId == patientId
                            && (p.TherapistReminderSentOn == null || p.TherapistReminderSentOn != today))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.TherapistReminderSentOn, today));
            if (claimed == 0) return TherapistReminderResult.AlreadySentToday;

            var message = ReminderMessages.FromTherapist;
            try
            {
                await _pushSender.SendAsync(
                    patient.DeviceToken,
                    message.Title,
                    message.Body,
                    new Dictionary<string, string> { ["type"] = PushType });
                return TherapistReminderResult.Sent;
            }
            catch (FirebaseMessagingException ex) when (ex.MessagingErrorCode == MessagingErrorCode.Unregistered)
            {
                await ReleaseAsync(patientId, today);
                // Only the token this was sent to: the patient may have just registered a new one.
                await _dbContext.Patients
                    .Where(p => p.PatientId == patientId && p.DeviceToken == patient.DeviceToken)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.DeviceToken, (string?)null));
                return TherapistReminderResult.NoDevice;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Therapist reminder push failed for patient {PatientId}", patientId);
                await ReleaseAsync(patientId, today);
                return TherapistReminderResult.SendFailed;
            }
        }

        // Nothing reached the patient, so the therapist can try again today.
        private Task ReleaseAsync(Guid patientId, DateOnly today) =>
            _dbContext.Patients
                .Where(p => p.PatientId == patientId && p.TherapistReminderSentOn == today)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.TherapistReminderSentOn, (DateOnly?)null));
    }
}
