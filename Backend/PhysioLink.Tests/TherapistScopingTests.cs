using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// What a therapist's profile may see and do, over HTTP with real tokens. One clinic with an
// owner and two therapists: Lina, who has one patient, and Basel, whose patient has one of
// everything. Anything of another therapist's answers 404, never 403: a 403 would confirm
// that it exists.
public class TherapistScopingTests : IAsyncLifetime
{
    private const string BaselPin = "593017";

    private SignInFixture _clinic = null!;
    private HttpClient _owner = null!;
    private HttpClient _lina = null!;
    private HttpClient _basel = null!;

    private Therapist _baselRow = null!;
    private Patient _baselsPatient = null!;
    private Patient _unassigned = null!;
    private AppointmentSlot _requestedSlot = null!;
    private AppointmentSlot _bookedSlot = null!;
    private AppointmentSlot _openSlot = null!;
    private Appointment _request = null!;
    private Appointment _booking = null!;
    private Appointment _pastVisit = null!;
    private ExerciseAssignment _assignment = null!;
    private PatientAttachment _attachment = null!;
    private ClinicalNote _draft = null!;
    private ClinicalNote _signed = null!;

    private Guid LinaId => _clinic.Therapist.TherapistId;
    private Guid LinasPatientId => _clinic.Patient.PatientId;
    private Guid BaselId => _baselRow.TherapistId;
    private Guid BaselsPatientId => _baselsPatient.PatientId;

