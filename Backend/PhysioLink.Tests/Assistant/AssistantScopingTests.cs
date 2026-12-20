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

        var user = new ApplicationUser("Rania", "Test", null, "not-a-real-hash", UserRoles.Patient, clinic.ClinicId)
        {
            Username = $"rania.{Guid.NewGuid().ToString("N")[..12]}"
        };
        var rania = new Patient("Rania", "Test", "+970599400004", user.ApplicationUserId, user.Username, null, "Test fixture")
        {
            ClinicId = clinic.ClinicId,
            TherapistId = basel.TherapistId
        };

        Appointment Visit(Patient patient, Therapist therapist, int hour) => new()
        {
            ClinicId = clinic.ClinicId,
            PatientId = patient.PatientId,
            TherapistId = therapist.TherapistId,
            TherapistName = $"{therapist.FirstName} {therapist.LastName}",
            Title = "Visit",
            AppointmentTime = ClinicTime.ToUtc(day.ToDateTime(new TimeOnly(hour, 0))),
            Status = AppointmentStatus.Confirmed
        };

        await using (var db = clinic.Db())
        {
            db.Therapists.Add(basel);
            db.ClinicProfiles.Add(baselProfile);
            db.Users.Add(user);
            db.Patients.Add(rania);
            db.Appointments.AddRange(
                Visit(clinic.Patient, clinic.Therapist, 10),
                Visit(rania, basel, 11),
                Visit(rania, basel, 12));
            await db.SaveChangesAsync();
        }

        var lina = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var baselSession = await clinic.UnlockAsync(baselProfile, BaselPin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        Assert.Equal(["Sign In"], await PatientsTheModelSawAsync(clinic, lina.AccessToken, day));
        Assert.Equal(["Rania Test", "Rania Test"], await PatientsTheModelSawAsync(clinic, baselSession.AccessToken, day));
        // The control: all three are there to be seen, so the two above really were narrowed.
        Assert.Equal(["Sign In", "Rania Test", "Rania Test"], await PatientsTheModelSawAsync(clinic, owner.AccessToken, day));
    }

    // Asks the endpoint as this profile, with a model that calls get_appointments and then
    // answers. Returns the patient names in the tool result that was sent back to it.
    private static async Task<List<string?>> PatientsTheModelSawAsync(SignInFixture clinic, string accessToken, DateOnly day)
    {
        var input = JsonSerializer.SerializeToElement(new { date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) });
        var llm = new FakeLlmClient(
            new ChatTurn(ChatRole.Assistant, ToolCalls: [new ToolCall("call-1", "get_appointments", input)]),
            new ChatTurn(ChatRole.Assistant, Text: "done"));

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
        using var json = JsonDocument.Parse(result.Content);
        return json.RootElement.GetProperty("appointments").EnumerateArray()
            .Select(a => a.GetProperty("patient").GetString())
            .ToList();
    }
}
