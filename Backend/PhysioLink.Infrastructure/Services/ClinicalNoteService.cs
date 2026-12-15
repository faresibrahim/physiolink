using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.DTOs;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Domain.Exceptions;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Infrastructure.Services
{
    // Clinical notes lifecycle: create (optionally from a previous note), list, read,
    // save and delete drafts, sign, and add addenda to signed notes.
    //
    // Tenancy: every id from a request (patient, appointment, note) is looked up through
    // the query filters, so another clinic's records read as not found, and so do those of
    // another therapist's patients. Never use IgnoreQueryFilters here.
    //
    // The writer is always the signed-in therapist. The filters show a therapist only
    // their current patients' notes, so whoever can load a note to write on it is the
    // patient's current therapist, even while an earlier author still works here. Signed
    // notes keep their author.
    //
    // Sensitive health data: log ids only, never content.
    public class ClinicalNoteService : IClinicalNoteService
    {
        public const int MaxPageSize = 100;

        private const string AppointmentUniqueIndex = "IX_ClinicalNotes_AppointmentId";

        private readonly PhysioLinkDbContext _db;
        private readonly ICurrentClinicService _currentClinic;
        private readonly IClinicalNoteTemplateRegistry _templates;
        private readonly ILogger<ClinicalNoteService> _logger;

        public ClinicalNoteService(
            PhysioLinkDbContext db,
            ICurrentClinicService currentClinic,
            IClinicalNoteTemplateRegistry templates,
            ILogger<ClinicalNoteService> logger)
        {
            _db = db;
            _currentClinic = currentClinic;
            _templates = templates;
            _logger = logger;
        }

        public async Task<ClinicLetterheadDto?> GetLetterheadAsync(CancellationToken ct = default)
        {
            if (_currentClinic.GetCurrentClinicId() is not { } clinicId)
                return null;

            var letterhead = await _db.Clinics
                .AsNoTracking()
                .Where(c => c.ClinicId == clinicId)
                .Select(c => new ClinicLetterheadDto { Name = c.Name, Address = c.Address, PhoneNumber = c.PhoneNumber, Email = c.Email })
                .FirstOrDefaultAsync(ct);
            if (letterhead == null) return null;

            // ClinicLogo is clinic-scoped: the query filter limits this to the current clinic.
            letterhead.HasLogo = await _db.ClinicLogos.AnyAsync(ct);
            return letterhead;
        }

        public async Task<PagedResult<ClinicalNoteSummaryDto>?> GetForPatientAsync(
            Guid patientId, ClinicalNoteType? type, ClinicalNoteStatus? status, int page, int pageSize,
            CancellationToken ct = default)
        {
            if (!await PatientExistsAsync(patientId, ct)) return null;

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var query = _db.ClinicalNotes.AsNoTracking().Where(n => n.PatientId == patientId);
            if (type is { } t) query = query.Where(n => n.NoteType == t);
            if (status is { } s) query = query.Where(n => n.Status == s);

            var total = await query.CountAsync(ct);

            // Projected without Content: a list never loads note bodies.
            var items = await query
                .OrderByDescending(n => n.VisitDate)
                .ThenByDescending(n => n.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(ToSummary)
                .ToListAsync(ct);

            return new PagedResult<ClinicalNoteSummaryDto>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalRecordCount = total,
                TotalPages = (int)Math.Ceiling((double)total / pageSize)
            };
        }

        public async Task<ClinicalNoteResult<ClinicalNoteDto>> CreateAsync(
            Guid patientId, CreateClinicalNoteDto request, CancellationToken ct = default)
        {
            var clinicId = _currentClinic.GetCurrentClinicId()
                ?? throw new InvalidOperationException("No clinic in context.");

            if (!await PatientExistsAsync(patientId, ct) || await FindWriterAsync(ct) is not { } writer)
                return ClinicalNoteResult<ClinicalNoteDto>.NotFound();

            if (request.AppointmentId is { } appointmentId)
            {
                var appointmentPatientId = await _db.Appointments
                    .AsNoTracking()
                    .Where(a => a.AppointmentId == appointmentId)
                    .Select(a => (Guid?)a.PatientId)
                    .FirstOrDefaultAsync(ct);

                if (appointmentPatientId == null)
                    return ClinicalNoteResult<ClinicalNoteDto>.NotFound();
                if (appointmentPatientId != patientId)
                    return ClinicalNoteResult<ClinicalNoteDto>.Invalid("appointmentId", "This appointment belongs to a different patient.");

                var existingNoteId = await FindNoteForAppointmentAsync(appointmentId, ct);
                if (existingNoteId is { } existing)
                    return ClinicalNoteResult<ClinicalNoteDto>.DuplicateForAppointment(existing);
            }

            var noteType = request.NoteType!.Value;
            var template = _templates.GetLatestForNoteType(noteType);
            if (template == null)
                return ClinicalNoteResult<ClinicalNoteDto>.Invalid("noteType", "There is no form for this note type.");

            string? content = null;
            int? painScore = null;
            if (request.CopyFromNoteId is { } sourceId)
            {
                var source = await _db.ClinicalNotes
                    .AsNoTracking()
                    .Where(n => n.ClinicalNoteId == sourceId)
                    .Select(n => new { n.PatientId, n.Status, n.TemplateKey, n.TemplateVersion, n.Content })
                    .FirstOrDefaultAsync(ct);

                if (source == null)
                    return ClinicalNoteResult<ClinicalNoteDto>.NotFound();
                if (source.PatientId != patientId)
                    return ClinicalNoteResult<ClinicalNoteDto>.Invalid("copyFromNoteId", "This note belongs to a different patient.");
                if (source.Status != ClinicalNoteStatus.Signed)
                    return ClinicalNoteResult<ClinicalNoteDto>.Invalid("copyFromNoteId", "Only a signed note can be used as a starting point.");

                var sourceTemplate = RequireTemplate(source.TemplateKey, source.TemplateVersion, sourceId);
                using var sourceContent = JsonDocument.Parse(source.Content);
                content = ClinicalNoteCopyForward.BuildContent(sourceTemplate, sourceContent.RootElement, template);

                using var copied = JsonDocument.Parse(content);
                painScore = ClinicalNoteContentValidator.ExtractPromoted(template, copied.RootElement).PainScore;
            }

            var note = new ClinicalNote(
                patientId,
                writer.Id,
                writer.Name,
                request.AppointmentId,
                noteType,
                template.Key,
                template.Version,
                request.VisitDate!.Value,
                content,
                painScore)
            {
                ClinicId = clinicId
            };

            _db.ClinicalNotes.Add(note);
            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (request.AppointmentId is { } apptId && IsUniqueViolation(ex, AppointmentUniqueIndex))
            {
                // Two creates for one appointment raced; the other one won.
                _db.Entry(note).State = EntityState.Detached;
                var winner = await FindNoteForAppointmentAsync(apptId, ct);
                if (winner is { } winnerId)
                    return ClinicalNoteResult<ClinicalNoteDto>.DuplicateForAppointment(winnerId);
                throw;
            }

            _logger.LogInformation("Clinical note {ClinicalNoteId} created in clinic {ClinicId} (copied from {SourceNoteId})",
                note.ClinicalNoteId, clinicId, request.CopyFromNoteId);

            return ClinicalNoteResult<ClinicalNoteDto>.Ok(ToDto(note, writer));
        }

        public async Task<ClinicalNoteDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
        {
            var note = await _db.ClinicalNotes
                .AsNoTracking()
                .Include(n => n.Addenda)
                .FirstOrDefaultAsync(n => n.ClinicalNoteId == id, ct);
            if (note == null) return null;

            return ToDto(note, await FindPatientsTherapistAsync(note.PatientId, ct));
        }

        public async Task<ClinicalNoteResult<SaveClinicalNoteDraftResultDto>> SaveDraftAsync(
            Guid id, SaveClinicalNoteDraftDto request, CancellationToken ct = default)
        {
            var note = await _db.ClinicalNotes.FirstOrDefaultAsync(n => n.ClinicalNoteId == id, ct);
            if (note == null || await FindWriterAsync(ct) is not { } writer)
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.NotFound();
            if (note.IsSigned)
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Locked();
            if (request.Version != note.Version)
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Stale();

            // Always the note's own template version, never the latest.
            var template = RequireTemplate(note.TemplateKey, note.TemplateVersion, note.ClinicalNoteId);

            var errors = ClinicalNoteContentValidator.Validate(template, request.Content, forSigning: false);
            if (errors.Count > 0)
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Invalid(errors);

            // An earlier therapist's draft becomes the writer's with the first save.
            var handedOver = writer.Id != note.TherapistId;

            var promoted = ClinicalNoteContentValidator.ExtractPromoted(template, request.Content);
            var content = await WithServerFieldsAsync(note, template, request.Content.GetRawText(), ct);

            try
            {
                note.UpdateDraft(writer.Id, writer.Name, request.VisitDate!.Value, content, promoted.PainScore);
            }
            catch (ClinicalNoteStateException)
            {
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Locked();
            }

            // The UPDATE only applies if xmin still equals the version the client saw.
            _db.Entry(note).Property(n => n.Version).OriginalValue = request.Version!.Value;

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Stale();
            }

            if (handedOver)
                _logger.LogInformation("Clinical note {ClinicalNoteId} handed over to therapist {TherapistId} in clinic {ClinicId}",
                    note.ClinicalNoteId, writer.Id, note.ClinicId);
            else
                _logger.LogDebug("Clinical note {ClinicalNoteId} saved in clinic {ClinicId}",
                    note.ClinicalNoteId, note.ClinicId);

            return ClinicalNoteResult<SaveClinicalNoteDraftResultDto>.Ok(new SaveClinicalNoteDraftResultDto
            {
                Version = note.Version,
                PainScore = note.PainScore,
                UpdatedAt = note.UpdatedAt
            });
        }

        // The fields the server writes itself. Today that is "home_exercises": the patient's
        // active assigned exercises, each marked new when it was assigned after the last
        // signed note of this type. Whatever the request sent for such a field is dropped.
        // The note's patient was already found through the clinic- and therapist-scoped
        // query, so the assignments are read for that patient only.
        private async Task<string> WithServerFieldsAsync(
            ClinicalNote note, TemplateDefinition template, string contentJson, CancellationToken ct)
        {
            var field = template.AllFields().Select(e => e.Field).FirstOrDefault(f => f.Type == FieldTypes.HomeExercises);
            if (field == null) return contentJson;

            var root = JsonNode.Parse(contentJson) as JsonObject ?? new JsonObject();
            root.Remove(field.Key);

            var lastSignedAt = await _db.ClinicalNotes
                .AsNoTracking()
                .Where(n => n.PatientId == note.PatientId && n.NoteType == note.NoteType &&
                            n.Status == ClinicalNoteStatus.Signed && n.ClinicalNoteId != note.ClinicalNoteId)
                .MaxAsync(n => n.SignedAtUtc, ct);

            var assigned = await _db.ExerciseAssignments
                .AsNoTracking()
                .Where(a => a.PatientId == note.PatientId && !a.IsDeleted && a.Status == AssignmentStatus.Active)
                .OrderBy(a => a.AssignedAt)
                .Take(FieldLimits.TableMaxRows)
                .Select(a => new
                {
                    a.Exercise.Name, a.Sets, a.Reps, a.DurationMinutes,
                    a.FrequencyPerWeek, a.FrequencyPerDay, a.AssignedAt
                })
                .ToListAsync(ct);

            if (assigned.Count > 0)
            {
                var rows = new JsonArray();
                foreach (var a in assigned)
                {
                    rows.Add(new JsonObject
                    {
                        ["exercise"] = a.Name,
                        ["sets"] = a.Sets,
                        ["reps"] = a.Reps,
                        ["minutes"] = a.DurationMinutes,
                        ["per_week"] = a.FrequencyPerWeek,
                        ["per_day"] = a.FrequencyPerDay,
                        ["is_new"] = lastSignedAt == null || a.AssignedAt > lastSignedAt
                    });
                }
                root[field.Key] = rows;
            }

            return root.ToJsonString();
        }

        public async Task<ClinicalNoteResult<bool>> DeleteDraftAsync(Guid id, uint version, CancellationToken ct = default)
        {
            var note = await _db.ClinicalNotes.FirstOrDefaultAsync(n => n.ClinicalNoteId == id, ct);
            if (note == null || await FindWriterAsync(ct) is null)
                return ClinicalNoteResult<bool>.NotFound();
            if (note.IsSigned)
                return ClinicalNoteResult<bool>.Locked();

            // Only delete what the client saw: a save from another tab since then wins.
            if (version != note.Version)
                return ClinicalNoteResult<bool>.Stale();

            try
            {
                note.DeleteDraft();
                _db.Entry(note).Property(n => n.Version).OriginalValue = version;
                await _db.SaveChangesAsync(ct);
            }
            catch (ClinicalNoteStateException)
            {
                return ClinicalNoteResult<bool>.Locked();
            }
            catch (DbUpdateConcurrencyException)
            {
                // Signed or saved by someone else between our read and the delete.
                return ClinicalNoteResult<bool>.Stale();
            }

            _logger.LogInformation("Clinical note {ClinicalNoteId} draft deleted in clinic {ClinicId}",
                note.ClinicalNoteId, note.ClinicId);

            return ClinicalNoteResult<bool>.Ok(true);
        }

        public async Task<ClinicalNoteResult<ClinicalNoteDto>> SignAsync(
            Guid id, SignClinicalNoteDto request, CancellationToken ct = default)
        {
            var note = await _db.ClinicalNotes.FirstOrDefaultAsync(n => n.ClinicalNoteId == id, ct);
            if (note == null || await FindWriterAsync(ct) is not { } writer)
                return ClinicalNoteResult<ClinicalNoteDto>.NotFound();
            if (note.IsSigned)
                return ClinicalNoteResult<ClinicalNoteDto>.Locked();
            if (request.Version != note.Version)
                return ClinicalNoteResult<ClinicalNoteDto>.Stale();

            // The stored content, checked with the sign-time rules of the note's own
            // template version (required fields included).
            var template = RequireTemplate(note.TemplateKey, note.TemplateVersion, note.ClinicalNoteId);
            using (var content = JsonDocument.Parse(note.Content))
            {
                var errors = ClinicalNoteContentValidator.Validate(template, content.RootElement, forSigning: true);
                if (errors.Count > 0)
                    return ClinicalNoteResult<ClinicalNoteDto>.Invalid(errors);
            }

            // What the server fills in (home exercises) is taken again at signing, so the
            // signed note records the program as it stood then.
            var stamped = await WithServerFieldsAsync(note, template, note.Content, ct);

            try
            {
                // Taken over: the note becomes the writer's, like a save would.
                if (writer.Id != note.TherapistId || stamped != note.Content)
                    note.UpdateDraft(writer.Id, writer.Name, note.VisitDate, stamped, note.PainScore);
                note.Sign(writer.Id, writer.Name, DateTime.UtcNow);
            }
            catch (ClinicalNoteStateException)
            {
                return ClinicalNoteResult<ClinicalNoteDto>.Locked();
            }

            // Only sign what the client saw: a save from another tab in between wins.
            _db.Entry(note).Property(n => n.Version).OriginalValue = request.Version!.Value;

            try
            {
                await _db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ClinicalNoteResult<ClinicalNoteDto>.Stale();
            }

            _logger.LogInformation("Clinical note {ClinicalNoteId} signed by therapist {TherapistId} in clinic {ClinicId}",
                note.ClinicalNoteId, writer.Id, note.ClinicId);

            return ClinicalNoteResult<ClinicalNoteDto>.Ok(ToDto(note, writer));
        }

        public async Task<ClinicalNoteResult<ClinicalNoteAddendumDto>> AddAddendumAsync(
            Guid id, AddClinicalNoteAddendumDto request, CancellationToken ct = default)
        {
            var note = await _db.ClinicalNotes.FirstOrDefaultAsync(n => n.ClinicalNoteId == id, ct);
            if (note == null || await FindWriterAsync(ct) is not { } writer)
                return ClinicalNoteResult<ClinicalNoteAddendumDto>.NotFound();
            if (!note.IsSigned)
                return ClinicalNoteResult<ClinicalNoteAddendumDto>.NotSigned();

            var text = request.Text?.Trim() ?? string.Empty;
            if (text.Length == 0)
                return ClinicalNoteResult<ClinicalNoteAddendumDto>.Invalid("text", "Addendum text is required.");
            if (text.Length > ClinicalNoteAddendum.MaxTextLength)
                return ClinicalNoteResult<ClinicalNoteAddendumDto>.Invalid("text",
                    $"Addendum text must be at most {ClinicalNoteAddendum.MaxTextLength} characters.");

            ClinicalNoteAddendum addendum;
            try
            {
                addendum = note.AddAddendum(writer.Id, writer.Name, text);
            }
            catch (ClinicalNoteStateException)
            {
                return ClinicalNoteResult<ClinicalNoteAddendumDto>.NotSigned();
            }

            // Added explicitly: the note row itself doesn't change.
            _db.ClinicalNoteAddenda.Add(addendum);
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation("Addendum {ClinicalNoteAddendumId} added to clinical note {ClinicalNoteId} in clinic {ClinicId}",
                addendum.ClinicalNoteAddendumId, note.ClinicalNoteId, note.ClinicId);

            return ClinicalNoteResult<ClinicalNoteAddendumDto>.Ok(ToAddendumDto(addendum));
        }

        public async Task<ClinicalNoteResult<ClinicalNoteSummaryDto?>> GetLatestSignedAsync(
            Guid patientId, ClinicalNoteType? type, CancellationToken ct = default)
        {
            if (!await PatientExistsAsync(patientId, ct))
                return ClinicalNoteResult<ClinicalNoteSummaryDto?>.NotFound();

            var query = _db.ClinicalNotes.AsNoTracking()
                .Where(n => n.PatientId == patientId && n.Status == ClinicalNoteStatus.Signed);
            if (type is { } t) query = query.Where(n => n.NoteType == t);

            var latest = await query
                .OrderByDescending(n => n.VisitDate)
                .ThenByDescending(n => n.SignedAtUtc)
                .Select(ToSummary)
                .FirstOrDefaultAsync(ct);

            return ClinicalNoteResult<ClinicalNoteSummaryDto?>.Ok(latest);
        }

        // ── helpers ──────────────────────────────────────────────────────────

        // A list row, without Content.
        private static readonly System.Linq.Expressions.Expression<Func<ClinicalNote, ClinicalNoteSummaryDto>> ToSummary =
            n => new ClinicalNoteSummaryDto
            {
                ClinicalNoteId = n.ClinicalNoteId,
                NoteType = n.NoteType,
                VisitDate = n.VisitDate,
                TherapistId = n.TherapistId,
                TherapistName = n.TherapistName,
                Status = n.Status,
                PainScore = n.PainScore,
                SignedAtUtc = n.SignedAtUtc,
                AddendaCount = n.Addenda.Count(),
                AppointmentId = n.AppointmentId
            };

        private TemplateDefinition RequireTemplate(string key, int version, Guid noteId) =>
            _templates.Get(key, version)
                ?? throw new InvalidOperationException(
                    $"Clinical note {noteId} uses template {key} v{version}, which is not registered.");

        private sealed record NoteWriter(Guid Id, string Name);

        // The signed-in therapist. On leave (IsActive = false) they can still write. Null
        // when they were removed while their token still runs.
        //
        // The controller lets only therapists write, so no therapist at all is a bug.
        private Task<NoteWriter?> FindWriterAsync(CancellationToken ct) =>
            FindTherapistAsync(
                _currentClinic.GetCurrentTherapistId()
                    ?? throw new InvalidOperationException("Only a therapist can write a clinical note."),
                ct);

        // Who can write on this patient's notes now, shown next to the note. Null when the
        // patient has no therapist.
        private async Task<NoteWriter?> FindPatientsTherapistAsync(Guid patientId, CancellationToken ct)
        {
            var therapistId = await _db.Patients
                .AsNoTracking()
                .Where(p => p.PatientId == patientId)
                .Select(p => p.TherapistId)
                .FirstOrDefaultAsync(ct);

            return therapistId is { } id ? await FindTherapistAsync(id, ct) : null;
        }

        private Task<bool> PatientExistsAsync(Guid patientId, CancellationToken ct) =>
            _db.Patients.AsNoTracking().AnyAsync(p => p.PatientId == patientId, ct);

        private async Task<NoteWriter?> FindTherapistAsync(Guid therapistId, CancellationToken ct)
        {
            var therapist = await _db.Therapists
                .AsNoTracking()
                .Where(t => t.TherapistId == therapistId)
                .Select(t => new { t.FirstName, t.LastName })
                .FirstOrDefaultAsync(ct);

            return therapist == null
                ? null
                : new NoteWriter(therapistId, $"{therapist.FirstName} {therapist.LastName}".Trim());
        }

        private Task<Guid?> FindNoteForAppointmentAsync(Guid appointmentId, CancellationToken ct) =>
            _db.ClinicalNotes
                .AsNoTracking()
                .Where(n => n.AppointmentId == appointmentId)
                .Select(n => (Guid?)n.ClinicalNoteId)
                .FirstOrDefaultAsync(ct);

        private static bool IsUniqueViolation(DbUpdateException ex, string indexName) =>
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg &&
            pg.ConstraintName == indexName;

        private static ClinicalNoteDto ToDto(ClinicalNote note, NoteWriter? patientsTherapist)
        {
            using var content = JsonDocument.Parse(note.Content);

            return new ClinicalNoteDto
            {
                ClinicalNoteId = note.ClinicalNoteId,
                PatientId = note.PatientId,
                TherapistId = note.TherapistId,
                TherapistName = note.TherapistName,
                AppointmentId = note.AppointmentId,
                NoteType = note.NoteType,
                TemplateKey = note.TemplateKey,
                TemplateVersion = note.TemplateVersion,
                VisitDate = note.VisitDate,
                Status = note.Status,
                Content = content.RootElement.Clone(),
                PainScore = note.PainScore,
                SignedAtUtc = note.SignedAtUtc,
                SignedByTherapistId = note.SignedByTherapistId,
                SignedByTherapistName = note.SignedByTherapistName,
                CreatedAt = note.CreatedAt,
                UpdatedAt = note.UpdatedAt,
                Version = note.Version,
                ActingTherapistId = patientsTherapist?.Id,
                ActingTherapistName = patientsTherapist?.Name,
                Addenda = note.Addenda
                    .OrderBy(a => a.CreatedAt)
                    .Select(ToAddendumDto)
                    .ToList()
            };
        }

        private static ClinicalNoteAddendumDto ToAddendumDto(ClinicalNoteAddendum a) => new()
        {
            ClinicalNoteAddendumId = a.ClinicalNoteAddendumId,
            TherapistId = a.TherapistId,
            TherapistName = a.TherapistName,
            Text = a.Text,
            CreatedAt = a.CreatedAt
        };
    }
}