    public async Task InitializeAsync()
    {
        _clinic = await SignInFixture.CreateAsync();
        var clinicId = _clinic.ClinicId;

        _baselRow = new Therapist(clinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        var baselProfile = ClinicProfile.ForTherapist(_baselRow);
        baselProfile.SetSecret(_clinic.Hasher.Hash(baselProfile, BaselPin), mustChange: false);

        await using (var db = _clinic.Db())
        {
            _baselsPatient = AddPatient(db, "Rania", _baselRow.TherapistId);
            _unassigned = AddPatient(db, "Nobody", null);

            _requestedSlot = NewSlot(10, SlotStatus.Requested);
            _bookedSlot = NewSlot(11, SlotStatus.Booked);
            _openSlot = NewSlot(12, SlotStatus.Available);
            _request = NewAppointment(_requestedSlot.ScheduledAt, AppointmentStatus.Requested, _requestedSlot.Id);
            _booking = NewAppointment(_bookedSlot.ScheduledAt, AppointmentStatus.Confirmed, _bookedSlot.Id);
            _pastVisit = NewAppointment(DateTime.UtcNow.AddDays(-30), AppointmentStatus.Completed, null);

            var exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
            _assignment = new ExerciseAssignment("Basel Nasser", BaselsPatientId, exerciseId, 3, 10, 5, 3, null, DateTime.UtcNow.AddDays(-5));
            _attachment = new PatientAttachment(BaselsPatientId, "scan.txt", "text/plain", 3, "abc"u8.ToArray(), null) { ClinicId = clinicId };

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            _draft = new ClinicalNote(BaselsPatientId, BaselId, "Basel Nasser", null, ClinicalNoteType.SoapNote, "soap_note", 1, today) { ClinicId = clinicId };
            _signed = new ClinicalNote(BaselsPatientId, BaselId, "Basel Nasser", null, ClinicalNoteType.SoapNote, "soap_note", 1, today.AddDays(-30)) { ClinicId = clinicId };
            _signed.Sign(BaselId, "Basel Nasser", DateTime.UtcNow.AddDays(-30));

            db.Therapists.Add(_baselRow);
            db.ClinicProfiles.Add(baselProfile);
            db.AppointmentSlots.AddRange(_requestedSlot, _bookedSlot, _openSlot);
            db.Appointments.AddRange(_request, _booking, _pastVisit);
            db.ExerciseAssignments.Add(_assignment);
            db.ExerciseCompletions.Add(new ExerciseCompletion(_assignment.ExerciseAssignmentId, BaselsPatientId, today, 3, DateTime.UtcNow));
            db.PatientAttachments.Add(_attachment);
            db.ClinicalNotes.AddRange(_draft, _signed);
            db.ClinicalNoteAddenda.Add(_signed.AddAddendum(BaselId, "Basel Nasser", "an addition"));
            await db.SaveChangesAsync();
        }

        _owner = _clinic.Client((await _clinic.UnlockAsync(_clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);
        _lina = _clinic.Client((await _clinic.UnlockAsync(_clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);
        _basel = _clinic.Client((await _clinic.UnlockAsync(baselProfile, BaselPin)).AccessToken);
    }

    public async Task DisposeAsync() => await _clinic.DisposeAsync();

    // ── another therapist's patient ──────────────────────────────────────────

    [Fact]
    public async Task AnotherTherapistsPatient_AndEverythingOfTheirs_IsNotFound()
    {
        foreach (var url in PatientReads())
        {
            Assert.Equal((url, HttpStatusCode.NotFound), (url, (await _lina.GetAsync(url)).StatusCode));
            // Their own therapist and the owner do get it, so the 404 isn't a wrong URL.
            Assert.Equal((url, HttpStatusCode.OK), (url, (await _basel.GetAsync(url)).StatusCode));
            Assert.Equal((url, HttpStatusCode.OK), (url, (await _owner.GetAsync(url)).StatusCode));
        }
    }

    [Fact]
    public async Task AnotherTherapistsPatient_CantBeChanged()
    {
        await AssertEveryWriteIsNotFoundAsync(_lina);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task AnotherClinicsStaff_FindNothing()
    {
        await using var elsewhere = await SignInFixture.CreateAsync();
        var owner = elsewhere.Client((await elsewhere.UnlockAsync(elsewhere.Owner, SignInFixture.OwnerPassword)).AccessToken);
        var therapist = elsewhere.Client((await elsewhere.UnlockAsync(elsewhere.TherapistProfile, SignInFixture.Pin)).AccessToken);

        foreach (var client in new[] { owner, therapist })
        {
            foreach (var url in PatientReads().Append(Admin($"therapists/{BaselId}")).Append(Slots(BaselId)))
                Assert.Equal((url, HttpStatusCode.NotFound), (url, (await client.GetAsync(url)).StatusCode));
            Assert.Equal([elsewhere.Patient.PatientId], await IdsAsync(client, "patients?pageSize=100", "patientId"));
            Assert.Equal([elsewhere.Therapist.TherapistId], await IdsAsync(client, "therapists?pageSize=100", "therapistId"));
            Assert.Empty(await IdsAsync(client, "appointments?pageSize=100", "appointmentId"));
        }
        await AssertEveryWriteIsNotFoundAsync(therapist);
        await AssertNothingChangedAsync();
    }

    [Fact]
    public async Task Lists_HoldOnlyTheTherapistsOwn_AndTheOwnersHoldAll()
    {
        Assert.Equal([LinasPatientId], await IdsAsync(_lina, "patients?pageSize=100", "patientId"));
        Assert.Equal([BaselsPatientId], await IdsAsync(_basel, "patients?pageSize=100", "patientId"));
        Assert.Equal(new[] { LinasPatientId, BaselsPatientId, _unassigned.PatientId }.Order(),
            (await IdsAsync(_owner, "patients?pageSize=100", "patientId")).Order());

        // Asking for another therapist's, or searching by name, doesn't widen it.
        Assert.Empty(await IdsAsync(_lina, $"patients?therapistId={BaselId}", "patientId"));
        Assert.Empty(await IdsAsync(_lina, "patients?search=Rania", "patientId"));
        Assert.Empty(await IdsAsync(_lina, "patients?search=Nobody", "patientId"));

        Guid[] basels = [_request.AppointmentId, _booking.AppointmentId, _pastVisit.AppointmentId];
        Assert.Empty(await IdsAsync(_lina, "appointments?pageSize=100", "appointmentId"));
        Assert.Equal(basels.Order(), (await IdsAsync(_basel, "appointments?pageSize=100", "appointmentId")).Order());
        Assert.Equal(basels.Order(), (await IdsAsync(_owner, "appointments?pageSize=100", "appointmentId")).Order());

        Assert.Empty(await IdsAsync(_lina, "appointments/history", "appointmentId"));
        Assert.Equal([_pastVisit.AppointmentId], await IdsAsync(_basel, "appointments/history", "appointmentId"));

        Assert.Empty(await IdsAsync(_lina, "appointments/requests", "appointmentId"));
        Assert.Empty(await IdsAsync(_lina, $"appointments/requests?therapistId={BaselId}", "appointmentId"));
        Assert.Equal([_request.AppointmentId], await IdsAsync(_basel, "appointments/requests", "appointmentId"));
        Assert.Equal([_request.AppointmentId], await IdsAsync(_owner, "appointments/requests", "appointmentId"));

        Assert.Equal([LinaId], await IdsAsync(_lina, "therapists?pageSize=100", "therapistId"));
        Assert.Equal(new[] { LinaId, BaselId }.Order(), (await IdsAsync(_owner, "therapists?pageSize=100", "therapistId")).Order());

        // The library is for everyone.
        Assert.NotEmpty(await IdsAsync(_lina, "exercises", "exerciseId"));
    }

    [Fact]
    public async Task CalendarColours_AreTheSameForEveryone_AndANewTherapistChangesNone()
    {
        var before = await ColoursAsync(_owner);
        Assert.Equal([0, 1], before.Values.Order());
        // A therapist's list holds only themselves, with the colour the owner sees.
        Assert.Equal(before[LinaId], Assert.Single(await ColoursAsync(_lina)).Value);
        Assert.Equal(before[BaselId], Assert.Single(await ColoursAsync(_basel)).Value);

        // Aaron comes first by name, but joined last.
        var newcomer = new Therapist(_clinic.ClinicId, "Aaron", "New", $"aaron.{Guid.NewGuid():N}@example.test", "+970599400009", "Test", isActive: true);
        await using (var db = _clinic.Db())
        {
            db.Therapists.Add(newcomer);
            await db.SaveChangesAsync();
        }

        var after = await ColoursAsync(_owner);
        Assert.Equal(before[LinaId], after[LinaId]);
        Assert.Equal(before[BaselId], after[BaselId]);
        Assert.Equal(2, after[newcomer.TherapistId]);
    }

    private static async Task<Dictionary<Guid, int>> ColoursAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<JsonElement>(Admin("therapists?pageSize=100"));
        return page.GetProperty("items").EnumerateArray()
            .ToDictionary(t => t.GetProperty("therapistId").GetGuid(), t => t.GetProperty("colorIndex").GetInt32());
    }

    [Fact]
    public async Task APatientWithoutATherapist_IsTheOwnersOnly()
    {
        var url = Admin($"patients/{_unassigned.PatientId}");
        Assert.Equal(HttpStatusCode.NotFound, (await _lina.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _basel.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _owner.GetAsync(url)).StatusCode);
    }

    // ── creating and editing patients ────────────────────────────────────────

    [Fact]
    public async Task ATherapistsNewPatient_IsTheirOwn_WhateverTheRequestSays()
    {
        foreach (var asked in new Guid?[] { null, BaselId, Guid.NewGuid() })
        {
            var created = await JsonAsync(await _lina.PostAsJsonAsync(Admin("patients"), PatientBody(NewUsername(), asked)));
            var id = created.GetProperty("patientId").GetGuid();
            Assert.Equal(LinaId, await TherapistOfAsync(id));
            Assert.Equal(HttpStatusCode.OK, (await _lina.GetAsync(Admin($"patients/{id}"))).StatusCode);
        }
    }

    [Fact]
    public async Task OnlyTheOwner_MovesAPatientToAnotherTherapist()
    {
        var url = Admin($"patients/{LinasPatientId}");
        foreach (var asked in new Guid?[] { null, BaselId })
        {
            var edited = await _lina.PutAsJsonAsync(url, PatientBody(_clinic.Patient.Username, asked, diagnosis: "Changed"));
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
            Assert.Equal(LinaId, await TherapistOfAsync(LinasPatientId));
        }
        Assert.Equal("Changed", (await JsonAsync(await _lina.GetAsync(url))).GetProperty("diagnosis").GetString());

        Assert.Equal(HttpStatusCode.OK, (await _owner.PutAsJsonAsync(url, PatientBody(_clinic.Patient.Username, BaselId))).StatusCode);
        Assert.Equal(BaselId, await TherapistOfAsync(LinasPatientId));
    }

    // ── schedule and booking ─────────────────────────────────────────────────

    [Fact]
    public async Task ATherapist_ManagesOnlyTheirOwnSchedule()
    {
        var hour = Uri.EscapeDataString(At(13).ToString("O"));
        foreach (var url in new[] { Slots(BaselId), $"{Slots(BaselId)}/available" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _lina.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await _owner.GetAsync(url)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await _lina.PostAsJsonAsync(Slots(BaselId), new { scheduledAt = At(13) })).StatusCode);
        // Free or taken, it's the same 404: "taken" would say something about it.
        foreach (var slot in new[] { _openSlot, _bookedSlot })
            Assert.Equal(HttpStatusCode.NotFound,
                (await _lina.DeleteAsync($"{Slots(BaselId)}?scheduledAt={Uri.EscapeDataString(slot.ScheduledAt.ToString("O"))}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _lina.PostAsJsonAsync(Slots(LinaId), new { scheduledAt = At(13) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _lina.GetAsync(Slots(LinaId))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _lina.DeleteAsync($"{Slots(LinaId)}?scheduledAt={hour}")).StatusCode);
    }

    [Fact]
    public async Task ATherapist_BooksOnlyTheirOwnPatient_IntoTheirOwnSlot()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await BookAsync(_lina, BaselsPatientId, _clinic.Slot.Id)).StatusCode);

        // Another therapist's slot reads the same as one that doesn't exist.
        var theirs = await BookAsync(_lina, LinasPatientId, _openSlot.Id);
        var none = await BookAsync(_lina, LinasPatientId, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Conflict, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal(await none.Content.ReadAsStringAsync(), await theirs.Content.ReadAsStringAsync());
        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(_openSlot));

        Assert.Equal(HttpStatusCode.Created, (await BookAsync(_lina, LinasPatientId, _clinic.Slot.Id)).StatusCode);
        Assert.Equal(SlotStatus.Booked, await SlotStatusAsync(_clinic.Slot));

        // The owner isn't limited to the patient's therapist.
        Assert.Equal(HttpStatusCode.Created, (await BookAsync(_owner, LinasPatientId, _openSlot.Id)).StatusCode);
    }

    [Fact]
    public async Task WithoutASlot_ATherapistBooksForThemselves()
    {
        var created = await JsonAsync(await _lina.PostAsJsonAsync(Admin("appointments"),
            new { title = "Visit", patientId = LinasPatientId, therapistName = "Basel Nasser", appointmentTime = At(15) }));

        await using var db = _clinic.Db();
        var id = created.GetProperty("appointmentId").GetGuid();
        Assert.Equal(LinaId, await db.Appointments.Where(a => a.AppointmentId == id).Select(a => a.TherapistId).SingleAsync());
    }

    // ── the patient moves to another therapist ───────────────────────────────

    [Fact]
    public async Task AfterAMove_TheNewTherapistHasTheHistory_AndTheOldOneNothing()
    {
        await MoveBaselsPatientToLinaAsync();

        foreach (var url in PatientReads())
        {
            Assert.Equal((url, HttpStatusCode.OK), (url, (await _lina.GetAsync(url)).StatusCode));
            Assert.Equal((url, HttpStatusCode.NotFound), (url, (await _basel.GetAsync(url)).StatusCode));
        }

        Guid[] moved = [_request.AppointmentId, _booking.AppointmentId, _pastVisit.AppointmentId];
        Assert.Equal(moved.Order(), (await IdsAsync(_lina, "appointments?pageSize=100", "appointmentId")).Order());
        Assert.Equal([_request.AppointmentId], await IdsAsync(_lina, "appointments/requests", "appointmentId"));
        var patient = await JsonAsync(await _lina.GetAsync(Admin($"patients/{BaselsPatientId}")));
        Assert.Equal(3, patient.GetProperty("appointments").GetArrayLength());
        Assert.Equal(1, patient.GetProperty("exercises").GetArrayLength());
        // Old records still say who treated them.
        Assert.All(patient.GetProperty("appointments").EnumerateArray(),
            a => Assert.Equal("Basel Nasser", a.GetProperty("therapistName").GetString()));

        Assert.Empty(await IdsAsync(_basel, "patients", "patientId"));
        Assert.Empty(await IdsAsync(_basel, "appointments", "appointmentId"));
        Assert.Empty(await IdsAsync(_basel, "appointments/requests", "appointmentId"));
        await AssertEveryWriteIsNotFoundAsync(_basel);

        // The booked hour stays taken in the old therapist's schedule.
        Assert.Equal(HttpStatusCode.Conflict,
            (await _basel.DeleteAsync($"{Slots(BaselId)}?scheduledAt={Uri.EscapeDataString(_bookedSlot.ScheduledAt.ToString("O"))}")).StatusCode);
    }

    [Fact]
    public async Task AfterAMove_TheNewTherapistFinishesTheDraft()
    {
        await MoveBaselsPatientToLinaAsync();
        var url = Admin($"clinical-notes/{_draft.ClinicalNoteId}");
        var note = await JsonAsync(await _lina.GetAsync(url));
        Assert.Equal(BaselId, note.GetProperty("therapistId").GetGuid());
        Assert.Equal(LinaId, note.GetProperty("actingTherapistId").GetGuid());

        // The therapist comes from the token. One in the body is ignored.
        var saved = await _lina.PutAsJsonAsync(url, new
        {
            therapistId = BaselId, visitDate = DateOnly.FromDateTime(DateTime.UtcNow),
            content = new { }, version = note.GetProperty("version").GetUInt32()
        });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(LinaId, (await JsonAsync(await _lina.GetAsync(url))).GetProperty("therapistId").GetGuid());
        Assert.Equal(BaselId, (await JsonAsync(await _lina.GetAsync(Admin($"clinical-notes/{_signed.ClinicalNoteId}"))))
            .GetProperty("therapistId").GetGuid());
    }

    // The bookings stay in the old therapist's slots, and those must follow the decision.
    [Fact]
    public async Task AfterAMove_AcceptingRejectingAndCancelling_UpdateTheOldTherapistsSlot()
    {
        await MoveBaselsPatientToLinaAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await _lina.PutAsync(Admin($"appointments/{_request.AppointmentId}/accept"), null)).StatusCode);
        Assert.Equal(SlotStatus.Booked, await SlotStatusAsync(_requestedSlot));

        Assert.Equal(HttpStatusCode.NoContent, (await _lina.PutAsync(Admin($"appointments/{_booking.AppointmentId}/cancel"), null)).StatusCode);
        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(_bookedSlot));

        var (slot, request) = await AddRequestAsync(BaselId, 14);
        Assert.Equal(HttpStatusCode.NoContent, (await _lina.PutAsync(Admin($"appointments/{request.AppointmentId}/reject"), null)).StatusCode);
        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(slot));
    }

    // A moved patient asks to move their old booking into the new therapist's schedule.
    [Fact]
    public async Task AfterAMove_AcceptingAReschedule_FreesTheOldTherapistsSlot()
    {
        await MoveBaselsPatientToLinaAsync();
        var (slot, request) = await AddRequestAsync(LinaId, 14, reschedules: _booking.AppointmentId);

        Assert.Equal(HttpStatusCode.NoContent, (await _lina.PutAsync(Admin($"appointments/{request.AppointmentId}/accept"), null)).StatusCode);

        Assert.Equal(SlotStatus.Booked, await SlotStatusAsync(slot));
        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(_bookedSlot));
    }

