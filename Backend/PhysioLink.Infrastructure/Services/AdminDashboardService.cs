using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    public class AdminDashboardService : IAdminDashboardService
    {
        private readonly PhysioLinkDbContext _dbContext;
        private readonly IMemoryCache _cache;
        private readonly ICurrentClinicService _currentClinic;

        // Dashboard stats shift as appointments/patients/assignments change all over
        // the app, so there is no single write to hang eviction on — a short TTL is
        // the right tool. 30s of staleness is invisible on an aggregate dashboard.
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

        public AdminDashboardService(
            PhysioLinkDbContext dbContext,
            IMemoryCache cache,
            ICurrentClinicService currentClinic)
        {
            _dbContext = dbContext;
            _cache = cache;
            _currentClinic = currentClinic;
        }

        public async Task<DashboardDto> GetAsync()
        {
            // Key MUST include the clinic and the profile: the counts below are limited to
            // both, so a shared key would serve one's totals to another (a leak).
            var cacheKey = $"dashboard:{_currentClinic.GetCurrentClinicId()}:{_currentClinic.GetCurrentProfileId()}";

            return await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheTtl;
                return await BuildDashboardAsync();
            })
            ?? await BuildDashboardAsync();
        }

        private async Task<DashboardDto> BuildDashboardAsync()
        {
            // The clinic's calendar day, as UTC instants.
            var todayStart = ClinicTime.TodayStartUtc;
            var todayEnd = ClinicTime.ToUtc(ClinicTime.Today.AddDays(1));

            // Sequential awaits — EF Core DbContext does not support concurrent operations
            var patientCount = await _dbContext.Patients
                .CountAsync(p => p.IsActive);

            var therapistCount = await _dbContext.Therapists
                .CountAsync(t => t.IsActive);

            // ExerciseAssignment has no ClinicId — scope to clinic via Patient subquery
            // Global filter on Patients handles clinic scoping automatically
            var activeAssignmentCount = await _dbContext.ExerciseAssignments
                .CountAsync(ea => ea.Status == AssignmentStatus.Active
                    && _dbContext.Patients.Any(p => p.PatientId == ea.PatientId));

            // Appointment is ClinicScopedEntity — global filter handles clinic scoping.
            // Only Confirmed appointments count — a pending request or a rejected/
            // cancelled/expired one isn't actually happening today.
            var appointmentsToday = await _dbContext.Appointments
                .CountAsync(a => a.AppointmentTime >= todayStart && a.AppointmentTime < todayEnd
                    && a.Status == AppointmentStatus.Confirmed);

            return new DashboardDto
            {
                PatientCount = patientCount,
                TherapistCount = therapistCount,
                ActiveAssignmentCount = activeAssignmentCount,
                AppointmentsToday = appointmentsToday
            };
        }

        public async Task<DashboardInsightsDto> GetInsightsAsync()
        {
            // Clinic and profile in the key for the same reason as GetAsync.
            var cacheKey = $"dashboard-insights:{_currentClinic.GetCurrentClinicId()}:{_currentClinic.GetCurrentProfileId()}";

            return await _cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = CacheTtl;
                return await BuildInsightsAsync();
            })
            ?? await BuildInsightsAsync();
        }

        private async Task<DashboardInsightsDto> BuildInsightsAsync()
        {
            var today = DateOnly.FromDateTime(ClinicTime.Today);
            var activityStart = today.AddDays(-13);
            var last7Start = today.AddDays(-6);

            // ExerciseCompletion has no ClinicId and no query filter: every read goes
            // through Patients, whose global filter keeps it inside this clinic.
            var completions = _dbContext.ExerciseCompletions.AsNoTracking()
                .Where(c => c.Day <= today
                    && _dbContext.Patients.Any(p => p.PatientId == c.PatientId));

            var loggedPerDay = await completions
                .Where(c => c.Day >= activityStart)
                .GroupBy(c => c.Day)
                .Select(g => new { Day = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Day, x => x.Count);

            var averageEffort = await completions
                .Where(c => c.Day >= last7Start)
                .AverageAsync(c => (double?)c.Rating);

            var patientsWithExercises = _dbContext.Patients
                .Where(p => p.IsActive && _dbContext.ExerciseAssignments
                    .Any(ea => ea.PatientId == p.PatientId && ea.Status == AssignmentStatus.Active));
            var patientsWithExercisesCount = await patientsWithExercises.CountAsync();
            var patientsExercisingCount = await patientsWithExercises
                .CountAsync(p => _dbContext.ExerciseCompletions
                    .Any(c => c.PatientId == p.PatientId && c.Day >= last7Start && c.Day <= today));

            var now = DateTime.UtcNow;
            var weekStart = ClinicTime.TodayStartUtc;
            var weekEnd = ClinicTime.ToUtc(ClinicTime.Today.AddDays(7));

            var booked = await _dbContext.Appointments.AsNoTracking()
                .Where(a => a.AppointmentTime >= weekStart && a.AppointmentTime < weekEnd
                    && (a.Status == AppointmentStatus.Confirmed || a.Status == AppointmentStatus.Completed))
                .Select(a => new { a.TherapistId, Time = a.AppointmentTime })
                .ToListAsync();

            var open = await _dbContext.AppointmentSlots.AsNoTracking()
                .Where(s => s.ScheduledAt >= now && s.ScheduledAt < weekEnd
                    && s.Status == SlotStatus.Available
                    && _dbContext.Therapists.Any(t => t.TherapistId == s.TherapistId && t.IsActive))
                .Select(s => new { s.TherapistId, Time = s.ScheduledAt })
                .ToListAsync();

            var therapists = await _dbContext.Therapists.AsNoTracking()
                .Where(t => t.IsActive)
                .OrderBy(t => t.FirstName).ThenBy(t => t.LastName)
                .Select(t => new DashboardTherapistDto
                {
                    TherapistId = t.TherapistId,
                    FirstName = t.FirstName,
                    LastName = t.LastName,
                    Speciality = t.Speciality,
                    PatientCount = _dbContext.Patients
                        .Count(p => p.TherapistId == t.TherapistId && p.IsActive)
                })
                .ToListAsync();

            foreach (var therapist in therapists)
            {
                therapist.Booked = booked.Count(b => b.TherapistId == therapist.TherapistId);
                therapist.Open = open.Count(s => s.TherapistId == therapist.TherapistId);
            }

            var bookedPerDay = booked.ToLookup(b => ClinicDay(b.Time));
            var openPerDay = open.ToLookup(s => ClinicDay(s.Time));

            return new DashboardInsightsDto
            {
                Activity = Enumerable.Range(0, 14)
                    .Select(activityStart.AddDays)
                    .Select(day => new DashboardActivityDayDto
                    {
                        Day = day,
                        ExercisesLogged = loggedPerDay.GetValueOrDefault(day)
                    })
                    .ToList(),
                PatientsWithExercises = patientsWithExercisesCount,
                PatientsExercising = patientsExercisingCount,
                AverageEffort = averageEffort,
                Week = Enumerable.Range(0, 7)
                    .Select(today.AddDays)
                    .Select(day => new DashboardWeekDayDto
                    {
                        Day = day,
                        Booked = bookedPerDay[day].Count(),
                        Open = openPerDay[day].Count()
                    })
                    .ToList(),
                Therapists = therapists
            };
        }

        private const int ActivityFeedLength = 10;

        // Not cached: the feed is polled so that a log made in the app shows up
        // within seconds. Limited to 14 days to keep the two reads small.
        public async Task<List<DashboardActivityItemDto>> GetActivityAsync()
        {
            var sinceUtc = ClinicTime.ToUtc(ClinicTime.Today.AddDays(-13));
            var sinceDay = DateOnly.FromDateTime(ClinicTime.Today).AddDays(-13);

            // The join to Patients is the clinic scope (see BuildInsightsAsync). Not
            // filtered on IsActive: a deactivated patient's log still happened.
            var exercises = await (
                from c in _dbContext.ExerciseCompletions.AsNoTracking()
                join p in _dbContext.Patients on c.PatientId equals p.PatientId
                where c.Day >= sinceDay
                orderby c.CompletedAt descending
                select new DashboardActivityItemDto
                {
                    Type = "Exercise",
                    PatientId = p.PatientId,
                    PatientName = p.FirstName + " " + p.LastName,
                    ExerciseName = c.ExerciseAssignment!.Exercise.Name,
                    Rating = c.Rating,
                    OccurredAt = c.CompletedAt
                })
                .Take(ActivityFeedLength)
                .ToListAsync();

            // Open requests (made at CreatedAt) and sessions patients cancelled (at
            // UpdatedAt). Cancelling a session also cancels its pending move; only the
            // session itself is listed.
            var appointments = await (
                from a in _dbContext.Appointments.AsNoTracking()
                join p in _dbContext.Patients on a.PatientId equals p.PatientId
                let occurredAt = a.Status == AppointmentStatus.Requested ? a.CreatedAt : a.UpdatedAt
                where occurredAt >= sinceUtc
                    && (a.Status == AppointmentStatus.Requested
                        || (a.Status == AppointmentStatus.CancelledByPatient
                            && !_dbContext.Appointments.Any(o =>
                                o.AppointmentId == a.RescheduleOfAppointmentId
                                && o.Status == AppointmentStatus.CancelledByPatient)))
                orderby occurredAt descending
                select new DashboardActivityItemDto
                {
                    Type = a.Status == AppointmentStatus.CancelledByPatient ? "Cancellation"
                        : a.RescheduleOfAppointmentId != null ? "Reschedule"
                        : "Request",
                    PatientId = p.PatientId,
                    PatientName = p.FirstName + " " + p.LastName,
                    AppointmentTime = a.AppointmentTime,
                    OccurredAt = occurredAt
                })
                .Take(ActivityFeedLength)
                .ToListAsync();

            return exercises.Concat(appointments)
                .OrderByDescending(x => x.OccurredAt)
                .Take(ActivityFeedLength)
                .ToList();
        }

        private static DateOnly ClinicDay(DateTime utc) => DateOnly.FromDateTime(ClinicTime.ToLocal(utc));
    }
}
