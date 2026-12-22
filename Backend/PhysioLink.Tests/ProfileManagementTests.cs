using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Tests;

// What the owner does to other people's profiles, and how long a session outlives it.
public class ProfileManagementTests
{
    private const string TemporaryPin = "905172";

    // ── adding a therapist ───────────────────────────────────────────────────

    [Fact]
    public async Task ANewTherapist_StartsOnATemporaryPin()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        var created = await owner.PostAsJsonAsync("api/v1/admin/therapists", NewTherapist(TemporaryPin));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var listed = (await PinsAsync(owner)).Single(p => p.DisplayName == "Dana Haddad");
        Assert.True(listed.HasSecret);
        Assert.True(listed.MustChangeSecret);
        Assert.False(listed.IsLocked);

        await using var db = clinic.Db();
        var profile = await db.ClinicProfiles.AsNoTracking().SingleAsync(p => p.ClinicProfileId == listed.ProfileId);
        Assert.True((await clinic.UnlockAsync(profile, TemporaryPin)).MustChangeSecret);
        Assert.DoesNotContain(TemporaryPin, clinic.Api.Logs.Text);
    }

    [Fact]
    public async Task ThePicker_NamesEachTherapistsSpeciality()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var picker = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);

        var tiles = await SignInFixture.ReadAsync<List<ProfileSummaryDto>>(await picker.GetAsync("api/v1/profiles"));

        Assert.Equal("Test", tiles.Single(t => t.Role == ProfileRoles.Therapist).Speciality);
        Assert.Null(tiles.Single(t => t.Role == ProfileRoles.Owner).Speciality);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("abc123")]
    public async Task ATherapist_IsNotAddedWithoutASixDigitPin(string? pin)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        var response = await owner.PostAsJsonAsync("api/v1/admin/therapists", NewTherapist(pin));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        if (!string.IsNullOrEmpty(pin))
            Assert.DoesNotContain(pin, await response.Content.ReadAsStringAsync());
        await using var db = clinic.Db();
        Assert.Equal(1, await db.Therapists.CountAsync());
    }

    // ── resetting and unlocking ──────────────────────────────────────────────

    [Fact]
    public async Task AResetPin_EndsTheOpenSessions_AndMustBeReplaced()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await OwnerAsync(clinic);

        var response = await ResetAsync(owner, clinic.TherapistProfile, TemporaryPin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).StatusCode);
        Assert.True((await clinic.UnlockAsync(clinic.TherapistProfile, TemporaryPin)).MustChangeSecret);
        Assert.DoesNotContain(TemporaryPin, clinic.Api.Logs.Text);
    }

    [Fact]
    public async Task AReset_OpensALockedProfile()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await LockAsync(clinic, clinic.TherapistProfile);
        var owner = await OwnerAsync(clinic);
        Assert.True((await PinsAsync(owner)).Single().IsLocked);

        var reset = await SignInFixture.ReadAsync<TherapistPinDto>(await ResetAsync(owner, clinic.TherapistProfile, TemporaryPin));

        Assert.False(reset.IsLocked);
        Assert.Equal(HttpStatusCode.OK, (await clinic.TryUnlockAsync(clinic.TherapistProfile, TemporaryPin)).StatusCode);
    }

    [Fact]
    public async Task AReset_RefusesAPinThatIsNotSixDigits()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        var response = await ResetAsync(owner, clinic.TherapistProfile, "1234");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).StatusCode);
    }

    [Fact]
    public async Task Unlocking_LetsTheSamePinBeTriedAgain()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await LockAsync(clinic, clinic.TherapistProfile);
        var owner = await OwnerAsync(clinic);

        var response = await owner.PostAsync(
            $"api/v1/profiles/{clinic.TherapistProfile.ClinicProfileId}/unlock-account", null);

        Assert.False((await SignInFixture.ReadAsync<TherapistPinDto>(response)).IsLocked);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        Assert.False(session.MustChangeSecret);
        Assert.Equal(0, (await clinic.ReloadAsync(clinic.TherapistProfile)).FailedAttempts);
    }

    // The owner's lockout is timed on purpose, and another clinic's profiles don't exist.
    [Fact]
    public async Task OnlyTherapistsOfTheSameClinic_CanBeResetOrUnlocked()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using var other = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        foreach (var profile in new[] { clinic.Owner, other.TherapistProfile })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(owner, profile, TemporaryPin)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound,
                (await owner.PostAsync($"api/v1/profiles/{profile.ClinicProfileId}/unlock-account", null)).StatusCode);
        }

        Assert.Single(await PinsAsync(owner));
        Assert.Equal(HttpStatusCode.OK, (await other.TryUnlockAsync(other.TherapistProfile, SignInFixture.Pin)).StatusCode);
    }

    [Fact]
    public async Task ATherapist_CanManageNobody()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var client = clinic.Client(session.AccessToken);

        HttpResponseMessage[] responses =
        [
            await client.GetAsync("api/v1/profiles/therapists"),
            await ResetAsync(client, clinic.TherapistProfile, TemporaryPin),
            await client.PostAsync($"api/v1/profiles/{clinic.TherapistProfile.ClinicProfileId}/unlock-account", null),
            await client.DeleteAsync($"api/v1/profiles/{clinic.Owner.ClinicProfileId}"),
            await client.DeleteAsync($"api/v1/admin/therapists/{clinic.Therapist.TherapistId}")
        ];

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.True((await clinic.ReloadAsync(clinic.Owner)).IsActive);
        Assert.False((await clinic.ReloadAsync(clinic.TherapistProfile)).MustChangeSecret);
    }

    // ── leave and removal ────────────────────────────────────────────────────

    [Fact]
    public async Task ATherapistOnLeave_CanStillUnlock()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);
        var t = clinic.Therapist;

        // With their patient still assigned: leave doesn't need anyone moved.
        var response = await owner.PutAsJsonAsync($"api/v1/admin/therapists/{t.TherapistId}", new
        {
            t.FirstName, t.LastName, t.Email, t.PhoneNumber, t.Speciality, isActive = false
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).StatusCode);
    }

    // Removing no longer waits for the patients to be moved (RemoveTherapistTests has the
    // rest): without ?moveTo they are left unassigned, an inactive one too.
    [Fact]
    public async Task ATherapistWithPatients_IsRemoved_AndTheirPatients_InactiveOnesIncluded_BecomeUnassigned()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using (var db = clinic.Db())
        {
            var patient = await db.Patients.SingleAsync();
            patient.IsActive = false;
            await db.SaveChangesAsync();
        }
        var owner = await OwnerAsync(clinic);

        var response = await owner.DeleteAsync($"api/v1/admin/therapists/{clinic.Therapist.TherapistId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using (var db = clinic.Db())
            Assert.Null((await db.Patients.SingleAsync()).TherapistId);
        Assert.False((await clinic.ReloadAsync(clinic.TherapistProfile)).IsActive);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"api/v1/admin/therapists/{clinic.Therapist.TherapistId}")).StatusCode);
    }

    [Fact]
    public async Task ARemovedTherapist_LosesTheirTileAndSession_ButKeepsTheProfile()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        // Reassigned away; a deleted patient wouldn't hold them back either.
        await using (var db = clinic.Db())
        {
            var patient = await db.Patients.SingleAsync();
            patient.TherapistId = null;
            await db.SaveChangesAsync();
        }
        var owner = await OwnerAsync(clinic);

        var response = await owner.DeleteAsync($"api/v1/admin/therapists/{clinic.Therapist.TherapistId}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
        Assert.Empty(await PinsAsync(owner));
        var picker = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);
        var tiles = await SignInFixture.ReadAsync<List<ProfileSummaryDto>>(await picker.GetAsync("api/v1/profiles"));
        Assert.Equal(clinic.Owner.ClinicProfileId, Assert.Single(tiles).ProfileId);
        Assert.False((await clinic.ReloadAsync(clinic.TherapistProfile)).IsActive);
    }

    // ── removing owners ──────────────────────────────────────────────────────

    [Fact]
    public async Task AnOwner_CantRemoveThemselves()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        var response = await owner.DeleteAsync($"api/v1/profiles/{clinic.Owner.ClinicProfileId}");

        await AssertRefusedAsync(response, "yourself");
        Assert.True((await clinic.ReloadAsync(clinic.Owner)).IsActive);
    }

    [Fact]
    public async Task TheLastOwner_CantBeRemoved_EvenByOneJustRemoved()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var second = await AddOwnerAsync(clinic);
        var first = await OwnerAsync(clinic);
        var secondSession = await clinic.UnlockAsync(second, SignInFixture.OwnerPassword);

        Assert.Equal(HttpStatusCode.NoContent, (await first.DeleteAsync($"api/v1/profiles/{second.ClinicProfileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(secondSession.RefreshToken)).StatusCode);

        // Their access token still runs for a few minutes.
        var removed = clinic.Client(secondSession.AccessToken);
        await AssertRefusedAsync(await removed.DeleteAsync($"api/v1/profiles/{clinic.Owner.ClinicProfileId}"), "last_owner");
        Assert.True((await clinic.ReloadAsync(clinic.Owner)).IsActive);
    }

    [Fact]
    public async Task TwoOwnersRemovingEachOther_LeaveOne()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var second = await AddOwnerAsync(clinic);
        var first = await OwnerAsync(clinic);
        var other = clinic.Client((await clinic.UnlockAsync(second, SignInFixture.OwnerPassword)).AccessToken);

        var responses = await Task.WhenAll(
            first.DeleteAsync($"api/v1/profiles/{second.ClinicProfileId}"),
            other.DeleteAsync($"api/v1/profiles/{clinic.Owner.ClinicProfileId}"));

        Assert.Equal(
            [HttpStatusCode.NoContent, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
        await using var db = clinic.Db();
        Assert.Equal(1, await db.ClinicProfiles.CountAsync(p => p.Role == ProfileRoles.Owner && p.IsActive));
    }

    [Fact]
    public async Task AnOwner_CantRemoveATherapistProfile_OrAnotherClinicsOwner()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using var other = await SignInFixture.CreateAsync();
        var owner = await OwnerAsync(clinic);

        foreach (var profile in new[] { clinic.TherapistProfile, other.Owner })
            Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"api/v1/profiles/{profile.ClinicProfileId}")).StatusCode);

        Assert.True((await other.ReloadAsync(other.Owner)).IsActive);
    }

    // ── how long a token lasts ───────────────────────────────────────────────

    [Fact]
    public async Task AProfileToken_EndsWhenItSays_APatientsKeepsItsFiveMinutes()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var patient = await clinic.LoginPatientAsync();

        var expiredStaff = clinic.Client(ExpiredAMinuteAgo(owner.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, (await expiredStaff.GetAsync("api/v1/admin/therapists")).StatusCode);

        var expiredPatient = clinic.Client(ExpiredAMinuteAgo(patient.AccessToken));
        var response = await expiredPatient.GetAsync($"api/v1/patients/{clinic.Patient.PatientId}/profile");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static async Task<HttpClient> OwnerAsync(SignInFixture clinic) =>
        clinic.Client((await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);

    private static async Task<ClinicProfile> AddOwnerAsync(SignInFixture clinic)
    {
        var owner = ClinicProfile.ForOwner(clinic.ClinicId, "Second owner");
        owner.SetSecret(clinic.Hasher.Hash(owner, SignInFixture.OwnerPassword), mustChange: false);
        await using var db = clinic.Db();
        db.ClinicProfiles.Add(owner);
        await db.SaveChangesAsync();
        return owner;
    }

    private static async Task LockAsync(SignInFixture clinic, ClinicProfile profile)
    {
        for (var i = 0; i < ClinicProfile.MaxFailedAttempts; i++)
            await clinic.TryUnlockAsync(profile, SignInFixture.WrongPin);
    }

    private static object NewTherapist(string? pin) => new
    {
        firstName = "Dana",
        lastName = "Haddad",
        email = $"{Guid.NewGuid():N}@example.test",
        phoneNumber = "+970599300002",
        speciality = "Test",
        temporaryPin = pin
    };

    private static async Task<List<TherapistPinDto>> PinsAsync(HttpClient owner) =>
        await SignInFixture.ReadAsync<List<TherapistPinDto>>(await owner.GetAsync("api/v1/profiles/therapists"));

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, ClinicProfile profile, string pin) =>
        client.PostAsJsonAsync($"api/v1/profiles/{profile.ClinicProfileId}/reset-pin", new { temporaryPin = pin });

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
    }

    // The same token, signed again with the test's key, a minute past its end.
    private static string ExpiredAMinuteAgo(string token)
    {
        var original = new JwtSecurityTokenHandler().ReadJwtToken(token);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Environment.GetEnvironmentVariable("JWT_SECRET")!));
        var expired = new JwtSecurityToken(
            issuer: original.Issuer,
            audience: original.Audiences.Single(),
            claims: original.Claims.Where(c => c.Type is not ("exp" or "iss" or "aud")),
            expires: DateTime.UtcNow.AddMinutes(-1),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(expired);
    }
}
