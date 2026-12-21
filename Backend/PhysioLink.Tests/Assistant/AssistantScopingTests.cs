using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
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

    // Asks the endpoint as this profile, with a model that calls get_appointments and then
    // answers. Returns the tool result that was sent back to it.
    private static async Task<string> ToolResultAsync(SignInFixture clinic, string accessToken, DateOnly day)
    {
        var input = JsonSerializer.SerializeToElement(new { date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
        var llm = new FakeLlmClient(
            new ChatTurn(ChatRole.Assistant, ToolCalls: [new ToolCall("call-1", "get_appointments", input)]),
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
        return result.Content;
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
