using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.Assistant;
using PhysioLink.Application.Common;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests.Assistant;

// What the assistant's tools can see, through the real endpoint and database with real
// profile tokens. Only the model is fake.
public class AssistantScopingTests
{
    private const string BaselPin = "593017";

    [Fact]
    public async Task GetAppointments_ShowsATherapistOnlyTheirOwn_AndTheOwnerAll()
    {
        // Lina and her patient "Sign In" come with the fixture. Basel and Rania are added here.
        await using var clinic = await SignInFixture.CreateAsync();
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(3));

        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        var baselProfile = ClinicProfile.ForTherapist(basel);
        baselProfile.SetSecret(clinic.Hasher.Hash(baselProfile, BaselPin), mustChange: false);

        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            db.ClinicProfiles.Add(baselProfile);
            var rania = AddPatient(db, clinic, "Rania", basel);
            db.Appointments.AddRange(
                Visit(clinic, clinic.Patient, clinic.Therapist, day, 10),
                Visit(clinic, rania, basel, day, 11),
                Visit(clinic, rania, basel, day, 12));
            await db.SaveChangesAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var baselSession = await clinic.UnlockAsync(baselProfile, BaselPin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        Assert.Equal(["Sign In"], PatientsIn(await ToolResultAsync(clinic, lina.AccessToken, day)));
        Assert.Equal(["Rania Test", "Rania Test"], PatientsIn(await ToolResultAsync(clinic, baselSession.AccessToken, day)));
        // The control: all three are there to be seen, so the two above really were narrowed.
        Assert.Equal(["Sign In", "Rania Test", "Rania Test"], PatientsIn(await ToolResultAsync(clinic, owner.AccessToken, day)));
    }

    [Fact]
    public async Task GetAppointments_NeverShowsAnotherClinicsAppointments()
    {
        await using var ours = await SignInFixture.CreateAsync();
        await using var theirs = await SignInFixture.CreateAsync();
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(3));

        // Only the other clinic has anything that day.
        await using (var db = theirs.Db())
        {
            var rania = AddPatient(db, theirs, "Rania", theirs.Therapist);
            db.Appointments.Add(Visit(theirs, rania, theirs.Therapist, day, 10));
            await db.SaveChangesAsync();
        }

        var theirTherapist = await theirs.UnlockAsync(theirs.TherapistProfile, SignInFixture.Pin);
        var ourTherapist = await ours.UnlockAsync(ours.TherapistProfile, SignInFixture.Pin);
        var ourOwner = await ours.UnlockAsync(ours.Owner, SignInFixture.OwnerPassword);

        // The control: the appointment is there, and its own therapist sees it.
        Assert.Equal(["Rania Test"], PatientsIn(await ToolResultAsync(theirs, theirTherapist.AccessToken, day)));