    [Fact]
    public async Task AfterAMove_AnExpiredRequest_FreesTheOldTherapistsSlot()
    {
        await MoveBaselsPatientToLinaAsync();
        await using (var db = _clinic.Db())
            await db.Appointments.Where(a => a.AppointmentId == _request.AppointmentId)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, DateTime.UtcNow.AddHours(-49)));

        Assert.Empty(await IdsAsync(_lina, "appointments/requests", "appointmentId"));

        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(_requestedSlot));
    }

    // A cancelled booking keeps pointing at its slot. Editing it back to confirmed makes the
    // slot visible to the new therapist again while it is free: still not theirs to book.
    [Fact]
    public async Task AfterAMove_TheOldTherapistsFreedSlot_CantBeBooked()
    {
        await MoveBaselsPatientToLinaAsync();
        await _lina.PutAsync(Admin($"appointments/{_booking.AppointmentId}/cancel"), null);
        Assert.Equal(HttpStatusCode.OK, (await _lina.PutAsJsonAsync(Admin($"appointments/{_booking.AppointmentId}"),
            new { title = "Visit", status = "Confirmed" })).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await BookAsync(_lina, BaselsPatientId, _bookedSlot.Id)).StatusCode);

        Assert.Equal(SlotStatus.Available, await SlotStatusAsync(_bookedSlot));
    }

    // ── the query filters themselves ─────────────────────────────────────────

    // One compiled model serves every request (docs/tenancy-leak-query-filter.md), so the
    // scope must come from the context that runs the query, whoever came first.
    [Fact]
    public async Task EveryContextOnTheSharedModel_HasItsOwnScope()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options;
        async Task<string> CountsAsync(FakeClinicService signedIn)
        {
            await using var db = new PhysioLinkDbContext(options, signedIn);
            return string.Join(" ", new[]
            {
                await db.Patients.CountAsync(),
                await db.Appointments.CountAsync(),
                await db.AppointmentSlots.CountAsync(),
                await db.ClinicalNotes.CountAsync(),
                await db.ClinicalNoteAddenda.CountAsync(),
                await db.PatientAttachments.CountAsync(),
                await db.ExerciseAssignments.CountAsync(a => a.PatientId == BaselsPatientId),
                await db.ExerciseCompletions.CountAsync(c => c.PatientId == BaselsPatientId),
            });
        }

        var lina = new FakeClinicService(_clinic.ClinicId, LinaId);
        Assert.Equal("1 0 1 0 0 0 0 0", await CountsAsync(lina));
        Assert.Equal("1 3 3 2 1 1 1 1", await CountsAsync(new FakeClinicService(_clinic.ClinicId, BaselId)));
        Assert.Equal("3 3 4 2 1 1 1 1", await CountsAsync(new FakeClinicService(_clinic.ClinicId, role: ProfileRoles.Owner)));
        Assert.Equal("3 3 4 2 1 1 1 1", await CountsAsync(new FakeClinicService(_clinic.ClinicId, role: UserRoles.Patient)));
        Assert.Equal("1 0 1 0 0 0 0 0", await CountsAsync(lina));

        // A therapist token without its therapist, and a role nobody has decided on: nothing.
        Assert.Equal("0 0 0 0 0 0 0 0", await CountsAsync(new FakeClinicService(_clinic.ClinicId, role: ProfileRoles.Therapist)));
        Assert.Equal("0 0 0 0 0 0 0 0", await CountsAsync(new FakeClinicService(_clinic.ClinicId, role: "Staff")));
    }

    // A new kind of patient record must join the list in PhysioLinkDbContext.
    [Fact]
    public void EveryEntityOfAPatient_HasATherapistFilter()
    {
        using var db = _clinic.Db();
        var ofAPatient = db.Model.GetEntityTypes()
            .Where(t => t.FindProperty("PatientId") != null)
            .ToList();

        Assert.True(ofAPatient.Count >= 6, $"Only {ofAPatient.Count} found.");
        Assert.All(ofAPatient, t => Assert.Contains("_therapistScope", t.GetQueryFilter()?.ToString() ?? t.ClrType.Name));
    }

    // The SQL always carries the therapist condition, behind a parameter that switches it off.
    // Postgres must then plan the query without it, so nobody else pays for it.
    [Fact]
    public async Task ForEveryoneElse_TheFilterCostsNothing()
    {
        async Task<string[]> PlansAsync(FakeClinicService signedIn)
        {
            await using var db = new PhysioLinkDbContext(
                new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options, signedIn);
            await db.Database.OpenConnectionAsync();
            return
            [
                await PlanAsync(db.Appointments.Select(a => a.AppointmentId)),
                await PlanAsync(db.AppointmentSlots.Select(s => s.Id)),
                await PlanAsync(db.ExerciseAssignments.Select(a => a.ExerciseAssignmentId)),
                await PlanAsync(db.ExerciseCompletions.Select(c => c.ExerciseCompletionId)),
                await PlanAsync(db.PatientAttachments.Select(a => a.PatientAttachmentId)),
                await PlanAsync(db.ClinicalNotes.Select(n => n.ClinicalNoteId)),
                await PlanAsync(db.ClinicalNoteAddenda.Select(a => a.ClinicalNoteAddendumId)),
            ];
        }

        // For a therapist each plan does look at the patients, so the check below means something.
        Assert.All(await PlansAsync(new FakeClinicService(_clinic.ClinicId, LinaId)), plan => Assert.Contains("\"Patients\"", plan));
        foreach (var role in new[] { null, ProfileRoles.Owner, UserRoles.Patient })
            Assert.All(await PlansAsync(new FakeClinicService(_clinic.ClinicId, role: role)), plan => Assert.DoesNotContain("\"Patients\"", plan));
    }

    private static async Task<string> PlanAsync<T>(IQueryable<T> query)
    {
        await using var command = query.CreateDbCommand();
        command.CommandText = "EXPLAIN " + command.CommandText;
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync())
            lines.Add(reader.GetString(0));
        return string.Join('\n', lines);
    }

    // Why the filters don't use the Patient navigation: it would drop these.
    [Fact]
    public async Task TheOwner_StillSeesADeletedPatientsAppointments()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await _owner.DeleteAsync(Admin($"patients/{BaselsPatientId}"))).StatusCode);

        Assert.Equal(3, (await IdsAsync(_owner, "appointments?pageSize=100", "appointmentId")).Count);
        Assert.Empty(await IdsAsync(_basel, "appointments?pageSize=100", "appointmentId"));
    }

    // The dashboard is the owner's, but its cache must not mix profiles either way.
    [Fact]
    public async Task DashboardNumbers_AreCachedPerProfile()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        async Task<(int Patients, int Busy)> CountsAsync(FakeClinicService signedIn)
        {
            await using var db = new PhysioLinkDbContext(
                new DbContextOptionsBuilder<PhysioLinkDbContext>().UseNpgsql(TestDb.ConnectionString).Options, signedIn);
            var service = new AdminDashboardService(db, cache, signedIn);
            return ((await service.GetAsync()).PatientCount, (await service.GetInsightsAsync()).PatientsWithExercises);
        }

        Assert.Equal((3, 1), await CountsAsync(new FakeClinicService(_clinic.ClinicId, role: ProfileRoles.Owner, profileId: _clinic.Owner.ClinicProfileId)));
        Assert.Equal((1, 0), await CountsAsync(new FakeClinicService(_clinic.ClinicId, LinaId, profileId: _clinic.TherapistProfile.ClinicProfileId)));
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static string Admin(string path) => $"api/v1/admin/{path}";
    private static string Slots(Guid therapistId) => Admin($"therapists/{therapistId}/slots");
    private static DateTime At(int hour) => DateTime.UtcNow.Date.AddDays(3).AddHours(hour - 4); // 9-15 local, all year
    private static string NewUsername() => $"scope.{Guid.NewGuid().ToString("N")[..12]}";

    // One of everything Basel's patient has.
    private string[] PatientReads() =>
    [
        Admin($"patients/{BaselsPatientId}"),
        Admin($"patients/{BaselsPatientId}/progress"),
        Admin($"patients/{BaselsPatientId}/attachments"),
        Admin($"patients/{BaselsPatientId}/attachments/{_attachment.PatientAttachmentId}/download"),
        Admin($"patients/{BaselsPatientId}/assignments"),
        Admin($"patients/{BaselsPatientId}/clinical-notes"),
        Admin($"patients/{BaselsPatientId}/clinical-notes/latest-signed"),
        Admin($"assignments/{_assignment.ExerciseAssignmentId}"),
        Admin($"appointments/{_request.AppointmentId}"),
        Admin($"appointments/{_booking.AppointmentId}"),
        Admin($"appointments/{_pastVisit.AppointmentId}"),
        Admin($"clinical-notes/{_draft.ClinicalNoteId}"),
        Admin($"clinical-notes/{_signed.ClinicalNoteId}"),
    ];

    // Every way a therapist could change Basel's patient, with requests that would succeed
    // for the patient's own therapist.
    private async Task AssertEveryWriteIsNotFoundAsync(HttpClient client)
    {
        var assignment = new
        {
            exerciseId = _assignment.ExerciseId, therapistName = "x", sets = 1, reps = 1, durationMinutes = 1,
            frequencyPerWeek = 1, status = "Paused"
        };
        var note = new
        {
            noteType = "SoapNote", visitDate = DateOnly.FromDateTime(DateTime.UtcNow), content = new { },
            version = _draft.Version, text = "x"
        };
        var patient = $"patients/{BaselsPatientId}";
        var draft = $"clinical-notes/{_draft.ClinicalNoteId}";
        (HttpMethod Method, string Path, object? Body)[] writes =
        [
            (HttpMethod.Put, patient, PatientBody(_baselsPatient.Username, LinaId, "Hijacked")),
            (HttpMethod.Put, $"{patient}/active", new { isActive = false }),
            (HttpMethod.Post, $"{patient}/attachments", "file"),
            (HttpMethod.Delete, $"{patient}/attachments/{_attachment.PatientAttachmentId}", null),
            (HttpMethod.Post, $"{patient}/assignments", assignment),
            (HttpMethod.Post, $"{patient}/exercise-reminder", null),
            (HttpMethod.Put, $"assignments/{_assignment.ExerciseAssignmentId}", assignment),
            (HttpMethod.Delete, $"assignments/{_assignment.ExerciseAssignmentId}", null),
            (HttpMethod.Post, "appointments", new { title = "x", patientId = BaselsPatientId, appointmentTime = At(15) }),
            (HttpMethod.Put, $"appointments/{_booking.AppointmentId}", new { title = "Hijacked", status = "Confirmed" }),
            (HttpMethod.Put, $"appointments/{_request.AppointmentId}/accept", null),
            (HttpMethod.Put, $"appointments/{_request.AppointmentId}/reject", null),
            (HttpMethod.Put, $"appointments/{_booking.AppointmentId}/cancel", null),
            (HttpMethod.Delete, $"appointments/{_booking.AppointmentId}", null),
            (HttpMethod.Post, $"{patient}/clinical-notes", note),
            (HttpMethod.Put, draft, note),
            (HttpMethod.Post, $"{draft}/sign", note),
            (HttpMethod.Delete, $"{draft}?version={_draft.Version}", null),
            (HttpMethod.Post, $"clinical-notes/{_signed.ClinicalNoteId}/addenda", note),
        ];

        foreach (var (method, path, body) in writes)
        {
            using var request = new HttpRequestMessage(method, Admin(path));
            request.Content = body switch
            {
                null => null,
                "file" => TextFile(),
                _ => JsonContent.Create(body)
            };
            using var response = await client.SendAsync(request);
            Assert.Equal((method, path, HttpStatusCode.NotFound), (method, path, response.StatusCode));
        }
    }

    private async Task AssertNothingChangedAsync()
    {
        await using var db = _clinic.Db();
        var patient = await db.Patients.SingleAsync(p => p.PatientId == BaselsPatientId);
        Assert.Equal((BaselId, "Test fixture", true), (patient.TherapistId, patient.Diagnosis, patient.IsActive));
        Assert.Equal(3, await db.Appointments.CountAsync());
        var booking = await db.Appointments.SingleAsync(a => a.AppointmentId == _booking.AppointmentId);
        Assert.Equal((AppointmentStatus.Confirmed, "Visit"), (booking.Status, booking.Title));
        Assert.Equal(AssignmentStatus.Active, (await db.ExerciseAssignments.SingleAsync(a => a.PatientId == BaselsPatientId)).Status);
        Assert.Equal(1, await db.PatientAttachments.CountAsync());
        Assert.Equal(1, await db.ClinicalNoteAddenda.CountAsync());
        Assert.Equal(2, await db.ClinicalNotes.CountAsync());
        Assert.Equal(_draft.Version, (await db.ClinicalNotes.SingleAsync(n => n.ClinicalNoteId == _draft.ClinicalNoteId)).Version);
        Assert.Equal(SlotStatus.Requested, await SlotStatusAsync(_requestedSlot));
        Assert.Equal(SlotStatus.Booked, await SlotStatusAsync(_bookedSlot));
    }

    // As the owner does it: the patient edit form.
    private async Task MoveBaselsPatientToLinaAsync()
    {
        var moved = await _owner.PutAsJsonAsync(Admin($"patients/{BaselsPatientId}"), PatientBody(_baselsPatient.Username, LinaId));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
    }

    private async Task<(AppointmentSlot Slot, Appointment Request)> AddRequestAsync(Guid therapistId, int hour, Guid? reschedules = null)
    {
        var slot = NewSlot(hour, SlotStatus.Requested);
        slot.TherapistId = therapistId;
        var request = NewAppointment(slot.ScheduledAt, AppointmentStatus.Requested, slot.Id);
        request.TherapistId = therapistId;
        request.RescheduleOfAppointmentId = reschedules;

        await using var db = _clinic.Db();
        db.AppointmentSlots.Add(slot);
        db.Appointments.Add(request);
        await db.SaveChangesAsync();
        return (slot, request);
    }

    private static object PatientBody(string username, Guid? therapistId, string diagnosis = "Test fixture") => new
    {
        firstName = "Rania", lastName = "Test", username, phoneNumber = "+970599400004", diagnosis, isActive = true, therapistId
    };

    private static MultipartFormDataContent TextFile()
    {
        var file = new ByteArrayContent("abc"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        return new MultipartFormDataContent { { file, "file", "x.txt" } };
    }

    private static Task<HttpResponseMessage> BookAsync(HttpClient client, Guid patientId, Guid slotId) =>
        client.PostAsJsonAsync(Admin("appointments"), new { title = "Visit", patientId, slotId });

    private async Task<Guid?> TherapistOfAsync(Guid patientId)
    {
        await using var db = _clinic.Db();
        return await db.Patients.Where(p => p.PatientId == patientId).Select(p => p.TherapistId).SingleAsync();
    }

    private async Task<SlotStatus> SlotStatusAsync(AppointmentSlot slot)
    {
        await using var db = _clinic.Db();
        return await db.AppointmentSlots.Where(s => s.Id == slot.Id).Select(s => s.Status).SingleAsync();
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // The ids in a list endpoint's answer. For a paged one, the total has to agree.
    private static async Task<List<Guid>> IdsAsync(HttpClient client, string path, string idName)
    {
        var json = await JsonAsync(await client.GetAsync(Admin(path)));
        var items = json.ValueKind == JsonValueKind.Array ? json : json.GetProperty("items");
        var ids = items.EnumerateArray().Select(i => i.GetProperty(idName).GetGuid()).ToList();
        if (json.ValueKind == JsonValueKind.Object)
            Assert.Equal(ids.Count, json.GetProperty("totalRecordCount").GetInt32());
        return ids;
    }

    private Patient AddPatient(PhysioLinkDbContext db, string firstName, Guid? therapistId)
    {
        var user = new ApplicationUser(firstName, "Test", null, "not-a-real-hash", UserRoles.Patient, _clinic.ClinicId) { Username = NewUsername() };
        var patient = new Patient(firstName, "Test", "+970599400004", user.ApplicationUserId, user.Username, null, "Test fixture")
        {
            ClinicId = _clinic.ClinicId,
            TherapistId = therapistId
        };
        db.Users.Add(user);
        db.Patients.Add(patient);
        return patient;
    }

    private AppointmentSlot NewSlot(int hour, SlotStatus status) => new()
    {
        ClinicId = _clinic.ClinicId, TherapistId = BaselId, ScheduledAt = At(hour), Status = status
    };

    private Appointment NewAppointment(DateTime at, AppointmentStatus status, Guid? slotId) => new()
    {
        ClinicId = _clinic.ClinicId,
        PatientId = BaselsPatientId,
        TherapistId = BaselId,
        TherapistName = "Basel Nasser",
        Title = "Visit",
        AppointmentTime = at,
        AppointmentSlotId = slotId,
        Status = status
    };
}
