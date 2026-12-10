using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.API.Controllers.Admin;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.DTOs.ClinicalNotes;
using PhysioLink.Application.Validators.ClinicalNotes;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Task 3 of clinical notes: the draft API's service against a real Postgres
// (TestDb: the local dev DB, or TEST_DB_CONNECTION_STRING). Each test brings its
// own two clinics, therapists, patients and appointment, and removes every row it
// created afterwards, so it doesn't depend on seeded data.
public class ClinicalNoteServiceTests : IAsyncLifetime
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private readonly Guid _clinicA;
    private readonly Guid _clinicB;
    private Guid _therapistA;
    private Guid _inactiveTherapistA;
    private Guid _therapistB;
    private Guid _patientA;
    private Guid _otherPatientA;
    private Guid _patientB;
    private Guid _appointmentA;
    private Guid _appointmentB;

    public ClinicalNoteServiceTests()
    {
        _clinicA = Guid.NewGuid();
        _clinicB = Guid.NewGuid();
    }

    // ── fixture ──────────────────────────────────────────────────────────────

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    private static ClinicalNoteService Service(PhysioLinkDbContext db, Guid clinicId) =>
        new(db, new FakeClinicService(clinicId), ClinicalNoteTemplateRegistry.CreateDefault(),
            NullLogger<ClinicalNoteService>.Instance);

    public async Task InitializeAsync()
    {
        await using (var db = Context(_clinicA))
        {
            var clinicA = new Clinic("Notes Test A", "Addr", "+970599100001", $"a.{Guid.NewGuid():N}@example.test", true);
            var clinicB = new Clinic("Notes Test B", "Addr", "+970599100002", $"b.{Guid.NewGuid():N}@example.test", true);
            typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicA, _clinicA);
            typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicB, _clinicB);
            db.Clinics.AddRange(clinicA, clinicB);
            await db.SaveChangesAsync();
        }

        await using (var db = Context(_clinicA))
        {
            var therapistA = NewTherapist(_clinicA, "Dana", "Saleh", active: true);
            var inactiveA = NewTherapist(_clinicA, "Away", "Therapist", active: false);
            var therapistB = NewTherapist(_clinicB, "Other", "Clinic", active: true);
            db.Therapists.AddRange(therapistA, inactiveA, therapistB);

            var (userA, patientA) = NewPatient(_clinicA, "Lina");
            var (userA2, patientA2) = NewPatient(_clinicA, "Sami");
            var (userB, patientB) = NewPatient(_clinicB, "Rami");
            db.Users.AddRange(userA, userA2, userB);
            db.Patients.AddRange(patientA, patientA2, patientB);

            var appointmentA = NewAppointment(_clinicA, patientA.PatientId, therapistA);
            var appointmentB = NewAppointment(_clinicB, patientB.PatientId, therapistB);
            db.Appointments.AddRange(appointmentA, appointmentB);

            await db.SaveChangesAsync();

            _therapistA = therapistA.TherapistId;
            _inactiveTherapistA = inactiveA.TherapistId;
            _therapistB = therapistB.TherapistId;
            _patientA = patientA.PatientId;
            _otherPatientA = patientA2.PatientId;
            _patientB = patientB.PatientId;
            _appointmentA = appointmentA.AppointmentId;
            _appointmentB = appointmentB.AppointmentId;
        }
    }

    public async Task DisposeAsync()
    {
        // Raw SQL so soft-deleted rows (hidden by the query filter) go too.
        await using var db = Context(_clinicA);
        var ids = new object[] { _clinicA, _clinicB };
        foreach (var table in new[] { "ClinicalNoteAddenda", "ClinicalNotes", "Appointments", "Patients", "Users", "Therapists" })
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\" WHERE \"ClinicId\" IN ({{0}}, {{1}})", ids);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Clinics\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
    }

    private static Therapist NewTherapist(Guid clinicId, string first, string last, bool active) =>
        new(clinicId, first, last, $"notes.{Guid.NewGuid():N}@example.test", "+970599100003", "Test", active);

    private static (ApplicationUser, Patient) NewPatient(Guid clinicId, string firstName)
    {
        var user = new ApplicationUser(firstName, "Test", $"notes.{Guid.NewGuid():N}@example.test", "not-a-real-hash", "Patient", clinicId)
        {
            Username = $"notes.{Guid.NewGuid():N}"
        };
        var patient = new Patient(firstName, "Test", "+970599100004", user.ApplicationUserId, user.Username, user.Email, "Test")
        {
            ClinicId = clinicId
        };
        return (user, patient);
    }

    private static Appointment NewAppointment(Guid clinicId, Guid patientId, Therapist therapist) => new()
    {
        ClinicId = clinicId,
        PatientId = patientId,
        TherapistId = therapist.TherapistId,
        TherapistName = $"{therapist.FirstName} {therapist.LastName}",
        AppointmentTime = DateTime.UtcNow.AddDays(-1),
        Status = AppointmentStatus.Confirmed
    };

    private async Task<ClinicalNoteDto> CreateDraftAsync(
        ClinicalNoteType type = ClinicalNoteType.SoapNote, Guid? appointmentId = null, DateOnly? visitDate = null)
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = type,
            TherapistId = _therapistA,
            VisitDate = visitDate ?? Today,
            AppointmentId = appointmentId
        });
        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
        return result.Value!;
    }

    private SaveClinicalNoteDraftDto SaveRequest(uint version, string contentJson, Guid? therapistId = null) => new()
    {
        TherapistId = therapistId ?? _therapistA,
        VisitDate = Today,
        Content = JsonDocument.Parse(contentJson).RootElement.Clone(),
        Version = version
    };

    // ── create / get / list ──────────────────────────────────────────────────

    [Fact]
    public async Task Create_Starts_An_Empty_Draft_On_The_Latest_Template()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var note = await Service(db, _clinicA).GetByIdAsync(created.ClinicalNoteId);

        Assert.NotNull(note);
        Assert.Equal(ClinicalNoteStatus.Draft, note!.Status);
        Assert.Equal("soap_note", note.TemplateKey);
        Assert.Equal(1, note.TemplateVersion);
        Assert.Equal("Dana Saleh", note.TherapistName);
        Assert.Equal(JsonValueKind.Object, note.Content.ValueKind);
        Assert.Empty(note.Content.EnumerateObject());
        Assert.Empty(note.Addenda);
        Assert.NotEqual(0u, note.Version);
    }

    [Fact]
    public async Task List_Is_Newest_Visit_First_Filterable_And_Has_No_Content()
    {
        var older = await CreateDraftAsync(ClinicalNoteType.InitialAssessment, visitDate: Today.AddDays(-7));
        var newer = await CreateDraftAsync(ClinicalNoteType.SoapNote, visitDate: Today.AddDays(-1));

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);

        var all = await service.GetForPatientAsync(_patientA, null, null, 1, 20);
        Assert.Equal([newer.ClinicalNoteId, older.ClinicalNoteId], all!.Items.Select(i => i.ClinicalNoteId));
        Assert.Equal(2, all.TotalRecordCount);
        Assert.Null(typeof(ClinicalNoteSummaryDto).GetProperty("Content"));

        var soapOnly = await service.GetForPatientAsync(_patientA, ClinicalNoteType.SoapNote, null, 1, 20);
        Assert.Equal([newer.ClinicalNoteId], soapOnly!.Items.Select(i => i.ClinicalNoteId));

        var firstPage = await service.GetForPatientAsync(_patientA, null, null, 1, 1);
        Assert.Single(firstPage!.Items);
        Assert.Equal(2, firstPage.TotalPages);
    }

    [Fact]
    public async Task Notes_Keep_Their_Therapist_Name_After_The_Therapist_Is_Removed()
    {
        var created = await CreateDraftAsync();

        await using (var db = Context(_clinicA))
        {
            var therapist = await db.Therapists.SingleAsync(t => t.TherapistId == _therapistA);
            therapist.IsDeleted = true;
            await db.SaveChangesAsync();
        }

        await using var check = Context(_clinicA);
        var list = await Service(check, _clinicA).GetForPatientAsync(_patientA, null, null, 1, 20);

        var item = Assert.Single(list!.Items);
        Assert.Equal(created.ClinicalNoteId, item.ClinicalNoteId);
        Assert.Equal("Dana Saleh", item.TherapistName);
    }

    // ── tenancy ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Clinic_B_Gets_Not_Found_For_Clinic_A_Note()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicB);
        var service = Service(db, _clinicB);

        Assert.Null(await service.GetByIdAsync(created.ClinicalNoteId));
        Assert.Equal(ClinicalNoteOutcome.NotFound,
            (await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, "{}", _therapistB))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await service.DeleteDraftAsync(created.ClinicalNoteId)).Outcome);
        Assert.Null(await service.GetForPatientAsync(_patientA, null, null, 1, 20));

        // And clinic A still has it, untouched.
        await using var check = Context(_clinicA);
        Assert.NotNull(await Service(check, _clinicA).GetByIdAsync(created.ClinicalNoteId));
    }

    [Fact]
    public async Task Clinic_B_Cannot_Create_A_Note_For_Clinic_A_Patient()
    {
        await using var db = Context(_clinicB);
        var result = await Service(db, _clinicB).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _therapistB, VisitDate = Today
        });

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Another_Clinics_Therapist_Or_Appointment_Is_Not_Found()
    {
        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);

        var foreignTherapist = await service.CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _therapistB, VisitDate = Today
        });
        var foreignAppointment = await service.CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _therapistA, VisitDate = Today, AppointmentId = _appointmentB
        });

        Assert.Equal(ClinicalNoteOutcome.NotFound, foreignTherapist.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, foreignAppointment.Outcome);
    }

    [Fact]
    public async Task Saving_With_Another_Clinics_Therapist_Is_Not_Found()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, "{}", _therapistB));

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    // ── create rules ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Appointment_Of_Another_Patient_Is_Rejected()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_otherPatientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _therapistA, VisitDate = Today, AppointmentId = _appointmentA
        });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Contains("appointmentId", result.Errors!.Keys);
    }

    [Fact]
    public async Task Inactive_Therapist_Cannot_Author_A_New_Note()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _inactiveTherapistA, VisitDate = Today
        });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Contains("therapistId", result.Errors!.Keys);
    }

    [Fact]
    public async Task Second_Note_For_An_Appointment_Conflicts_And_Points_To_The_First()
    {
        var first = await CreateDraftAsync(appointmentId: _appointmentA);

        await using var db = Context(_clinicA);
        var second = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = _therapistA, VisitDate = Today, AppointmentId = _appointmentA
        });

        Assert.Equal(ClinicalNoteOutcome.AppointmentHasNote, second.Outcome);
        Assert.Equal(first.ClinicalNoteId, second.ExistingNoteId);
    }

    [Fact]
    public async Task Deleting_The_Draft_Frees_The_Appointment_For_A_New_Note()
    {
        var first = await CreateDraftAsync(appointmentId: _appointmentA);
        await using (var db = Context(_clinicA))
            Assert.Equal(ClinicalNoteOutcome.Success, (await Service(db, _clinicA).DeleteDraftAsync(first.ClinicalNoteId)).Outcome);

        var second = await CreateDraftAsync(appointmentId: _appointmentA);

        Assert.NotEqual(first.ClinicalNoteId, second.ClinicalNoteId);
    }

    [Fact]
    public async Task Database_Rejects_A_Second_Live_Note_For_One_Appointment()
    {
        await using var db = Context(_clinicA);
        ClinicalNote Note() => new(_patientA, _therapistA, "Dana Saleh", _appointmentA, ClinicalNoteType.SoapNote, "soap_note", 1, Today)
        {
            ClinicId = _clinicA
        };
        db.ClinicalNotes.AddRange(Note(), Note());

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ── save draft ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Save_Stores_Content_Promotes_Pain_And_Returns_A_New_Version()
    {
        var created = await CreateDraftAsync();

        await using (var db = Context(_clinicA))
        {
            var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
                SaveRequest(created.Version, """{"patient_report":"أفضل اليوم / better today","pain_today":3}"""));

            Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
            Assert.Equal(3, result.Value!.PainScore);
            Assert.NotEqual(created.Version, result.Value.Version);
        }

        await using var check = Context(_clinicA);
        var note = await Service(check, _clinicA).GetByIdAsync(created.ClinicalNoteId);
        Assert.Equal("أفضل اليوم / better today", note!.Content.GetProperty("patient_report").GetString());
        Assert.Equal(3, note.PainScore);
    }

    [Fact]
    public async Task Second_Save_With_The_Old_Version_Conflicts()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var first = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, """{"pain_today":2}"""));
        var stale = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, """{"pain_today":9}"""));
        var fresh = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(first.Value!.Version, """{"pain_today":4}"""));

        Assert.Equal(ClinicalNoteOutcome.Success, first.Outcome);
        Assert.Equal(ClinicalNoteOutcome.VersionConflict, stale.Outcome);
        Assert.Equal(ClinicalNoteOutcome.Success, fresh.Outcome);
    }

    [Fact]
    public async Task Database_Rejects_An_Update_Based_On_A_Stale_Row()
    {
        var created = await CreateDraftAsync();

        // Tab 1 has the note loaded...
        await using var tab1 = Context(_clinicA);
        var loaded = await tab1.ClinicalNotes.SingleAsync(n => n.ClinicalNoteId == created.ClinicalNoteId);

        // ...tab 2 saves first...
        await using (var tab2 = Context(_clinicA))
            Assert.True((await Service(tab2, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
                SaveRequest(created.Version, """{"pain_today":5}"""))).Succeeded);

        // ...so tab 1's write is refused by the xmin check.
        loaded.UpdateDraft(_therapistA, "Dana Saleh", Today, """{"pain_today":1}""", 1);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => tab1.SaveChangesAsync());
    }

    [Fact]
    public async Task Invalid_Content_Is_Rejected_With_Field_Keyed_Errors()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, """{"pain_today":11,"favourite_colour":"blue"}"""));

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Equal(["favourite_colour", "subjective.pain_today"], result.Errors!.Keys.Order());
    }

    [Fact]
    public async Task Draft_Can_Be_Saved_Without_Required_Fields()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, """{"hep_changes":"none"}"""));

        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
    }

    [Fact]
    public async Task Changing_To_An_Inactive_Therapist_Is_Rejected()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, "{}", _inactiveTherapistA));

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
    }

    // ── signed notes ─────────────────────────────────────────────────────────

    private async Task SignDirectlyAsync(Guid noteId)
    {
        await using var db = Context(_clinicA);
        var note = await db.ClinicalNotes.SingleAsync(n => n.ClinicalNoteId == noteId);
        note.Sign(_therapistA, "Dana Saleh", DateTime.UtcNow);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Signed_Note_Cannot_Be_Saved_Or_Deleted()
    {
        var created = await CreateDraftAsync();
        await SignDirectlyAsync(created.ClinicalNoteId);

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var current = await service.GetByIdAsync(created.ClinicalNoteId);

        var save = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(current!.Version, """{"pain_today":1}"""));
        var delete = await service.DeleteDraftAsync(created.ClinicalNoteId);

        Assert.Equal(ClinicalNoteOutcome.NoteLocked, save.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NoteLocked, delete.Outcome);
        Assert.Equal(ClinicalNoteStatus.Signed, (await service.GetByIdAsync(created.ClinicalNoteId))!.Status);
    }

    // ── delete ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deleted_Draft_Disappears_From_Get_And_List()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var result = await service.DeleteDraftAsync(created.ClinicalNoteId);

        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
        Assert.Null(await service.GetByIdAsync(created.ClinicalNoteId));
        Assert.Empty((await service.GetForPatientAsync(_patientA, null, null, 1, 20))!.Items);
    }
}

