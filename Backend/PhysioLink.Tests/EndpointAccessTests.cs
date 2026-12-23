using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Tests;

// Calls every endpoint the API has, found by asking it rather than from a list, with
// each kind of token. A new endpoint is covered the day it is added.
//
// The clinic session token carries a clinic id, so the clinic filter would hand it the
// whole clinic's data if it ever reached a normal endpoint. These tests are what stops
// that from happening unnoticed.
public class EndpointAccessTests
{
    // The only two things the shared clinic login may do.
    private static readonly string[] Picker =
    [
        "GET api/v1/profiles",
        "POST api/v1/profiles/{id:guid}/unlock",
        "GET api/v1/profiles/{id:guid}/photo",
    ];

    // Open to anyone: no token is looked at. Adding one here is a security decision.
    private static readonly string[] Public =
    [
        "GET /health",
        "POST api/v1/auth/login",
        "POST api/v1/auth/refresh",
        "POST api/v1/auth/logout",
        "POST api/v1/profiles/refresh",
        // Opened by the support key instead (SupportEndpointTests).
        "GET api/internal/support/clinics",
        "POST api/internal/support/clinics/{clinicId:guid}/owners",
        "POST api/internal/support/owners/{profileId:guid}/reset-password",
    ];

    // Management. Everything else a profile can reach is open to therapists too, limited to
    // their own patients (TherapistScopingTests).
    private static readonly string[] OwnerOnly =
    [
        "POST api/v1/auth/verify-password",
        "GET api/v1/admin/dashboard",
        "GET api/v1/admin/dashboard/insights",
        "GET api/v1/admin/dashboard/activity",
        "POST api/v1/admin/exercises",
        "DELETE api/v1/admin/patients/{id:guid}",
        "PUT api/v1/admin/settings/clinic",
        "PUT api/v1/admin/settings/clinic/hours",
        "PUT api/v1/admin/settings/clinic/assistant",
        "PUT api/v1/admin/settings/clinic/logo",
        "DELETE api/v1/admin/settings/clinic/logo",
        "POST api/v1/admin/settings/password",
        "POST api/v1/admin/therapists",
        "PUT api/v1/admin/therapists/{id}",
        "DELETE api/v1/admin/therapists/{id}",
        "GET api/v1/profiles/therapists",
        "POST api/v1/profiles/{id:guid}/reset-pin",
        "POST api/v1/profiles/{id:guid}/unlock-account",
        "DELETE api/v1/profiles/{id:guid}",
    ];

    // All that a temporary PIN or password is good for.
    private static readonly string[] WithTemporarySecret =
    [
        "POST api/v1/profiles/me/secret",
        "POST api/v1/profiles/switch",
    ];

    // The owner reads clinical notes and never writes them, and a reminder "from your
    // therapist" comes from the therapist.
    private static readonly string[] TherapistOnly =
    [
        "POST api/v1/admin/patients/{id:guid}/exercise-reminder",
        "POST api/v1/admin/patients/{patientId:guid}/clinical-notes",
        "PUT api/v1/admin/clinical-notes/{id:guid}",
        "DELETE api/v1/admin/clinical-notes/{id:guid}",
        "POST api/v1/admin/clinical-notes/{id:guid}/sign",
        "POST api/v1/admin/clinical-notes/{id:guid}/addenda",
    ];