        // The owner is the case that matters: no therapist filter narrows them, so only the
        // clinic scoping keeps the other clinic out.
        foreach (var session in new[] { ourOwner, ourTherapist })
        {
            var result = await ToolResultAsync(ours, session.AccessToken, day);
            Assert.DoesNotContain("Rania", result);
            Assert.Equal("""{"total":0,"appointments":[]}""", result);
        }
    }

    [Fact]
    public async Task SearchPatients_FindsATherapistOnlyTheirOwnPatients_AndTheOwnerAll()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        var baselProfile = ClinicProfile.ForTherapist(basel);
        baselProfile.SetSecret(clinic.Hasher.Hash(baselProfile, BaselPin), mustChange: false);
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            db.ClinicProfiles.Add(baselProfile);
            AddPatient(db, clinic, "Rania", basel);
            await db.SaveChangesAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var baselSession = await clinic.UnlockAsync(baselProfile, BaselPin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        // Rania is Basel's: Lina's search can't find her, even by another spelling.
        Assert.Empty(FoundIn(await SearchAsync(clinic, lina.AccessToken, "Rania")));
        Assert.Empty(FoundIn(await SearchAsync(clinic, lina.AccessToken, "رانيا")));
        Assert.Equal(["Rania Test"], FoundIn(await SearchAsync(clinic, baselSession.AccessToken, "Rania")));
        // The control, and the other script: the owner finds her.
        Assert.Equal(["Rania Test"], FoundIn(await SearchAsync(clinic, owner.AccessToken, "رانيا")));
    }

    [Fact]
    public async Task SearchPatients_NeverFindsAnotherClinicsPatients()
    {
        await using var ours = await SignInFixture.CreateAsync();
        await using var theirs = await SignInFixture.CreateAsync();
        await using (var db = theirs.Db())
        {
            AddPatient(db, theirs, "Rania", theirs.Therapist);
            await db.SaveChangesAsync();
        }

        var theirTherapist = await theirs.UnlockAsync(theirs.TherapistProfile, SignInFixture.Pin);
        var ourOwner = await ours.UnlockAsync(ours.Owner, SignInFixture.OwnerPassword);

        Assert.Equal(["Rania Test"], FoundIn(await SearchAsync(theirs, theirTherapist.AccessToken, "Rania")));
        var result = await SearchAsync(ours, ourOwner.AccessToken, "Rania");
        Assert.DoesNotContain("Rania", result);
        Assert.Equal("""{"match":"None","total":0,"patients":[]}""", result);
    }

    [Fact]
    public async Task ProgressAndRequests_ShowATherapistOnlyTheirOwnPatients()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(3));

        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        Patient rania;
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            rania = AddPatient(db, clinic, "Rania", basel);
            var request = Visit(clinic, rania, basel, day, 11);
            request.Status = AppointmentStatus.Requested;
            db.Appointments.Add(request);
            await db.SaveChangesAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        // Rania is Basel's: Lina gets "not found" for her progress and doesn't see her request.
        var progress = new { patientId = rania.PatientId };
        Assert.StartsWith("Error: no patient", await ToolResultAsync(clinic, lina.AccessToken, "get_patient_progress", progress));
        Assert.Contains("\"total\":0", await ToolResultAsync(clinic, lina.AccessToken, "list_appointment_requests", new { }));

        // The control: the owner sees both.
        Assert.Contains("\"thisWeek\"", await ToolResultAsync(clinic, owner.AccessToken, "get_patient_progress", progress));
        var requests = await ToolResultAsync(clinic, owner.AccessToken, "list_appointment_requests", new { });
        Assert.Contains("\"total\":1", requests);
        Assert.Contains("Rania Test", requests);
    }

    [Fact]
    public async Task ProposeAssignment_RefusesAnotherTherapistsPatient_AndTheOwnerGetsACard()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        Patient rania;
        Guid exerciseId;
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            rania = AddPatient(db, clinic, "Rania", basel);
            await db.SaveChangesAsync();
            // The library is shared by every clinic: read one, never add one.
            exerciseId = await db.Exercises.Select(e => e.ExerciseId).FirstAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var proposal = new { patientId = rania.PatientId, exerciseId, sets = 3, reps = 10 };

        // Rania is Basel's: Lina's Sina is told "no patient" and the reply has no card.
        var (refused, linaReply) = await AskAsync(clinic, lina.AccessToken, "propose_assignment", proposal);
        Assert.StartsWith("Error: no patient", refused);
        Assert.Contains("\"proposals\":[]", linaReply);

        // The owner gets the card, and nothing is saved until someone confirms it.
        var (proposed, ownerReply) = await AskAsync(clinic, owner.AccessToken, "propose_assignment", proposal);
        Assert.Contains("\"proposed\":true", proposed);
        using var json = JsonDocument.Parse(ownerReply);
        var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
        Assert.Equal("assignment", card.GetProperty("kind").GetString());
        Assert.Equal(rania.PatientId, card.GetProperty("patientId").GetGuid());
        Assert.Equal("Rania Test", card.GetProperty("patientName").GetString());
        Assert.Equal("Basel Nasser", card.GetProperty("therapistName").GetString());
        await using (var db = clinic.Db())
            Assert.False(await db.ExerciseAssignments.AnyAsync(a => a.PatientId == rania.PatientId));
    }

    [Fact]
    public async Task RequestCards_RefuseAnotherTherapistsPatient_AndTheOwnerGetsThem()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(3));
        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        Appointment request;
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            var rania = AddPatient(db, clinic, "Rania", basel);
            request = Visit(clinic, rania, basel, day, 11);
            request.Status = AppointmentStatus.Requested;
            db.Appointments.Add(request);
            await db.SaveChangesAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var decision = new { appointmentId = request.AppointmentId, decision = "accept" };

        // Rania is Basel's: Lina's Sina gets no queue card and is told the request isn't there.
        var (_, linaList) = await AskAsync(clinic, lina.AccessToken, "list_appointment_requests", new { });
        Assert.Contains("\"proposals\":[]", linaList);
        var (refused, linaReply) = await AskAsync(clinic, lina.AccessToken, "propose_request_decision", decision);
        Assert.StartsWith("Error: no pending request", refused);
        Assert.Contains("\"proposals\":[]", linaReply);

        // The owner gets the queue and the card, and the request is still waiting for a tap.
        var (_, ownerList) = await AskAsync(clinic, owner.AccessToken, "list_appointment_requests", new { });
        using (var json = JsonDocument.Parse(ownerList))
        {
            var queue = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
            Assert.Equal("requestQueue", queue.GetProperty("kind").GetString());
            Assert.Equal("Rania Test", queue.GetProperty("requests")[0].GetProperty("patientName").GetString());
        }
        var (proposed, ownerReply) = await AskAsync(clinic, owner.AccessToken, "propose_request_decision", decision);
        Assert.Contains("\"proposed\":true", proposed);
        using (var json = JsonDocument.Parse(ownerReply))
        {
            var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
            Assert.Equal("requestDecision", card.GetProperty("kind").GetString());
            Assert.Equal(request.AppointmentId, card.GetProperty("request").GetProperty("appointmentId").GetGuid());
            Assert.Equal("Basel Nasser", card.GetProperty("request").GetProperty("therapistName").GetString());
        }
        await using (var db = clinic.Db())
            Assert.Equal(AppointmentStatus.Requested,
                await db.Appointments.Where(a => a.AppointmentId == request.AppointmentId).Select(a => a.Status).SingleAsync());
    }

    [Fact]
    public async Task Openings_ATherapistGetsOnlyTheirOwn_AndTheOwnerNamesTheTherapist()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            await db.SaveChangesAsync();
        }
        // A day a week away, inside the default hours (8 to 18).
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        // Lina cannot open Basel's hours; her own she can.
        var (refused, linaRefused) = await AskAsync(clinic, lina.AccessToken, "propose_openings", new { day, hours = new[] { 12 }, therapist = "Basel" });
        Assert.StartsWith("Error: a therapist can open and close only their own hours.", refused);
        Assert.Contains("\"proposals\":[]", linaRefused);
        var (_, linaOwn) = await AskAsync(clinic, lina.AccessToken, "propose_openings", new { day, hours = new[] { 12 } });
        using (var json = JsonDocument.Parse(linaOwn))
        {
            var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
            Assert.Equal("openings", card.GetProperty("kind").GetString());
            Assert.NotEqual(basel.TherapistId, card.GetProperty("therapistId").GetGuid());
        }

        // The owner names Basel and gets his card.
        var (_, ownerReply) = await AskAsync(clinic, owner.AccessToken, "propose_openings", new { day, hours = new[] { 12, 13 }, therapist = "Basel Nasser" });
        using (var json = JsonDocument.Parse(ownerReply))
        {
            var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
            Assert.Equal(basel.TherapistId, card.GetProperty("therapistId").GetGuid());
            Assert.Equal(2, card.GetProperty("hours").GetArrayLength());
        }

        // Nothing opened until someone confirms: the only slot is the one the fixture made.
        await using (var db = clinic.Db())
            Assert.Equal([clinic.Slot.Id], await db.AppointmentSlots.Select(s => s.Id).ToListAsync());
    }

    [Fact]
    public async Task Booking_ATherapistCannotBookAnotherTherapistsPatient_AndConfirmCannotDoubleBook()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var basel = new Therapist(clinic.ClinicId, "Basel", "Nasser", $"basel.{Guid.NewGuid():N}@example.test", "+970599400003", "Test", isActive: true);
        var day = DateOnly.FromDateTime(ClinicTime.Today.AddDays(7));
        var slot = new AppointmentSlot
        {
            ClinicId = clinic.ClinicId,
            TherapistId = basel.TherapistId,
            ScheduledAt = ClinicTime.ToUtc(day.ToDateTime(new TimeOnly(10, 0))),
            Status = SlotStatus.Available
        };
        Patient rania;
        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            rania = AddPatient(db, clinic, "Rania", basel);
            db.AppointmentSlots.Add(slot);
            await db.SaveChangesAsync();
        }
        var booking = new { patientId = rania.PatientId, day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), hour = 10 };

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        // Rania is Basel's: Lina's Sina can't find her.
        var (refused, linaReply) = await AskAsync(clinic, lina.AccessToken, "propose_appointment", booking);
        Assert.StartsWith("Error: no patient with that id.", refused);
        Assert.Contains("\"proposals\":[]", linaReply);

        // The owner gets the card for Basel's open slot, and nothing is booked yet.
        var (_, ownerReply) = await AskAsync(clinic, owner.AccessToken, "propose_appointment", booking);
        using (var json = JsonDocument.Parse(ownerReply))
        {
            var card = Assert.Single(json.RootElement.GetProperty("proposals").EnumerateArray().ToList());
            Assert.Equal("appointment", card.GetProperty("kind").GetString());
            Assert.Equal(slot.Id, card.GetProperty("slotId").GetGuid());
            Assert.Equal(basel.TherapistId, card.GetProperty("therapistId").GetGuid());
        }
        await using (var db = clinic.Db())
            Assert.False(await db.Appointments.AnyAsync());

        // Confirm is the New Appointment modal's call: the first takes the slot, a second
        // card for the same slot is refused.
        var confirm = new { title = "Appointment", patientId = rania.PatientId, slotId = slot.Id, appointmentTime = slot.ScheduledAt };
        var first = await clinic.Client(owner.AccessToken).PostAsJsonAsync("api/v1/admin/appointments", confirm);
        var second = await clinic.Client(owner.AccessToken).PostAsJsonAsync("api/v1/admin/appointments", confirm);
        Assert.True(first.IsSuccessStatusCode, await first.Content.ReadAsStringAsync());
        Assert.Equal(System.Net.HttpStatusCode.Conflict, second.StatusCode);
        await using (var db = clinic.Db())
            Assert.Equal(1, await db.Appointments.CountAsync(a => a.AppointmentSlotId == slot.Id));
    }

    private static Task<string> ToolResultAsync(SignInFixture clinic, string accessToken, DateOnly day) =>
        ToolResultAsync(clinic, accessToken, "get_appointments",
            new { date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });

    private static Task<string> SearchAsync(SignInFixture clinic, string accessToken, string name) =>
        ToolResultAsync(clinic, accessToken, "search_patients", new { name });

    private static List<string?> FoundIn(string toolResult)
    {
        using var json = JsonDocument.Parse(toolResult);
        return json.RootElement.GetProperty("patients").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToList();
    }

    // Asks the endpoint as this profile, with a model that calls the tool and then
    // answers. Returns the tool result that was sent back to it.
    private static async Task<string> ToolResultAsync(SignInFixture clinic, string accessToken, string tool, object arguments) =>
        (await AskAsync(clinic, accessToken, tool, arguments)).ToolResult;

    // The same, with the endpoint's whole answer too (the reply and its proposals).
    private static async Task<(string ToolResult, string Response)> AskAsync(
        SignInFixture clinic, string accessToken, string tool, object arguments)
    {
        var input = JsonSerializer.SerializeToElement(arguments);
        var llm = new FakeLlmClient(
            new ChatTurn(ChatRole.Assistant, ToolCalls: [new ToolCall("call-1", tool, input)]),
            new ChatTurn(ChatRole.Assistant, Text: "done"));

        await clinic.SetAssistantAsync(true);

        // The same test host, with the fake in place of Claude.
        await using var api = clinic.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ILlmClient>();
            services.AddSingleton<ILlmClient>(llm);
        }));
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var response = await client.PostAsJsonAsync("api/v1/admin/assistant/messages", new { message = "Who is booked?" });
        response.EnsureSuccessStatusCode();

        var result = Assert.Single(llm.Seen[1][^1].ToolResults!);
        Assert.False(result.IsError, result.Content);
        return (result.Content, await response.Content.ReadAsStringAsync());
    }

    private static List<string?> PatientsIn(string toolResult)
    {
        using var json = JsonDocument.Parse(toolResult);
        return json.RootElement.GetProperty("appointments").EnumerateArray()
            .Select(a => a.GetProperty("patient").GetString())
            .ToList();
    }

    private static Patient AddPatient(PhysioLinkDbContext db, SignInFixture clinic, string firstName, Therapist therapist)
    {
        var user = new ApplicationUser(firstName, "Test", null, "not-a-real-hash", UserRoles.Patient, clinic.ClinicId)
        {
            Username = $"{firstName.ToLowerInvariant()}.{Guid.NewGuid().ToString("N")[..12]}"
        };
        var patient = new Patient(firstName, "Test", "+970599400004", user.ApplicationUserId, user.Username, null, "Test fixture")
        {
            ClinicId = clinic.ClinicId,
            TherapistId = therapist.TherapistId
        };
        db.Users.Add(user);
        db.Patients.Add(patient);
        return patient;
    }

    private static Appointment Visit(SignInFixture clinic, Patient patient, Therapist therapist, DateOnly day, int hour) => new()
    {
        ClinicId = clinic.ClinicId,
        PatientId = patient.PatientId,
        TherapistId = therapist.TherapistId,
        TherapistName = $"{therapist.FirstName} {therapist.LastName}",
        Title = "Visit",
        AppointmentTime = ClinicTime.ToUtc(day.ToDateTime(new TimeOnly(hour, 0))),
        Status = AppointmentStatus.Confirmed
    };
}
