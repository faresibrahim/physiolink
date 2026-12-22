using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Application.Interfaces;

namespace PhysioLink.Infrastructure.Data
{
    public class PhysioLinkDbContext : DbContext
    {
        // Resolved ONCE per request, at construction. The clinic-scoped query filter
        // references THIS field (rooted on the DbContext instance), so EF Core re-reads
        // it from the executing context on every query — even though the model is compiled
        // once at startup and cached app-wide. Capturing the clinic *service* as an
        // Expression.Constant instead froze one request's clinic scope into the cached
        // model, which leaked every clinic's data to every other clinic.
        private readonly Guid? _currentClinicId;

        // The therapist whose patients this context is limited to, or null for no limit
        // (owner, patients, background jobs). Same rule as above: the filters must read
        // this field, never a captured value.
        private readonly Guid? _therapistScope;

        // The unlocked profile, for IProfileAttributed records. Read once per request like
        // the two above; it is only used when saving, never in a query filter.
        private readonly Guid? _currentProfileId;

        // Cached FieldInfo for _currentClinicId, used to build a context-rooted member
        // access in the query filter (Expression.Field needs the non-public field).
        private static readonly FieldInfo CurrentClinicIdField =
            typeof(PhysioLinkDbContext).GetField(
                nameof(_currentClinicId), BindingFlags.NonPublic | BindingFlags.Instance)!;

        public PhysioLinkDbContext(DbContextOptions<PhysioLinkDbContext> options, ICurrentClinicService currentClinicService) : base(options)
        {
            _currentClinicId = currentClinicService.GetCurrentClinicId();
            _therapistScope = currentClinicService.GetTherapistScope();
            _currentProfileId = currentClinicService.GetCurrentProfileId();
        }

        public DbSet<ApplicationUser> Users => Set<ApplicationUser>();
        public DbSet<Patient> Patients => Set<Patient>();
        public DbSet<Appointment> Appointments => Set<Appointment>();
        public DbSet<Exercise> Exercises => Set<Exercise>();
        public DbSet<ExerciseAssignment> ExerciseAssignments => Set<ExerciseAssignment>();
        public DbSet<ExerciseCompletion> ExerciseCompletions => Set<ExerciseCompletion>();
        public DbSet<Clinic> Clinics => Set<Clinic>();
        public DbSet<Therapist> Therapists => Set<Therapist>();
        public DbSet<AppointmentSlot> AppointmentSlots => Set<AppointmentSlot>();
        public DbSet<PatientAttachment> PatientAttachments => Set<PatientAttachment>();
        public DbSet<ClinicalNote> ClinicalNotes => Set<ClinicalNote>();
        public DbSet<ClinicalNoteAddendum> ClinicalNoteAddenda => Set<ClinicalNoteAddendum>();
        public DbSet<TemplateFeedback> TemplateFeedback => Set<TemplateFeedback>();
        public DbSet<ClinicLogo> ClinicLogos => Set<ClinicLogo>();
        public DbSet<ClinicProfile> ClinicProfiles => Set<ClinicProfile>();
        public DbSet<ProfilePhoto> ProfilePhotos => Set<ProfilePhoto>();
        public DbSet<AuthSession> AuthSessions => Set<AuthSession>();
        public DbSet<PatientAssignmentHistory> PatientAssignmentHistory => Set<PatientAssignmentHistory>();
        public DbSet<AssistantUsage> AssistantUsage => Set<AssistantUsage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.ApplyConfigurationsFromAssembly(typeof(PhysioLinkDbContext).Assembly);
            var therapistFilters = BuildTherapistFilters().ToDictionary(f => f.Parameters[0].Type);
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                LambdaExpression? filter = null;
                if (typeof(ClinicScopedEntity).IsAssignableFrom(entityType.ClrType))
                    filter = BuildClinicScopedFilter(entityType.ClrType);
                else if (typeof(AuditableEntity).IsAssignableFrom(entityType.ClrType))
                    filter = BuildIsDeletedFilter(entityType.ClrType);

                if (therapistFilters.TryGetValue(entityType.ClrType, out var therapistFilter))
                    filter = filter == null ? therapistFilter : And(filter, therapistFilter);