    [Fact]
    public async Task AClinicSession_ReachesOnlyThePicker()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var client = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);
        var endpoints = EndpointsOf(clinic);

        var reached = new List<string>();
        foreach (var endpoint in endpoints.Where(e => !Public.Contains(e.Name)))
        {
            if (!Refused(await endpoint.CallAsync(client)))
                reached.Add(endpoint.Name);
        }

        Assert.Equal(Picker.Order(), reached.Order());
    }

    [Fact]
    public async Task OnlyTheListedEndpoints_ArePublic()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var endpoints = EndpointsOf(clinic);

        // Exactly the list: an endpoint that became public, or a stale entry, fails.
        Assert.Equal(Public.Order(), endpoints.Where(e => e.IsAnonymous).Select(e => e.Name).Order());

        var client = clinic.Client();
        foreach (var endpoint in endpoints.Where(e => !e.IsAnonymous))
            Assert.True(await endpoint.CallAsync(client) == HttpStatusCode.Unauthorized, endpoint.Name);
    }

    [Fact]
    public async Task APatient_ReachesThePatientEndpoints_AndNothingElse()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var client = clinic.Client((await clinic.LoginPatientAsync()).AccessToken);
        var endpoints = EndpointsOf(clinic).Where(e => !e.IsAnonymous).ToList();
        Assert.Contains(endpoints, e => e.IsForPatients);

        foreach (var endpoint in endpoints)
        {
            var status = await endpoint.CallAsync(client);
            if (endpoint.IsForPatients)
                // Some patient endpoints answer 403 to a made-up patient id, so only
                // "not signed in" counts here. ClinicSessionTests covers their own data.
                Assert.True(status != HttpStatusCode.Unauthorized, $"{endpoint.Name}: {status}");
            else
                Assert.True(status == HttpStatusCode.Forbidden, $"{endpoint.Name}: {status}");
        }
    }

    // The same calls with a profile token get through, so the refusals above come from
    // the token and not from calling the endpoints wrongly.
    [Fact]
    public async Task AnUnlockedOwner_ReachesEveryStaffEndpoint_ExceptTheTherapistsOwn()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        // Otherwise the assistant refuses everyone, which is the switch and not the role.
        await clinic.SetAssistantAsync(true);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        Assert.Equal(TherapistOnly.Order(), await RefusedStaffEndpointsAsync(clinic, owner.AccessToken));
    }

    [Fact]
    public async Task AnUnlockedTherapist_ReachesEveryStaffEndpoint_ExceptManagement()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.SetAssistantAsync(true);
        var therapist = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        Assert.Equal(OwnerOnly.Order(), await RefusedStaffEndpointsAsync(clinic, therapist.AccessToken));
    }

    [Theory]
    [InlineData(ProfileRoles.Owner)]
    [InlineData(ProfileRoles.Therapist)]
    public async Task ATemporarySecret_OpensNothingButReplacingIt(string role)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var profile = role == ProfileRoles.Owner ? clinic.Owner : clinic.TherapistProfile;
        var secret = role == ProfileRoles.Owner ? "Temporary-1" : "905172";
        await clinic.MakeTemporaryAsync(profile, secret);
        var session = await clinic.UnlockAsync(profile, secret);
        Assert.True(session.MustChangeSecret);
        // A refresh doesn't get around it.
        await clinic.AgeSessionsAsync(TimeSpan.FromMinutes(2));
        session = await SignInFixture.ReadAsync<ProfileSessionDto>(await clinic.RefreshProfileAsync(session.RefreshToken));
        Assert.True(session.MustChangeSecret);
        var client = clinic.Client(session.AccessToken);

        var reached = new List<string>();
        foreach (var endpoint in EndpointsOf(clinic).Where(e => !e.IsAnonymous))
        {
            if (!Refused(await endpoint.CallAsync(client)))
                reached.Add(endpoint.Name);
        }

        Assert.Equal(WithTemporarySecret.Order(), reached.Order());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/v1/nothing-here")).StatusCode);
    }

    // Tokens from before this change are still around for an hour after the release.
    [Fact]
    public async Task AnOldClinicAdminToken_OpensNothing()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        string token;
        using (var scope = clinic.Api.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(clinic.ClinicUser);
        var client = clinic.Client(token);

        foreach (var endpoint in EndpointsOf(clinic).Where(e => !e.IsAnonymous))
            Assert.True(await endpoint.CallAsync(client) == HttpStatusCode.Forbidden, endpoint.Name);
    }

    [Fact]
    public async Task AnUnknownUrl_IsStillNotFound()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await clinic.Client().GetAsync("images/missing.mp4")).StatusCode);
        var patient = clinic.Client((await clinic.LoginPatientAsync()).AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await patient.GetAsync("api/v1/nothing-here")).StatusCode);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    // What this profile is refused, leaving out the picker and the patient endpoints, which
    // must refuse every profile.
    private static async Task<IEnumerable<string>> RefusedStaffEndpointsAsync(SignInFixture clinic, string token)
    {
        var client = clinic.Client(token);
        var refused = new List<string>();
        foreach (var endpoint in EndpointsOf(clinic).Where(e => !e.IsAnonymous))
        {
            var isRefused = Refused(await endpoint.CallAsync(client));
            if (endpoint.IsForPatients || Picker.Contains(endpoint.Name))
                Assert.True(isRefused, endpoint.Name);
            else if (isRefused)
                refused.Add(endpoint.Name);
        }
        return refused.Order();
    }

    private static bool Refused(HttpStatusCode status) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    private static List<ApiEndpoint> EndpointsOf(SignInFixture clinic)
    {
        var endpoints = clinic.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods
                .Select(method => new ApiEndpoint(method, e)))
            .ToList();

        // Guards against the search quietly finding nothing.
        Assert.True(endpoints.Count > 60, $"Only {endpoints.Count} endpoints found.");
        Assert.Equal(endpoints.Count, endpoints.Select(e => e.Name).Distinct().Count());
        return endpoints;
    }

    private sealed class ApiEndpoint(string method, RouteEndpoint endpoint)
    {
        public string Name { get; } = $"{method} {endpoint.RoutePattern.RawText}";

        public bool IsAnonymous => endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null;

        public bool IsForPatients => endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Any(a => a.Roles == UserRoles.Patient);

        // Ids that don't exist and no body: nothing that gets through can change
        // anything outside the test's own clinic.
        public async Task<HttpStatusCode> CallAsync(HttpClient client)
        {
            var url = string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
                string.Concat(segment.Parts.Select(ValueOf))));
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        private static string ValueOf(RoutePatternPart part) => part switch
        {
            RoutePatternLiteralPart literal => literal.Content,
            RoutePatternSeparatorPart separator => separator.Content,
            RoutePatternParameterPart parameter => parameter.ParameterPolicies.Any(p => p.Content == "int")
                ? "1"
                : Guid.NewGuid().ToString(),
            _ => throw new NotSupportedException(part.GetType().Name)
        };
    }
}
