using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The picker, unlocking with a PIN or password, the lockout, and staying unlocked.
public class ProfileUnlockTests
{
    private static readonly TimeSpan PastTheOverlap = AuthSessionService.RotationOverlap + TimeSpan.FromSeconds(30);

    // ── the picker ───────────────────────────────────────────────────────────

    [Fact]
    public async Task ThePicker_ShowsThisClinicsActiveProfiles_WithoutHashes()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using var other = await SignInFixture.CreateAsync();
        await clinic.ChangeAsync(clinic.Owner, p => p.Deactivate());
        var client = clinic.Client((await clinic.LoginClinicAsync()).AccessToken);

        var response = await client.GetAsync("api/v1/profiles");

        var profile = Assert.Single(await SignInFixture.ReadAsync<List<ProfileSummaryDto>>(response));
        Assert.Equal(clinic.TherapistProfile.ClinicProfileId, profile.ProfileId);
        Assert.Equal("Lina Saleh", profile.DisplayName);
        Assert.Equal(ProfileRoles.Therapist, profile.Role);
        Assert.True(profile.HasSecret);
        Assert.False(profile.IsLocked);
        Assert.DoesNotContain("hash", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    // ── unlocking ────────────────────────────────────────────────────────────

    [Fact]
    public async Task ATherapist_UnlocksWithTheirPin_AndGetsATokenThatSaysWhoTheyAre()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        Assert.False(session.MustChangeSecret);
        Assert.Equal(clinic.Therapist.TherapistId, session.TherapistId);
        var claims = ClaimsOf(session.AccessToken);
        Assert.Equal(clinic.ClinicUser.ApplicationUserId.ToString(), claims["sub"]);
        Assert.Equal(clinic.ClinicId.ToString(), claims["ClinicId"]);
        Assert.Equal(clinic.TherapistProfile.ClinicProfileId.ToString(), claims["profileId"]);
        Assert.Equal(clinic.Therapist.TherapistId.ToString(), claims["therapistId"]);
        Assert.Equal(ProfileRoles.Therapist, claims["role"]);
        Assert.Equal(clinic.TherapistProfile.SecretVersion.ToString(), claims["secretVersion"]);
        Assert.InRange(new JwtSecurityTokenHandler().ReadJwtToken(session.AccessToken).ValidTo - DateTime.UtcNow,
            TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

        var patients = await clinic.Client(session.AccessToken).GetAsync("api/v1/admin/patients");
        Assert.Equal(HttpStatusCode.OK, patients.StatusCode);
        Assert.Contains(clinic.Patient.PatientId.ToString(), await patients.Content.ReadAsStringAsync());
        Assert.NotNull((await clinic.ReloadAsync(clinic.TherapistProfile)).LastUnlockedAtUtc);
    }

    [Fact]
    public async Task AnOwner_UnlocksWithTheirPassword()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var session = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        Assert.False(session.MustChangeSecret);
        Assert.Null(session.TherapistId);
        var claims = ClaimsOf(session.AccessToken);
        Assert.Equal(ProfileRoles.Owner, claims["role"]);
        Assert.DoesNotContain("therapistId", claims.Keys);
    }