// The HTTP mapping of service outcomes, and the request validators. No database.
public class ClinicalNotesControllerMappingTests
{
    [Fact]
    public void Not_Found_Is_404()
    {
        Assert.IsType<NotFoundResult>(ClinicalNotesController.ToErrorResult(ClinicalNoteResult<bool>.NotFound()));
    }

    [Fact]
    public void Validation_Failure_Is_400_With_Field_Keyed_Errors()
    {
        var result = ClinicalNotesController.ToErrorResult(
            ClinicalNoteResult<bool>.Invalid("subjective.pain_today", "Must be a whole number from 0 to 10."));

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var problem = Assert.IsType<ValidationProblemDetails>(bad.Value);
        Assert.Contains("subjective.pain_today", problem.Errors.Keys);
    }

    [Theory]
    [InlineData(ClinicalNoteOutcome.NoteLocked, "note_locked")]
    [InlineData(ClinicalNoteOutcome.VersionConflict, "version_conflict")]
    public void Locked_And_Stale_Are_409_With_A_Code(ClinicalNoteOutcome outcome, string code)
    {
        var input = outcome == ClinicalNoteOutcome.NoteLocked ? ClinicalNoteResult<bool>.Locked() : ClinicalNoteResult<bool>.Stale();

        var result = Assert.IsType<ObjectResult>(ClinicalNotesController.ToErrorResult(input));
        var problem = Assert.IsType<ProblemDetails>(result.Value);

        Assert.Equal(409, result.StatusCode);
        Assert.Equal(code, problem.Extensions["code"]);
    }

