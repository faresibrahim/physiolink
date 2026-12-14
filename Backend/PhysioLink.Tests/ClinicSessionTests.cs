using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Auth;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Signing in, refreshing and signing out, over HTTP: the shared clinic login, which now
// has one session per device, and the patient app, which must not notice any of this.
public class ClinicSessionTests
{
    private static readonly TimeSpan PastTheOverlap = AuthSessionService.RotationOverlap + TimeSpan.FromSeconds(30);

    // ── the clinic login ─────────────────────────────────────────────────────

    [Fact]
    public async Task TheClinicLogin_GetsATokenWithNoRole_ButTellsThePanelWhoItIs()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var login = await clinic.LoginClinicAsync();

        Assert.Equal("ClinicAdmin", login.Role);
        Assert.Equal("Sign-in test", login.ClinicName);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken);
        Assert.Equal(clinic.ClinicUser.ApplicationUserId.ToString(), token.Subject);
        Assert.Equal(["ClinicId", "aud", "exp", "iss", "passwordStamp", "sub", "token_use"], token.Claims.Select(c => c.Type).Order(StringComparer.Ordinal));
        Assert.Equal(clinic.ClinicId.ToString(), token.Claims.Single(c => c.Type == "ClinicId").Value);
        Assert.Equal("clinic_session", token.Claims.Single(c => c.Type == "token_use").Value);
    }

    [Fact]
    public async Task TheRefreshToken_IsStoredHashed()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var login = await clinic.LoginClinicAsync();

        var session = Assert.Single(await clinic.SessionsAsync());
        Assert.NotEqual(login.RefreshToken, session.TokenHash);
        Assert.Equal(AuthSession.TokenHashLength, session.TokenHash.Length);
        Assert.InRange(session.ExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromDays(6.9), TimeSpan.FromDays(7));
        await using var db = clinic.Db();
        Assert.Null((await db.Users.SingleAsync(u => u.ApplicationUserId == clinic.ClinicUser.ApplicationUserId)).RefreshToken);
    }

    [Fact]
    public async Task TwoDevices_BothKeepRefreshing()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var tokens = new[] { (await clinic.LoginClinicAsync()).RefreshToken, (await clinic.LoginClinicAsync()).RefreshToken };

        for (var round = 0; round < 3; round++)
        {
            await clinic.AgeSessionsAsync(PastTheOverlap);
            for (var device = 0; device < tokens.Length; device++)
            {
                var refreshed = await SignInFixture.ReadAsync<AuthResponseDto>(await clinic.RefreshAsync(tokens[device]));
                Assert.NotEqual(tokens[device], refreshed.RefreshToken);
                Assert.Equal(HttpStatusCode.OK,
                    (await clinic.Client(refreshed.AccessToken).GetAsync("api/v1/profiles")).StatusCode);
                tokens[device] = refreshed.RefreshToken;
            }
        }

        Assert.Equal(2, (await clinic.SessionsAsync()).Count);
    }

    [Fact]
    public async Task TabsRefreshingTogether_AllGetTheSameNewToken()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var first = (await clinic.LoginClinicAsync()).RefreshToken;
        await clinic.AgeSessionsAsync(PastTheOverlap);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => clinic.RefreshAsync(first)));

        var next = new HashSet<string>();
        foreach (var response in responses)
            next.Add((await SignInFixture.ReadAsync<AuthResponseDto>(response)).RefreshToken);
        var second = Assert.Single(next);
        Assert.NotEqual(first, second);

        // And the one they got works once it is due for replacement.
        await clinic.AgeSessionsAsync(PastTheOverlap);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(second)).StatusCode);
    }

    [Fact]
    public async Task AReplacedToken_StopsWorkingAfterTheOverlap()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var first = (await clinic.LoginClinicAsync()).RefreshToken;
        await clinic.AgeSessionsAsync(PastTheOverlap);
        var second = (await SignInFixture.ReadAsync<AuthResponseDto>(await clinic.RefreshAsync(first))).RefreshToken;

        await clinic.AgeSessionsAsync(PastTheOverlap);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(second)).StatusCode);
    }

    [Fact]
    public async Task ASession_EndsAfterSevenDaysUnused_AndTheNextSignInClearsIt()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var token = (await clinic.LoginClinicAsync()).RefreshToken;
        var old = Assert.Single(await clinic.SessionsAsync());

        await clinic.AgeSessionsAsync(TimeSpan.FromDays(7));
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(token)).StatusCode);

        await clinic.LoginClinicAsync();
        Assert.NotEqual(old.AuthSessionId, Assert.Single(await clinic.SessionsAsync()).AuthSessionId);
    }

    [Fact]
    public async Task LoggingOut_EndsThisDeviceOnly()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var here = (await clinic.LoginClinicAsync()).RefreshToken;
        var there = (await clinic.LoginClinicAsync()).RefreshToken;

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(clinic, here)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(here)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LogoutAsync(clinic, here)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(there)).StatusCode);
    }

    [Fact]
    public async Task ChangingTheClinicPassword_SignsOutEveryOtherDevice_OpenProfilesIncluded()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var other = (await clinic.LoginClinicAsync()).RefreshToken;
        // A lost tablet with a profile open, and the owner signed in somewhere else.
        var tablet = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin, keepSignedIn: true);
        var elsewhere = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        var changed = await ChangeClinicPasswordAsync(clinic, owner.AccessToken, owner.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(other)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(tablet.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(elsewhere.RefreshToken)).StatusCode);
        // This device carries on.
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(changed.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.Client(changed.AccessToken).GetAsync("api/v1/profiles")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(owner.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await clinic.LoginAsync(new { email = clinic.ClinicUser.Email, password = SignInFixture.ClinicPassword })).StatusCode);
    }

    [Fact]
    public async Task ChangingTheClinicPassword_WithoutNamingThisDevice_EndsItsProfileToo()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        await ChangeClinicPasswordAsync(clinic, owner.AccessToken, refreshToken: null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(owner.RefreshToken)).StatusCode);
    }

    // The token can't be taken back, so it would open profiles for the rest of its hour.
    [Fact]
    public async Task AClinicTokenFromBeforeThePasswordChange_OpensNoProfile()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var before = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        await ChangeClinicPasswordAsync(clinic, owner.AccessToken, owner.RefreshToken);

        var list = await before.GetAsync("api/v1/profiles");
        var unlock = await before.PostAsJsonAsync(
            $"api/v1/profiles/{clinic.TherapistProfile.ClinicProfileId}/unlock", new { secret = SignInFixture.Pin });
        foreach (var response in new[] { list, unlock })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            // What tells the panel to refresh, rather than to say "wrong PIN".
            Assert.NotEmpty(response.Headers.WwwAuthenticate);
        }
        Assert.DoesNotContain(await clinic.SessionsAsync(), s => s.ClinicProfileId == clinic.TherapistProfile.ClinicProfileId);
    }

    private static async Task<AuthResponseDto> ChangeClinicPasswordAsync(
        SignInFixture clinic, string ownerToken, string? refreshToken) =>
        await SignInFixture.ReadAsync<AuthResponseDto>(await clinic.Client(ownerToken)
            .PostAsJsonAsync("api/v1/admin/settings/password",
                new { currentPassword = SignInFixture.ClinicPassword, newPassword = "Brand-new-pass-1", refreshToken }));

    // ── the patient app ──────────────────────────────────────────────────────

    [Fact]
    public async Task APatient_SignsInRefreshesAndSignsOut_AsBefore()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var login = await clinic.LoginPatientAsync();

        Assert.Equal("Patient", login.Role);
        Assert.Equal(clinic.Patient.PatientId, login.PatientId);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken);
        Assert.Equal("Patient", token.Claims.Single(c => c.Type == "role" || c.Type.EndsWith("/role")).Value);
        Assert.Equal(clinic.ClinicId.ToString(), token.Claims.Single(c => c.Type == "ClinicId").Value);
        Assert.DoesNotContain(token.Claims, c => c.Type is "token_use" or "profileId");
        Assert.InRange(token.ValidTo - DateTime.UtcNow, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(60));
        Assert.Equal(login.RefreshToken, await PatientRefreshTokenAsync(clinic));

        // A patient's token is replaced on every refresh, with no overlap.
        var refreshed = await SignInFixture.ReadAsync<AuthResponseDto>(await clinic.RefreshAsync(login.RefreshToken));
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(clinic.Patient.PatientId, refreshed.PatientId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(login.RefreshToken)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(clinic, refreshed.RefreshToken)).StatusCode);
        Assert.Null(await PatientRefreshTokenAsync(clinic));
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(refreshed.RefreshToken)).StatusCode);

        // None of it went through the panel's sessions.
        Assert.Empty(await clinic.SessionsAsync());
    }

    [Fact]
    public async Task APatient_ReadsTheirData_AndBooksASlot()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var client = clinic.Client((await clinic.LoginPatientAsync()).AccessToken);
        var id = clinic.Patient.PatientId;

        foreach (var url in new[]
                 {
                     $"patients/{id}/profile", $"patients/{id}/exercises", $"patients/{id}/progress",
                     $"patients/{id}/appointments", $"patients/{id}/exercise-completions",
                     "patients/me/slots", "patients/me/appointments", "patients/me/reminder"
                 })
        {
            var response = await client.GetAsync($"api/v1/{url}");
            Assert.True(response.IsSuccessStatusCode, $"{url}: {response.StatusCode}");
        }

        var booked = await client.PostAsJsonAsync("api/v1/patients/me/appointments", new { slotId = clinic.Slot.Id });
        Assert.Equal(HttpStatusCode.Created, booked.StatusCode);
    }

    [Fact]
    public async Task APatient_ChangesTheirPassword_AndStaysSignedIn()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var login = await clinic.LoginPatientAsync();

        var changed = await SignInFixture.ReadAsync<AuthResponseDto>(await clinic.Client(login.AccessToken)
            .PostAsJsonAsync("api/v1/auth/change-password",
                new { currentPassword = SignInFixture.PatientPassword, newPassword = "Other-pass-1" }));

        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(changed.RefreshToken)).StatusCode);
        Assert.Equal(clinic.Patient.PatientId, (await clinic.LoginPatientAsync("Other-pass-1")).PatientId);
    }

    [Fact]
    public async Task TheClinicsSignIns_DontTouchAPatients()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var patient = await clinic.LoginPatientAsync();

        var login = await clinic.LoginClinicAsync();
        await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        await LogoutAsync(clinic, login.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(patient.RefreshToken)).StatusCode);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static Task<HttpResponseMessage> LogoutAsync(SignInFixture clinic, string refreshToken) =>
        clinic.Client().PostAsJsonAsync("api/v1/auth/logout", new { refreshToken });

    private static async Task<string?> PatientRefreshTokenAsync(SignInFixture clinic)
    {
        await using var db = clinic.Db();
        return await db.Users.Where(u => u.ApplicationUserId == clinic.PatientUser.ApplicationUserId)
            .Select(u => u.RefreshToken).SingleAsync();
    }
}