    [Theory]
    [InlineData(false, 12.0 / 60 / 24)]
    [InlineData(true, 30)]
    public async Task KeepSignedIn_DecidesHowLongItLasts(bool keepSignedIn, double days)
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin, keepSignedIn);
        await clinic.AgeSessionsAsync(PastTheOverlap);
        var refreshed = await SignInFixture.ReadAsync<ProfileSessionDto>(await clinic.RefreshProfileAsync(session.RefreshToken));

        Assert.Equal(keepSignedIn, refreshed.KeepSignedIn);
        var stored = Assert.Single(await clinic.SessionsAsync(), s => s.ClinicProfileId != null);
        Assert.InRange(stored.ExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromDays(days) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(days));
    }

    // The panel locks itself after ten idle minutes. This is the backstop for a browser
    // that doesn't run the panel's script: a profile opened without "keep me signed in"
    // is refused once it has gone unused for longer than the idle limit.
    [Fact]
    public async Task ASharedDevicesProfile_IsRefusedOnceItHasBeenIdleTooLong()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        await clinic.AgeSessionsAsync(AuthSession.IdleLimit + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ASharedDevicesProfile_KeepsGoingWhileItIsUsed()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        // Ten minutes in, still inside the limit: the refresh works and starts the clock again.
        await clinic.AgeSessionsAsync(TimeSpan.FromMinutes(10));
        var refreshed = await SignInFixture.ReadAsync<ProfileSessionDto>(await clinic.RefreshProfileAsync(session.RefreshToken));

        var stored = Assert.Single(await clinic.SessionsAsync(), s => s.ClinicProfileId != null);
        Assert.InRange(stored.ExpiresAtUtc - DateTime.UtcNow, AuthSession.IdleLimit - TimeSpan.FromMinutes(1), AuthSession.IdleLimit);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(refreshed.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ADeviceThatKeepsYouSignedIn_IsNotLockedForIdling()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin, keepSignedIn: true);

        await clinic.AgeSessionsAsync(TimeSpan.FromHours(3));

        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task AWrongPin_AndAProfileThatIsntThere_GetTheSameAnswer()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using var other = await SignInFixture.CreateAsync();
        await clinic.ChangeAsync(clinic.Owner, p => p.Deactivate());

        var wrong = await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.WrongPin);
        var unknown = new[]
        {
            await clinic.TryUnlockAsync(ClinicProfile.ForOwner(clinic.ClinicId, "Never saved"), SignInFixture.OwnerPassword),
            await clinic.TryUnlockAsync(other.TherapistProfile, SignInFixture.Pin),
            await clinic.TryUnlockAsync(clinic.Owner, SignInFixture.OwnerPassword),
        };

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        foreach (var response in unknown)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(await wrong.Content.ReadAsStringAsync(), await response.Content.ReadAsStringAsync());
        }
        Assert.Equal(0, (await other.ReloadAsync(other.TherapistProfile)).FailedAttempts);
    }

    [Fact]
    public async Task AProfileWithNoPin_SaysSo()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await using (var db = clinic.Db())
            await db.ClinicProfiles.Where(p => p.ClinicProfileId == clinic.TherapistProfile.ClinicProfileId)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.SecretHash, (string?)null));

        Assert.Equal(HttpStatusCode.Conflict,
            (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).StatusCode);
    }

    [Theory]
    [InlineData("48291")]
    [InlineData("4829130")]
    [InlineData("٤٨٢٩١٣")]
    [InlineData("")]
    public async Task SomethingThatCantBeAPin_IsRefused_WithoutCostingAnAttempt(string secret)
    {
        await using var clinic = await SignInFixture.CreateAsync();

        var response = await clinic.TryUnlockAsync(clinic.TherapistProfile, secret);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        if (secret != "") Assert.DoesNotContain(secret, await response.Content.ReadAsStringAsync());
        Assert.Equal(0, (await clinic.ReloadAsync(clinic.TherapistProfile)).FailedAttempts);
    }

    // ── the lockout ──────────────────────────────────────────────────────────

    [Fact]
    public async Task FiveWrongPins_LockATherapist_UntilTheOwnerUnlocks()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        for (var i = 1; i < ClinicProfile.MaxFailedAttempts; i++)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.WrongPin)).StatusCode);
        Assert.Equal(HttpStatusCode.Locked,
            (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.WrongPin)).StatusCode);

        // The right PIN doesn't help any more.
        Assert.Equal(HttpStatusCode.Locked,
            (await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).StatusCode);
        Assert.Equal(ClinicProfile.LockedUntilOwnerUnlocks, (await clinic.ReloadAsync(clinic.TherapistProfile)).LockedUntilUtc);

        var profiles = await clinic.Client((await clinic.LoginClinicAsync()).AccessToken)
            .GetFromJsonAsync<List<ProfileSummaryDto>>("api/v1/profiles");
        Assert.Equal([true], profiles!.Where(p => p.IsLocked).Select(p => p.ProfileId == clinic.TherapistProfile.ClinicProfileId));
    }

    [Fact]
    public async Task FiveWrongPasswords_LockAnOwner_ForFifteenMinutes()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        for (var i = 0; i < ClinicProfile.MaxFailedAttempts; i++)
            await clinic.TryUnlockAsync(clinic.Owner, "Wrong-pass-1");

        var lockedUntil = (await clinic.ReloadAsync(clinic.Owner)).LockedUntilUtc!.Value;
        Assert.InRange(lockedUntil - DateTime.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

        await clinic.AgeLockAsync(clinic.Owner, TimeSpan.FromMinutes(13));
        Assert.Equal(HttpStatusCode.Locked,
            (await clinic.TryUnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).StatusCode);

        // Once it has passed, the count starts again at one.
        await clinic.AgeLockAsync(clinic.Owner, TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.TryUnlockAsync(clinic.Owner, "Wrong-pass-1")).StatusCode);
        var after = await clinic.ReloadAsync(clinic.Owner);
        Assert.Equal(1, after.FailedAttempts);
        Assert.Null(after.LockedUntilUtc);
        await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
    }

    [Fact]
    public async Task TheRightPin_ClearsEarlierMistakes()
    {
        await using var clinic = await SignInFixture.CreateAsync();

        // The last allowed attempt included.
        for (var round = 0; round < 2; round++)
        {
            for (var i = 1; i < ClinicProfile.MaxFailedAttempts; i++)
                await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.WrongPin);
            await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

            var profile = await clinic.ReloadAsync(clinic.TherapistProfile);
            Assert.Equal(0, profile.FailedAttempts);
            Assert.Null(profile.LockedUntilUtc);
        }
    }

    [Fact]
    public async Task GuessesSentTogether_StillOnlyGetFiveTries()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var hasher = new CountingHasher(clinic.Hasher);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await using var db = clinic.Db();
            var tokens = new TokenService();
            var service = new ProfileAccessService(db, hasher, new AuthSessionService(db, tokens), tokens,
                NullLogger<ProfileAccessService>.Instance);
            return (await service.UnlockAsync(clinic.ClinicUser.ApplicationUserId, clinic.TherapistProfile.ClinicProfileId,
                new UnlockProfileDto { Secret = $"{100000 + i}" })).Outcome;
        }));

        Assert.DoesNotContain(UnlockOutcome.Ok, outcomes);
        Assert.Equal(ClinicProfile.MaxFailedAttempts, hasher.Checks);
        var profile = await clinic.ReloadAsync(clinic.TherapistProfile);
        Assert.Equal(ClinicProfile.MaxFailedAttempts, profile.FailedAttempts);
        Assert.True(profile.IsLockedAt(DateTime.UtcNow));
    }

    // ── staying unlocked ─────────────────────────────────────────────────────

    [Fact]
    public async Task AnUnlockedProfile_KeepsRefreshing_OnEachDevice()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var here = (await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).RefreshToken;
        var there = (await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).RefreshToken;

        for (var round = 0; round < 3; round++)
        {
            await clinic.AgeSessionsAsync(PastTheOverlap);
            var next = await SignInFixture.ReadAsync<ProfileSessionDto>(await clinic.RefreshProfileAsync(here));
            Assert.NotEqual(here, next.RefreshToken);
            Assert.Equal(HttpStatusCode.OK, (await clinic.Client(next.AccessToken).GetAsync("api/v1/admin/patients")).StatusCode);
            here = next.RefreshToken;
            there = (await SignInFixture.ReadAsync<ProfileSessionDto>(await clinic.RefreshProfileAsync(there))).RefreshToken;
        }
    }

    [Fact]
    public async Task ANewPin_EndsThatProfilesSessions()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var therapist = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        await clinic.ChangeAsync(clinic.TherapistProfile, p => p.SetSecret(clinic.Hasher.Hash(p, "739105"), mustChange: true));

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(therapist.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(owner.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ADeactivatedProfile_CantRefresh()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        await clinic.ChangeAsync(clinic.TherapistProfile, p => p.Deactivate());

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
        Assert.DoesNotContain(await clinic.SessionsAsync(), s => s.ClinicProfileId != null);
    }

    [Fact]
    public async Task ALockedProfile_CantRefresh_UntilTheLockPasses()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        for (var i = 0; i < ClinicProfile.MaxFailedAttempts; i++)
            await clinic.TryUnlockAsync(clinic.Owner, "Wrong-pass-1");

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);

        await clinic.AgeLockAsync(clinic.Owner, ClinicProfile.OwnerLockout);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task ClinicAndProfileTokens_CantStandInForEachOther()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var login = await clinic.LoginClinicAsync();
        var session = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(login.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshAsync(session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task SwitchingProfile_EndsThisDevicesProfile_AndLeavesTheRest()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var login = await clinic.LoginClinicAsync();
        var here = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var there = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var client = clinic.Client(here.AccessToken);

        // Someone else's session is left alone.
        Assert.Equal(HttpStatusCode.NoContent, (await SwitchAsync(client, owner.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SwitchAsync(client, here.RefreshToken)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(here.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(there.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(owner.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshAsync(login.RefreshToken)).StatusCode);
    }

    // ── asking for the management password again ──────────────────────────────

    [Fact]
    public async Task VerifyPassword_ChecksTheOwnersPassword_NotTheClinics()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = clinic.Client((await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);

        Assert.Equal(HttpStatusCode.NoContent, (await VerifyAsync(owner, SignInFixture.OwnerPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(owner, SignInFixture.ClinicPassword)).StatusCode);
        Assert.Equal(1, (await clinic.ReloadAsync(clinic.Owner)).FailedAttempts);

        var therapist = clinic.Client((await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin)).AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await VerifyAsync(therapist, SignInFixture.Pin)).StatusCode);
    }

    [Fact]
    public async Task VerifyPassword_CantBeUsedToGuess()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var owner = clinic.Client((await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).AccessToken);

        for (var i = 0; i < ClinicProfile.MaxFailedAttempts; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(owner, "Wrong-pass-1")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await VerifyAsync(owner, SignInFixture.OwnerPassword)).StatusCode);
    }

    // ── logs ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheLogs_HaveNoSecretsTokensOrNames()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var login = await clinic.LoginClinicAsync();
        await clinic.TryUnlockAsync(clinic.TherapistProfile, SignInFixture.WrongPin);
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        await VerifyAsync(clinic.Client(owner.AccessToken), SignInFixture.OwnerPassword);
        await clinic.RefreshAsync(login.RefreshToken);
        await clinic.RefreshProfileAsync(session.RefreshToken);

        var logs = clinic.Api.Logs.Text;

        Assert.Contains(clinic.TherapistProfile.ClinicProfileId.ToString(), logs);
        foreach (var secret in new[]
                 {
                     SignInFixture.Pin, SignInFixture.WrongPin, SignInFixture.OwnerPassword, SignInFixture.ClinicPassword,
                     login.AccessToken, login.RefreshToken, session.AccessToken, session.RefreshToken,
                     clinic.TherapistProfile.SecretHash!, "Lina Saleh"
                 })
            Assert.DoesNotContain(secret, logs);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("api/v1/profiles/switch", new { refreshToken });

    private static Task<HttpResponseMessage> VerifyAsync(HttpClient client, string password) =>
        client.PostAsJsonAsync("api/v1/auth/verify-password", new { password });

    private static Dictionary<string, string> ClaimsOf(string token) =>
        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
            .ToDictionary(c => c.Type.EndsWith("/role") ? "role" : c.Type, c => c.Value);

    private sealed class CountingHasher(ISecretHasher inner) : ISecretHasher
    {
        private int _checks;
        public int Checks => _checks;

        public string Hash(ClinicProfile profile, string secret) => inner.Hash(profile, secret);

        public bool Verify(ClinicProfile profile, string secret)
        {
            Interlocked.Increment(ref _checks);
            return inner.Verify(profile, secret);
        }
    }
}