    [Fact]
    public void Duplicate_For_Appointment_Is_409_With_The_Existing_Note_Id()
    {
        var existing = Guid.NewGuid();

        var result = Assert.IsType<ObjectResult>(ClinicalNotesController.ToErrorResult(
            ClinicalNoteResult<bool>.DuplicateForAppointment(existing)));
        var problem = Assert.IsType<ProblemDetails>(result.Value);

        Assert.Equal(409, result.StatusCode);
        Assert.Equal("appointment_has_note", problem.Extensions["code"]);
        Assert.Equal(existing, problem.Extensions["noteId"]);
    }

    [Fact]
    public void Create_Request_Rules()
    {
        var validator = new CreateClinicalNoteValidator();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        Assert.True(validator.Validate(new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, TherapistId = Guid.NewGuid(), VisitDate = today
        }).IsValid);

        var bad = validator.Validate(new CreateClinicalNoteDto { VisitDate = today.AddDays(5) });
        var failed = bad.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("NoteType", failed);
        Assert.Contains("TherapistId", failed);
        Assert.Contains("VisitDate", failed);
    }

    [Fact]
    public void Save_Request_Rules()
    {
        var validator = new SaveClinicalNoteDraftValidator();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        Assert.True(validator.Validate(new SaveClinicalNoteDraftDto
        {
            TherapistId = Guid.NewGuid(), VisitDate = today, Version = 1,
            Content = JsonDocument.Parse("{}").RootElement.Clone()
        }).IsValid);

        var bad = validator.Validate(new SaveClinicalNoteDraftDto
        {
            TherapistId = Guid.NewGuid(), VisitDate = today, Content = JsonDocument.Parse("[]").RootElement.Clone()
        });
        var failed = bad.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("Version", failed);
        Assert.Contains("content", failed);
    }
}
