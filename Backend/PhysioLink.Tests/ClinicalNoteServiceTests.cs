using System.Text.Json;
using System.Text.Json.Nodes;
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

    // Signed in as the clinic's therapist. The context isn't limited to them: what a
    // therapist can see is TherapistScopingTests' subject.
    private ClinicalNoteService Service(PhysioLinkDbContext db, Guid clinicId) =>
        Service(db, new FakeClinicService(clinicId, clinicId == _clinicA ? _therapistA : _therapistB));

    private static ClinicalNoteService Service(PhysioLinkDbContext db, FakeClinicService signedIn) =>
        new(db, signedIn, ClinicalNoteTemplateRegistry.CreateDefault(), NullLogger<ClinicalNoteService>.Instance);

    // Runs as that therapist, with the context limited to them too, as in a real request.
    private async Task<T> AsTherapistAsync<T>(Guid therapistId, Func<ClinicalNoteService, Task<T>> action)
    {
        var signedIn = new FakeClinicService(_clinicA, therapistId);
        await using var db = new PhysioLinkDbContext(new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .Options, signedIn);
        return await action(Service(db, signedIn));
    }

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
            // A note is written by the patient's assigned therapist.
            patientA.TherapistId = therapistA.TherapistId;
            patientA2.TherapistId = therapistA.TherapistId;
            patientB.TherapistId = therapistB.TherapistId;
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
        await db.Database.ExecuteSqlRawAsync(
            "DELETE FROM \"ExerciseAssignments\" WHERE \"PatientId\" IN (SELECT \"PatientId\" FROM \"Patients\" WHERE \"ClinicId\" IN ({0}, {1}))", ids);
        foreach (var table in new[] { "ClinicalNoteAddenda", "ClinicalNotes", "Appointments", "Patients", "Users", "Therapists" })
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\" WHERE \"ClinicId\" IN ({{0}}, {{1}})", ids);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Clinics\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
    }

    // Task 8: the appointment reads carry the appointment's note (one LEFT JOIN).
    [Fact]
    public async Task AppointmentReads_CarryTheirNote_UntilTheDraftIsDeleted()
    {
        static AdminAppointmentService Appointments(PhysioLinkDbContext db, Guid clinicId) =>
            new(db, new FakeClinicService(clinicId), new NoopSweep(), new NoopPushSender(),
                NullLogger<AdminAppointmentService>.Instance);

        await using (var db = Context(_clinicA))
        {
            var before = await Appointments(db, _clinicA).GetByIdAsync(_appointmentA);
            Assert.NotNull(before);
            Assert.Equal(_therapistA, before!.TherapistId);
            Assert.Null(before.ClinicalNoteId);
            Assert.Null(before.ClinicalNoteStatus);
        }

        var note = await CreateDraftAsync(appointmentId: _appointmentA);

        await using (var db = Context(_clinicA))
        {
            var service = Appointments(db, _clinicA);
            var byId = await service.GetByIdAsync(_appointmentA);
            Assert.Equal(note.ClinicalNoteId, byId!.ClinicalNoteId);
            Assert.Equal(ClinicalNoteStatus.Draft, byId.ClinicalNoteStatus);

            // One row per appointment in the lists, with the note on it.
            var history = await service.GetHistoryAsync(1, 20);
            var row = Assert.Single(history.Items);
            Assert.Equal(1, history.TotalRecordCount);
            Assert.Equal(note.ClinicalNoteId, row.ClinicalNoteId);

            var board = await service.GetAllAsync(1, 20);
            Assert.Equal(note.ClinicalNoteId, Assert.Single(board.Items).ClinicalNoteId);
        }

        // Another clinic sees neither the appointment nor its note.
        await using (var db = Context(_clinicB))
        {
            Assert.Null(await Appointments(db, _clinicB).GetByIdAsync(_appointmentA));
            var other = Assert.Single((await Appointments(db, _clinicB).GetHistoryAsync(1, 20)).Items);
            Assert.Equal(_appointmentB, other.AppointmentId);
            Assert.Null(other.ClinicalNoteId);
        }

        // A deleted draft no longer counts.
        await using (var db = Context(_clinicA))
            Assert.Equal(ClinicalNoteOutcome.Success, (await DeleteCurrentAsync(Service(db, _clinicA), note.ClinicalNoteId)).Outcome);
        await using (var db = Context(_clinicA))
            Assert.Null((await Appointments(db, _clinicA).GetByIdAsync(_appointmentA))!.ClinicalNoteId);
    }

    private sealed class NoopSweep : PhysioLink.Application.Interfaces.ISlotExpiryService
    {
        public Task<int> SweepAsync(CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class NoopPushSender : IPushNotificationSender
    {
        public Task SendAsync(string deviceToken, string title, string body,
            IDictionary<string, string> data, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task Letterhead_IsTheCurrentClinicOnly()
    {
        await using var dbA = Context(_clinicA);
        var a = await Service(dbA, _clinicA).GetLetterheadAsync();
        await using var dbB = Context(_clinicB);
        var b = await Service(dbB, _clinicB).GetLetterheadAsync();

        Assert.Equal("Notes Test A", a?.Name);
        Assert.Equal("+970599100001", a?.PhoneNumber);
        Assert.Equal("Notes Test B", b?.Name);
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
            VisitDate = visitDate ?? Today,
            AppointmentId = appointmentId
        });
        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
        return result.Value!;
    }

    private static SaveClinicalNoteDraftDto SaveRequest(uint version, string contentJson) => new()
    {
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
        Assert.Equal(SoapNoteV3.Version, note.TemplateVersion);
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
            (await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, "{}"))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await DeleteCurrentAsync(service, created.ClinicalNoteId)).Outcome);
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
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today
        });

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Another_Clinics_Appointment_Is_Not_Found()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, AppointmentId = _appointmentB
        });

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    // ── the writer is the signed-in therapist ───────────────────────────────

    private async Task<Guid> AddActiveTherapistAAsync()
    {
        await using var db = Context(_clinicA);
        var other = NewTherapist(_clinicA, "Covering", "Therapist", active: true);
        db.Therapists.Add(other);
        await db.SaveChangesAsync();
        return other.TherapistId;
    }

    private async Task AssignTherapistAsync(Guid patientId, Guid? therapistId)
    {
        await using var db = Context(_clinicA);
        var patient = await db.Patients.SingleAsync(p => p.PatientId == patientId);
        patient.TherapistId = therapistId;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_Signed_In_Therapist_Writes_Signs_And_Amends()
    {
        var created = await AsTherapistAsync(_therapistA, s => s.CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today
        }));
        var id = created.Value!.ClinicalNoteId;
        Assert.Equal(_therapistA, created.Value.TherapistId);
        Assert.Equal("Dana Saleh", created.Value.TherapistName);

        var saved = await AsTherapistAsync(_therapistA, s => s.SaveDraftAsync(id, SaveRequest(created.Value.Version, CompleteSoap)));
        var signed = await AsTherapistAsync(_therapistA, s => s.SignAsync(id, new SignClinicalNoteDto { Version = saved.Value!.Version }));
        Assert.Equal(_therapistA, signed.Value!.SignedByTherapistId);

        var addendum = await AsTherapistAsync(_therapistA, s => s.AddAddendumAsync(id, new AddClinicalNoteAddendumDto { Text = "correction" }));
        Assert.Equal(_therapistA, addendum.Value!.TherapistId);
    }

    [Fact]
    public async Task Another_Therapist_Of_The_Clinic_Can_Neither_Read_Nor_Write()
    {
        var other = await AddActiveTherapistAAsync();
        var draft = await CreateDraftAsync();
        var signed = await SignedSoapAsync();

        Assert.Null(await AsTherapistAsync(other, s => s.GetByIdAsync(draft.ClinicalNoteId)));
        Assert.Null(await AsTherapistAsync(other, s => s.GetForPatientAsync(_patientA, null, null, 1, 20)));
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other, s => s.GetLatestSignedAsync(_patientA, null))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other, s => s.CreateAsync(_patientA,
            new CreateClinicalNoteDto { NoteType = ClinicalNoteType.SoapNote, VisitDate = Today }))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other,
            s => s.SaveDraftAsync(draft.ClinicalNoteId, SaveRequest(draft.Version, "{}")))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other,
            s => s.SignAsync(draft.ClinicalNoteId, new SignClinicalNoteDto { Version = draft.Version }))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other,
            s => s.DeleteDraftAsync(draft.ClinicalNoteId, draft.Version))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(other,
            s => s.AddAddendumAsync(signed.ClinicalNoteId, new AddClinicalNoteAddendumDto { Text = "x" }))).Outcome);
    }

    // On leave means no new bookings. The profile still works, so they can write up a visit.
    [Fact]
    public async Task A_Therapist_On_Leave_Can_Still_Write()
    {
        await AssignTherapistAsync(_otherPatientA, _inactiveTherapistA);

        var created = await AsTherapistAsync(_inactiveTherapistA, s => s.CreateAsync(_otherPatientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today
        }));
        Assert.Equal(_inactiveTherapistA, created.Value!.TherapistId);

        var saved = await AsTherapistAsync(_inactiveTherapistA,
            s => s.SaveDraftAsync(created.Value.ClinicalNoteId, SaveRequest(created.Value.Version, CompleteSoap)));
        var signed = await AsTherapistAsync(_inactiveTherapistA,
            s => s.SignAsync(created.Value.ClinicalNoteId, new SignClinicalNoteDto { Version = saved.Value!.Version }));
        Assert.Equal(ClinicalNoteOutcome.Success, signed.Outcome);
    }

    // Removed while their 15-minute token still runs.
    [Fact]
    public async Task A_Removed_Therapist_Can_No_Longer_Write()
    {
        var draft = await CreateDraftAsync();
        await RemoveTherapistAsync(_therapistA);

        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(_therapistA, s => s.CreateAsync(_patientA,
            new CreateClinicalNoteDto { NoteType = ClinicalNoteType.SoapNote, VisitDate = Today }))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(_therapistA,
            s => s.SaveDraftAsync(draft.ClinicalNoteId, SaveRequest(draft.Version, "{}")))).Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(_therapistA,
            s => s.DeleteDraftAsync(draft.ClinicalNoteId, draft.Version))).Outcome);
    }

    // The controller refuses the owner first (EndpointAccessTests). This is the backstop.
    [Fact]
    public async Task Nothing_Is_Written_Without_A_Therapist()
    {
        await using var db = Context(_clinicA);
        var service = Service(db, new FakeClinicService(_clinicA, role: ProfileRoles.Owner));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(_patientA,
            new CreateClinicalNoteDto { NoteType = ClinicalNoteType.SoapNote, VisitDate = Today }));
        Assert.Empty((await service.GetForPatientAsync(_patientA, null, null, 1, 20))!.Items);
    }

    // ── the patient moves to another therapist: handover ─────────────────────

    private async Task RemoveTherapistAsync(Guid therapistId)
    {
        await using var db = Context(_clinicA);
        (await db.Therapists.SingleAsync(t => t.TherapistId == therapistId)).IsDeleted = true;
        await db.SaveChangesAsync();
    }

    // Even though the old author still works here.
    [Fact]
    public async Task A_Draft_Passes_To_The_Patients_New_Therapist()
    {
        var created = await CreateDraftAsync();
        var id = created.ClinicalNoteId;
        var covering = await AddActiveTherapistAAsync();
        await AssignTherapistAsync(_patientA, covering);

        // Opening it changes nothing yet, but says who writes now.
        var note = await AsTherapistAsync(covering, s => s.GetByIdAsync(id));
        Assert.Equal(_therapistA, note!.TherapistId);
        Assert.Equal(covering, note.ActingTherapistId);
        Assert.Equal("Covering Therapist", note.ActingTherapistName);

        // A page the old author still has open can't save any more.
        Assert.Equal(ClinicalNoteOutcome.NotFound, (await AsTherapistAsync(_therapistA,
            s => s.SaveDraftAsync(id, SaveRequest(note.Version, CompleteSoap)))).Outcome);

        var taken = await AsTherapistAsync(covering, s => s.SaveDraftAsync(id, SaveRequest(note.Version, CompleteSoap)));
        Assert.Equal(ClinicalNoteOutcome.Success, taken.Outcome);
        var afterSave = await AsTherapistAsync(covering, s => s.GetByIdAsync(id));
        Assert.Equal(covering, afterSave!.TherapistId);
        Assert.Equal("Covering Therapist", afterSave.TherapistName);

        var signed = await AsTherapistAsync(covering, s => s.SignAsync(id, new SignClinicalNoteDto { Version = taken.Value!.Version }));
        Assert.Equal(covering, signed.Value!.SignedByTherapistId);
    }

    [Fact]
    public async Task Signing_Takes_Over_A_Draft_Whose_Therapist_Was_Removed()
    {
        var created = await CreateDraftAsync();
        var id = created.ClinicalNoteId;
        var saved = await AsTherapistAsync(_therapistA, s => s.SaveDraftAsync(id, SaveRequest(created.Version, CompleteSoap)));

        var covering = await AddActiveTherapistAAsync();
        await AssignTherapistAsync(_patientA, covering);
        await RemoveTherapistAsync(_therapistA);

        var signed = await AsTherapistAsync(covering, s => s.SignAsync(id, new SignClinicalNoteDto { Version = saved.Value!.Version }));
        Assert.Equal(ClinicalNoteOutcome.Success, signed.Outcome);
        Assert.Equal(covering, signed.Value!.TherapistId);
        Assert.Equal(covering, signed.Value.SignedByTherapistId);
        Assert.Equal("Covering Therapist", signed.Value.SignedByTherapistName);
    }

    [Fact]
    public async Task The_New_Therapist_Amends_A_Signed_Note_Which_Keeps_Its_Author()
    {
        var signedNote = await SignedSoapAsync();
        var covering = await AddActiveTherapistAAsync();
        await AssignTherapistAsync(_patientA, covering);

        var addendum = await AsTherapistAsync(covering,
            s => s.AddAddendumAsync(signedNote.ClinicalNoteId, new AddClinicalNoteAddendumDto { Text = "correction" }));
        Assert.Equal(covering, addendum.Value!.TherapistId);

        var note = await AsTherapistAsync(covering, s => s.GetByIdAsync(signedNote.ClinicalNoteId));
        Assert.Equal(_therapistA, note!.TherapistId);
        Assert.Equal(_therapistA, note.SignedByTherapistId);
        Assert.Equal(covering, Assert.Single(note.Addenda).TherapistId);
    }

    [Fact]
    public async Task Nobody_Writes_For_A_Patient_Without_A_Therapist()
    {
        var created = await CreateDraftAsync();
        await AssignTherapistAsync(_patientA, null);

        Assert.Null(await AsTherapistAsync(_therapistA, s => s.GetByIdAsync(created.ClinicalNoteId)));

        // The owner still reads it.
        await using var db = Context(_clinicA);
        var note = await Service(db, new FakeClinicService(_clinicA, role: ProfileRoles.Owner)).GetByIdAsync(created.ClinicalNoteId);
        Assert.Null(note!.ActingTherapistId);
        Assert.Equal(_therapistA, note.TherapistId);
    }

    // ── delete only what the client saw ─────────────────────────────────────

    private static async Task<ClinicalNoteResult<bool>> DeleteCurrentAsync(ClinicalNoteService service, Guid id) =>
        await service.DeleteDraftAsync(id, (await service.GetByIdAsync(id))?.Version ?? 0);

    [Fact]
    public async Task Deleting_A_Draft_That_Changed_Since_Is_Refused()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var saved = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, """{"pain_vas":20}"""));

        var stale = await service.DeleteDraftAsync(created.ClinicalNoteId, created.Version);
        Assert.Equal(ClinicalNoteOutcome.VersionConflict, stale.Outcome);
        Assert.NotNull(await service.GetByIdAsync(created.ClinicalNoteId));

        var current = await service.DeleteDraftAsync(created.ClinicalNoteId, saved.Value!.Version);
        Assert.Equal(ClinicalNoteOutcome.Success, current.Outcome);
        Assert.Null(await service.GetByIdAsync(created.ClinicalNoteId));
    }

    // ── create rules ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Appointment_Of_Another_Patient_Is_Rejected()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_otherPatientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, AppointmentId = _appointmentA
        });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Contains("appointmentId", result.Errors!.Keys);
    }

    [Fact]
    public async Task Second_Note_For_An_Appointment_Conflicts_And_Points_To_The_First()
    {
        var first = await CreateDraftAsync(appointmentId: _appointmentA);

        await using var db = Context(_clinicA);
        var second = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, AppointmentId = _appointmentA
        });

        Assert.Equal(ClinicalNoteOutcome.AppointmentHasNote, second.Outcome);
        Assert.Equal(first.ClinicalNoteId, second.ExistingNoteId);
    }

    [Fact]
    public async Task Deleting_The_Draft_Frees_The_Appointment_For_A_New_Note()
    {
        var first = await CreateDraftAsync(appointmentId: _appointmentA);
        await using (var db = Context(_clinicA))
            Assert.Equal(ClinicalNoteOutcome.Success, (await DeleteCurrentAsync(Service(db, _clinicA), first.ClinicalNoteId)).Outcome);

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
                SaveRequest(created.Version, """{"patient_report":"أفضل اليوم / better today","pain_vas":30}"""));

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
        var first = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, """{"pain_vas":20}"""));
        var stale = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, """{"pain_vas":90}"""));
        var fresh = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(first.Value!.Version, """{"pain_vas":40}"""));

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
                SaveRequest(created.Version, """{"pain_vas":50}"""))).Succeeded);

        // ...so tab 1's write is refused by the xmin check.
        loaded.UpdateDraft(_therapistA, "Dana Saleh", Today, """{"pain_vas":10}""", 1);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => tab1.SaveChangesAsync());
    }

    [Fact]
    public async Task Invalid_Content_Is_Rejected_With_Field_Keyed_Errors()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, """{"pain_vas":101,"favourite_colour":"blue"}"""));

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Equal(["favourite_colour", "subjective.pain_vas"], result.Errors!.Keys.Order());
    }

    [Fact]
    public async Task Draft_Can_Be_Saved_Without_Required_Fields()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, """{"treatment_details":"none"}"""));

        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
    }

    // ── home exercises (soap_note v3) ────────────────────────────────────────

    // The home exercises are never typed: the server writes the patient's active assigned
    // exercises into the note whenever it is saved or signed, and marks the ones assigned
    // since the patient's last signed SOAP note as new.
    [Fact]
    public async Task Home_Exercises_Are_Written_By_The_Server_And_Marked_New_Since_The_Last_Signed_Note()
    {
        var oldName = $"Test old exercise {Guid.NewGuid():N}";
        var newName = $"Test new exercise {Guid.NewGuid():N}";
        var oldExercise = new Exercise(oldName, 10, 3, 5, "Test", DifficultyLevel.Easy, ExerciseCategory.Knee);
        var newExercise = new Exercise(newName, 12, 2, 4, "Test", DifficultyLevel.Easy, ExerciseCategory.Knee);

        try
        {
            await using (var db = Context(_clinicA))
            {
                db.Exercises.AddRange(oldExercise, newExercise);
                db.ExerciseAssignments.Add(new ExerciseAssignment("Dana Saleh", _patientA, oldExercise.ExerciseId,
                    3, 10, 5, 7, 2, DateTime.UtcNow.AddDays(-2)));
                await db.SaveChangesAsync();
            }

            // First note: nothing was signed before, so everything is new. The client sends a
            // made-up home_exercises list and it is replaced.
            var withForged = JsonNode.Parse(CompleteSoap)!.AsObject();
            withForged["home_exercises"] = new JsonArray(new JsonObject { ["exercise"] = "forged" });
            var first = await SignedSoapAsync(withForged.ToJsonString(), Today.AddDays(-1));

            await using (var db = Context(_clinicA))
            {
                var row = Assert.Single(HomeExercisesOf((await Service(db, _clinicA).GetByIdAsync(first.ClinicalNoteId))!));
                Assert.Equal(oldName, row.GetProperty("exercise").GetString());
                Assert.Equal(3, row.GetProperty("sets").GetInt32());
                Assert.Equal(10, row.GetProperty("reps").GetInt32());
                Assert.Equal(5, row.GetProperty("minutes").GetInt32());
                Assert.Equal(7, row.GetProperty("per_week").GetInt32());
                Assert.Equal(2, row.GetProperty("per_day").GetInt32());
                Assert.True(row.GetProperty("is_new").GetBoolean());
            }

            // A second exercise is assigned after that note was signed.
            await using (var db = Context(_clinicA))
            {
                db.ExerciseAssignments.Add(new ExerciseAssignment("Dana Saleh", _patientA, newExercise.ExerciseId,
                    2, 12, 4, 5, null, DateTime.UtcNow));
                await db.SaveChangesAsync();
            }

            var second = await CreateDraftAsync();
            await using (var db = Context(_clinicA))
            {
                var service = Service(db, _clinicA);
                var saved = await service.SaveDraftAsync(second.ClinicalNoteId, SaveRequest(second.Version, """{"patient_report":"y"}"""));
                Assert.Equal(ClinicalNoteOutcome.Success, saved.Outcome);

                var rows = HomeExercisesOf((await service.GetByIdAsync(second.ClinicalNoteId))!);
                Assert.Equal([oldName, newName], rows.Select(r => r.GetProperty("exercise").GetString()));
                Assert.Equal([false, true], rows.Select(r => r.GetProperty("is_new").GetBoolean()));
                Assert.Equal(JsonValueKind.Null, rows[1].GetProperty("per_day").ValueKind);
            }
        }
        finally
        {
            await using var db = Context(_clinicA);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"ExerciseAssignments\" WHERE \"PatientId\" = {0}", _patientA);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Exercises\" WHERE \"ExerciseId\" IN ({0}, {1})",
                oldExercise.ExerciseId, newExercise.ExerciseId);
        }
    }

    private static List<JsonElement> HomeExercisesOf(ClinicalNoteDto note) =>
        note.Content.TryGetProperty("home_exercises", out var rows) ? rows.EnumerateArray().ToList() : [];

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

        var save = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(current!.Version, """{"pain_vas":10}"""));
        var delete = await DeleteCurrentAsync(service, created.ClinicalNoteId);

        Assert.Equal(ClinicalNoteOutcome.NoteLocked, save.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NoteLocked, delete.Outcome);
        Assert.Equal(ClinicalNoteStatus.Signed, (await service.GetByIdAsync(created.ClinicalNoteId))!.Status);
    }

    // ── sign (task 4) ────────────────────────────────────────────────────────

    private const string CompleteSoap = """
        {"patient_report":"less pain on stairs","pain_vas":40,"response_to_treatment":"tolerated well",
         "next_session_plan":"progress loading","treatment_details":"STM quads, 3x10 squats",
         "interventions_provided":["manual_therapy","therapeutic_exercise"]}
        """;

    private async Task<ClinicalNoteDto> SignedSoapAsync(
        string content = CompleteSoap, DateOnly? visitDate = null, ClinicalNoteType type = ClinicalNoteType.SoapNote)
    {
        var created = await CreateDraftAsync(type, visitDate: visitDate);
        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var saved = await service.SaveDraftAsync(created.ClinicalNoteId,
            WithDate(SaveRequest(created.Version, content), visitDate));
        Assert.Equal(ClinicalNoteOutcome.Success, saved.Outcome);

        var signed = await service.SignAsync(created.ClinicalNoteId,
            new SignClinicalNoteDto { Version = saved.Value!.Version });
        Assert.Equal(ClinicalNoteOutcome.Success, signed.Outcome);
        return signed.Value!;
    }

    private static SaveClinicalNoteDraftDto WithDate(SaveClinicalNoteDraftDto request, DateOnly? visitDate)
    {
        if (visitDate is { } d) request.VisitDate = d;
        return request;
    }

    [Fact]
    public async Task Sign_With_Missing_Required_Fields_Lists_Them()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var saved = await service.SaveDraftAsync(created.ClinicalNoteId,
            SaveRequest(created.Version, """{"patient_report":"ok"}"""));
        var result = await service.SignAsync(created.ClinicalNoteId,
            new SignClinicalNoteDto { Version = saved.Value!.Version });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Equal(["assessment.response_to_treatment", "plan.next_session_plan"], result.Errors!.Keys.Order());
        Assert.Equal(ClinicalNoteStatus.Draft, (await service.GetByIdAsync(created.ClinicalNoteId))!.Status);
    }

    [Fact]
    public async Task Signed_Note_Is_Locked_For_Save_Delete_And_Second_Sign()
    {
        var signed = await SignedSoapAsync();

        Assert.Equal(ClinicalNoteStatus.Signed, signed.Status);
        Assert.Equal(_therapistA, signed.SignedByTherapistId);
        Assert.Equal("Dana Saleh", signed.SignedByTherapistName);
        Assert.NotNull(signed.SignedAtUtc);

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var save = await service.SaveDraftAsync(signed.ClinicalNoteId, SaveRequest(signed.Version, "{}"));
        var delete = await DeleteCurrentAsync(service, signed.ClinicalNoteId);
        var signAgain = await service.SignAsync(signed.ClinicalNoteId,
            new SignClinicalNoteDto { Version = signed.Version });

        Assert.Equal(ClinicalNoteOutcome.NoteLocked, save.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NoteLocked, delete.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NoteLocked, signAgain.Outcome);
    }

    [Fact]
    public async Task Signing_A_Stale_View_Conflicts()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var saved = await service.SaveDraftAsync(created.ClinicalNoteId, SaveRequest(created.Version, CompleteSoap));
        var stale = await service.SignAsync(created.ClinicalNoteId,
            new SignClinicalNoteDto { Version = created.Version });

        Assert.Equal(ClinicalNoteOutcome.Success, saved.Outcome);
        Assert.Equal(ClinicalNoteOutcome.VersionConflict, stale.Outcome);
    }

    [Fact]
    public async Task Clinic_B_Cannot_Sign_Or_Annotate_Clinic_A_Note()
    {
        var draft = await CreateDraftAsync();
        var signed = await SignedSoapAsync();

        await using var db = Context(_clinicB);
        var service = Service(db, _clinicB);
        var sign = await service.SignAsync(draft.ClinicalNoteId,
            new SignClinicalNoteDto { Version = draft.Version });
        var addendum = await service.AddAddendumAsync(signed.ClinicalNoteId,
            new AddClinicalNoteAddendumDto { Text = "x" });

        Assert.Equal(ClinicalNoteOutcome.NotFound, sign.Outcome);
        Assert.Equal(ClinicalNoteOutcome.NotFound, addendum.Outcome);
    }

    // ── addenda ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Addendum_On_A_Draft_Is_Refused()
    {
        var draft = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).AddAddendumAsync(draft.ClinicalNoteId,
            new AddClinicalNoteAddendumDto { Text = "correction" });

        Assert.Equal(ClinicalNoteOutcome.NoteNotSigned, result.Outcome);
    }

    [Fact]
    public async Task Addendum_On_A_Signed_Note_Appears_In_The_Note_And_The_List()
    {
        var signed = await SignedSoapAsync();

        await using (var db = Context(_clinicA))
        {
            var result = await Service(db, _clinicA).AddAddendumAsync(signed.ClinicalNoteId,
                new AddClinicalNoteAddendumDto { Text = "  تصحيح: pain was 5, not 4  " });

            Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
            Assert.Equal("تصحيح: pain was 5, not 4", result.Value!.Text);
            Assert.Equal("Dana Saleh", result.Value.TherapistName);
        }

        await using var check = Context(_clinicA);
        var service = Service(check, _clinicA);
        var note = await service.GetByIdAsync(signed.ClinicalNoteId);
        var list = await service.GetForPatientAsync(_patientA, null, null, 1, 20);

        var addendum = Assert.Single(note!.Addenda);
        Assert.Equal("تصحيح: pain was 5, not 4", addendum.Text);
        Assert.Equal(1, Assert.Single(list!.Items).AddendaCount);
        // The note itself is untouched.
        Assert.Equal(signed.Version, note.Version);
        Assert.Equal(4, note.PainScore);
    }

    [Fact]
    public async Task Addendum_Text_Is_Required_And_Bounded()
    {
        var signed = await SignedSoapAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var blank = await service.AddAddendumAsync(signed.ClinicalNoteId,
            new AddClinicalNoteAddendumDto { Text = "   " });
        var tooLong = await service.AddAddendumAsync(signed.ClinicalNoteId,
            new AddClinicalNoteAddendumDto { Text = new string('a', 4001) });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, blank.Outcome);
        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, tooLong.Outcome);
        Assert.Empty((await service.GetByIdAsync(signed.ClinicalNoteId))!.Addenda);
    }

    // ── copy forward ─────────────────────────────────────────────────────────

    [Fact]
    public async Task New_Note_From_Previous_Copies_Only_CopyForward_Fields()
    {
        var signed = await SignedSoapAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, CopyFromNoteId = signed.ClinicalNoteId
        });

        Assert.Equal(ClinicalNoteOutcome.Success, result.Outcome);
        var content = result.Value!.Content;
        Assert.Equal(["interventions_provided", "next_session_plan", "treatment_details"],
            content.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("STM quads, 3x10 squats", content.GetProperty("treatment_details").GetString());
        Assert.Equal("progress loading", content.GetProperty("next_session_plan").GetString());
        Assert.Null(result.Value.PainScore);
        Assert.Equal(ClinicalNoteStatus.Draft, result.Value.Status);
    }

    [Fact]
    public async Task Copy_From_Another_Patients_Note_Is_Rejected()
    {
        var signed = await SignedSoapAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_otherPatientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, CopyFromNoteId = signed.ClinicalNoteId
        });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Contains("copyFromNoteId", result.Errors!.Keys);
    }

    [Fact]
    public async Task Copy_From_Another_Clinics_Note_Is_Not_Found()
    {
        var signed = await SignedSoapAsync();

        await using var db = Context(_clinicB);
        var result = await Service(db, _clinicB).CreateAsync(_patientB, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, CopyFromNoteId = signed.ClinicalNoteId
        });

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Copy_From_A_Draft_Is_Rejected()
    {
        var draft = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).CreateAsync(_patientA, new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = Today, CopyFromNoteId = draft.ClinicalNoteId
        });

        Assert.Equal(ClinicalNoteOutcome.ValidationFailed, result.Outcome);
        Assert.Contains("copyFromNoteId", result.Errors!.Keys);
    }

    // ── latest signed ────────────────────────────────────────────────────────

    [Fact]
    public async Task Latest_Signed_Is_Null_Until_A_Note_Is_Signed_Then_The_Newest_Visit()
    {
        await CreateDraftAsync();
        await using (var db = Context(_clinicA))
        {
            var none = await Service(db, _clinicA).GetLatestSignedAsync(_patientA, null);
            Assert.Equal(ClinicalNoteOutcome.Success, none.Outcome);
            Assert.Null(none.Value);
        }

        var older = await SignedSoapAsync(visitDate: Today.AddDays(-10));
        var newer = await SignedSoapAsync(visitDate: Today.AddDays(-2));

        await using var check = Context(_clinicA);
        var service = Service(check, _clinicA);
        var latest = await service.GetLatestSignedAsync(_patientA, ClinicalNoteType.SoapNote);
        var noAssessment = await service.GetLatestSignedAsync(_patientA, ClinicalNoteType.InitialAssessment);

        Assert.Equal(newer.ClinicalNoteId, latest.Value!.ClinicalNoteId);
        Assert.NotEqual(older.ClinicalNoteId, latest.Value.ClinicalNoteId);
        Assert.Null(noAssessment.Value);
    }

    [Fact]
    public async Task Latest_Signed_For_Another_Clinics_Patient_Is_Not_Found()
    {
        await using var db = Context(_clinicA);
        var result = await Service(db, _clinicA).GetLatestSignedAsync(_patientB, null);

        Assert.Equal(ClinicalNoteOutcome.NotFound, result.Outcome);
    }

    // ── delete ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Deleted_Draft_Disappears_From_Get_And_List()
    {
        var created = await CreateDraftAsync();

        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);
        var result = await DeleteCurrentAsync(service, created.ClinicalNoteId);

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
    public void Addendum_On_A_Draft_Is_409_Note_Not_Signed()
    {
        var result = Assert.IsType<ObjectResult>(ClinicalNotesController.ToErrorResult(ClinicalNoteResult<bool>.NotSigned()));
        var problem = Assert.IsType<ProblemDetails>(result.Value);

        Assert.Equal(409, result.StatusCode);
        Assert.Equal("note_not_signed", problem.Extensions["code"]);
    }

    [Fact]
    public void Sign_And_Addendum_Request_Rules()
    {
        Assert.True(new SignClinicalNoteValidator().Validate(new SignClinicalNoteDto { Version = 7 }).IsValid);
        Assert.Equal(["Version"],
            new SignClinicalNoteValidator().Validate(new SignClinicalNoteDto()).Errors.Select(e => e.PropertyName).Order());

        var addendum = new AddClinicalNoteAddendumValidator();
        Assert.True(addendum.Validate(new AddClinicalNoteAddendumDto { Text = "fix" }).IsValid);
        Assert.False(addendum.Validate(new AddClinicalNoteAddendumDto { Text = "" }).IsValid);
        Assert.False(addendum.Validate(new AddClinicalNoteAddendumDto { Text = new string('a', 4001) }).IsValid);
    }

    [Fact]
    public void Create_Request_Rules()
    {
        var validator = new CreateClinicalNoteValidator();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        Assert.True(validator.Validate(new CreateClinicalNoteDto
        {
            NoteType = ClinicalNoteType.SoapNote, VisitDate = today
        }).IsValid);

        var bad = validator.Validate(new CreateClinicalNoteDto { VisitDate = today.AddDays(5) });
        var failed = bad.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("NoteType", failed);
        Assert.Contains("VisitDate", failed);
    }

    [Fact]
    public void Save_Request_Rules()
    {
        var validator = new SaveClinicalNoteDraftValidator();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        Assert.True(validator.Validate(new SaveClinicalNoteDraftDto
        {
            VisitDate = today, Version = 1,
            Content = JsonDocument.Parse("{}").RootElement.Clone()
        }).IsValid);

        var bad = validator.Validate(new SaveClinicalNoteDraftDto
        {
            VisitDate = today, Content = JsonDocument.Parse("[]").RootElement.Clone()
        });
        var failed = bad.Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("Version", failed);
        Assert.Contains("content", failed);
    }
}