                if (filter != null)
                    modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
            }
        }

        // What a therapist sees, on top of the clinic filter. Anything that belongs to a
        // patient follows the PATIENT's therapist, not the one on the record, so a moved
        // patient's history moves with them. With no scope the SQL still carries the
        // condition, switched off by a parameter, and Postgres plans the query without it.
        //
        // The patient is checked with Patients.Any, not the Patient navigation: that would
        // join Patients for everyone and hide a deleted patient's records from the owner.
        //
        // Therapist has no filter here: the names on old records are looked up in it.
        // TherapistScopingTests fails if an entity with a PatientId is missing.
        private List<LambdaExpression> BuildTherapistFilters()
        {
            static LambdaExpression For<T>(Expression<Func<T, bool>> filter) => filter;

            return
            [
                For<Patient>(p => _therapistScope == null || p.TherapistId == _therapistScope),
                For<Appointment>(a => _therapistScope == null
                    || Patients.Any(p => p.PatientId == a.PatientId && p.TherapistId == _therapistScope)),
                For<ClinicalNote>(n => _therapistScope == null
                    || Patients.Any(p => p.PatientId == n.PatientId && p.TherapistId == _therapistScope)),
                For<ClinicalNoteAddendum>(a => _therapistScope == null
                    || ClinicalNotes.Any(n => n.ClinicalNoteId == a.ClinicalNoteId
                        && Patients.Any(p => p.PatientId == n.PatientId && p.TherapistId == _therapistScope))),
                For<PatientAssignmentHistory>(h => _therapistScope == null
                    || Patients.Any(p => p.PatientId == h.PatientId && p.TherapistId == _therapistScope)),
                For<PatientAttachment>(a => _therapistScope == null
                    || Patients.Any(p => p.PatientId == a.PatientId && p.TherapistId == _therapistScope)),
                For<ExerciseAssignment>(a => _therapistScope == null
                    || Patients.Any(p => p.PatientId == a.PatientId && p.TherapistId == _therapistScope)),
                For<ExerciseCompletion>(c => _therapistScope == null
                    || Patients.Any(p => p.PatientId == c.PatientId && p.TherapistId == _therapistScope)),

                // Their own slots, and the slot under a live appointment of their patient: a
                // moved patient's booking stays in the old therapist's slot, and cancelling
                // it must free that slot. Being visible doesn't make a slot theirs, so
                // booking and the schedule check the owner as well.
                For<AppointmentSlot>(s => _therapistScope == null
                    || s.TherapistId == _therapistScope
                    || Appointments.Any(a => a.AppointmentSlotId == s.Id
                        && (a.Status == AppointmentStatus.Requested || a.Status == AppointmentStatus.Confirmed)
                        && Patients.Any(p => p.PatientId == a.PatientId && p.TherapistId == _therapistScope))),
            ];
        }

        private static LambdaExpression And(LambdaExpression first, LambdaExpression second)
        {
            var param = first.Parameters[0];
            var secondBody = new ReplaceParameterVisitor(second.Parameters[0], param).Visit(second.Body);
            return Expression.Lambda(Expression.AndAlso(first.Body, secondBody), param);
        }

        private sealed class ReplaceParameterVisitor(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
        {
            protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
        }

        private LambdaExpression BuildIsDeletedFilter(Type entityType)
        {
            var param = Expression.Parameter(entityType, "e");
            var isDeleted = Expression.Call(
                typeof(EF), nameof(EF.Property), new[] { typeof(bool) },
                param, Expression.Constant("IsDeleted"));
            var body = Expression.Equal(isDeleted, Expression.Constant(false));
            return Expression.Lambda(body, param);
        }

        private LambdaExpression BuildClinicScopedFilter(Type entityType)
        {
            var param = Expression.Parameter(entityType, "e");
            var isDeleted = Expression.Call(
                typeof(EF), nameof(EF.Property), new[] { typeof(bool) },
                param, Expression.Constant("IsDeleted"));
            var clinicId = Expression.Call(
                typeof(EF), nameof(EF.Property), new[] { typeof(Guid?) },
                param, Expression.Constant("ClinicId"));
            // Root the current clinic id on THIS context instance. This produces the same
            // expression shape as a `e => EF.Property<Guid?>(e,"ClinicId") == _currentClinicId`
            // lambda would, which EF Core re-parameterizes against the executing context on
            // every query. Never capture the clinic id (or its service) as an Expression.Constant
            // here — the model is cached at startup and a constant would pin one clinic forever.
            var currentClinicId = Expression.Field(Expression.Constant(this), CurrentClinicIdField);
            var body = Expression.AndAlso(
                Expression.Equal(isDeleted, Expression.Constant(false)),
                Expression.Equal(clinicId, currentClinicId));
            return Expression.Lambda(body, param);
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var now = DateTime.UtcNow;

            // Who made it: the unlocked profile, from the token. Patients, background jobs
            // and the support endpoint have none, so they leave the columns as they were.
            var profileId = _currentProfileId;
            if (profileId != null)
            {
                foreach (var entry in ChangeTracker.Entries<IProfileAttributed>())
                {
                    if (entry.State == EntityState.Added)
                    {
                        entry.Property(nameof(IProfileAttributed.CreatedByProfileId)).CurrentValue = profileId;
                        entry.Property(nameof(IProfileAttributed.UpdatedByProfileId)).CurrentValue = profileId;
                    }
                    else if (entry.State == EntityState.Modified)
                    {
                        entry.Property(nameof(IProfileAttributed.UpdatedByProfileId)).CurrentValue = profileId;
                    }
                }
            }

            foreach (var entry in ChangeTracker.Entries<AuditableEntity>())
            {
                if (entry.State == EntityState.Added)
                {
                    entry.Entity.CreatedAt = now;
                    entry.Entity.UpdatedAt = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entry.Entity.UpdatedAt = now;
                }
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }
}
