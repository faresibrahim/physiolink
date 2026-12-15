using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Domain.Entities;

namespace PhysioLink.Tests;

// Replacing one's own PIN or password: forced while it is a temporary one, and any time
// after that. EndpointAccessTests covers what a temporary one opens (nothing else).
public class ProfileSecretChangeTests
{
    private const string NewPin = "730518";
    private const string NewPassword = "Another-pass-2";

    [Fact]
    public async Task ATemporaryPin_IsReplaced_AndThenThePanelOpens()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        await clinic.MakeTemporaryAsync(clinic.TherapistProfile, "905172");
        var temporary = await clinic.UnlockAsync(clinic.TherapistProfile, "905172");

        var refused = await clinic.Client(temporary.AccessToken).GetAsync("api/v1/admin/patients");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("must_change_secret", await CodeOf(refused));

        var changed = await SignInFixture.ReadAsync<ProfileSessionDto>(await ChangeAsync(clinic, temporary, "905172", NewPin));

        Assert.False(changed.MustChangeSecret);
        Assert.Equal(temporary.ProfileId, changed.ProfileId);
        Assert.Equal(clinic.Therapist.TherapistId, changed.TherapistId);
        var patients = await clinic.Client(changed.AccessToken).GetAsync("api/v1/admin/patients");
        Assert.Contains(clinic.Patient.PatientId.ToString(), await patients.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.TryUnlockAsync(clinic.TherapistProfile, "905172")).StatusCode);
        Assert.False((await clinic.UnlockAsync(clinic.TherapistProfile, NewPin)).MustChangeSecret);
    }

    [Fact]
    public async Task AnOwner_ChangesTheirPassword_WithTheSameEndpoint()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        var changed = await SignInFixture.ReadAsync<ProfileSessionDto>(
            await ChangeAsync(clinic, session, SignInFixture.OwnerPassword, NewPassword));

        Assert.Equal(ProfileRoles.Owner, changed.Role);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.TryUnlockAsync(clinic.Owner, SignInFixture.OwnerPassword)).StatusCode);
        await clinic.UnlockAsync(clinic.Owner, NewPassword);
    }

    [Theory]
    [InlineData(false, 12.0 / 60 / 24)]
    [InlineData(true, 30)]
    public async Task ThisDevice_StaysSignedIn_AndTheOthersDont(bool keepSignedIn, double days)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var here = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin, keepSignedIn);
        var there = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        var changed = await SignInFixture.ReadAsync<ProfileSessionDto>(await ChangeAsync(clinic, here, SignInFixture.Pin, NewPin));

        Assert.Equal(keepSignedIn, changed.KeepSignedIn);
        var stored = Assert.Single(await clinic.SessionsAsync(), s => s.SecretVersion == clinic.TherapistProfile.SecretVersion + 1);
        Assert.InRange(stored.ExpiresAtUtc - DateTime.UtcNow, TimeSpan.FromDays(days) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(days));
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(changed.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(here.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clinic.RefreshProfileAsync(there.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(owner.RefreshToken)).StatusCode);
    }

    [Theory]
    [InlineData("73051", "invalid_secret")]
    [InlineData("7305182", "invalid_secret")]
    [InlineData("٧٣٠٥١٨", "invalid_secret")]
    [InlineData("73051a", "invalid_secret")]
    [InlineData("000000", "weak_secret")]
    [InlineData("123456", "weak_secret")]
    [InlineData("888888", "weak_secret")]
    [InlineData(SignInFixture.Pin, "same_secret")]
    public async Task ABadNewPin_IsRefused_WithoutCostingAnAttempt(string newPin, string code)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        await AssertRefusedAsync(clinic, clinic.TherapistProfile, session, SignInFixture.Pin, newPin, code);
    }

    [Theory]
    [InlineData("Short-1", "invalid_secret")]
    [InlineData("          ", null)]
    [InlineData(SignInFixture.OwnerPassword, "same_secret")]
    public async Task ABadNewPassword_IsRefused_WithoutCostingAnAttempt(string newPassword, string? code)
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);

        await AssertRefusedAsync(clinic, clinic.Owner, session, SignInFixture.OwnerPassword, newPassword, code);
    }

    [Fact]
    public async Task AWrongCurrentPin_CountsTowardsTheLockout()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);

        // Can't be a PIN at all, so it isn't a guess.
        Assert.Equal("wrong_secret", await CodeOf(await ChangeAsync(clinic, session, "abc", NewPin)));
        Assert.Equal(0, (await clinic.ReloadAsync(clinic.TherapistProfile)).FailedAttempts);

        for (var i = 1; i < ClinicProfile.MaxFailedAttempts; i++)
        {
            var wrong = await ChangeAsync(clinic, session, SignInFixture.WrongPin, NewPin);
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            Assert.Equal("wrong_secret", await CodeOf(wrong));
        }
        Assert.Equal(HttpStatusCode.Locked, (await ChangeAsync(clinic, session, SignInFixture.WrongPin, NewPin)).StatusCode);
        var locked = await ChangeAsync(clinic, session, SignInFixture.Pin, NewPin);
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        Assert.Equal("locked", await CodeOf(locked));
    }

    [Fact]
    public async Task ASessionThatIsOver_CantChangeAnything()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var owner = await clinic.UnlockAsync(clinic.Owner, SignInFixture.OwnerPassword);
        var client = clinic.Client(session.AccessToken);

        // Someone else's session, then this one after leaving the profile.
        session.RefreshToken = owner.RefreshToken;
        Assert.Equal(HttpStatusCode.Unauthorized, (await ChangeAsync(clinic, session, SignInFixture.WrongPin, NewPin)).StatusCode);
        session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        await client.PostAsJsonAsync("api/v1/profiles/switch", new { refreshToken = session.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, (await ChangeAsync(clinic, session, SignInFixture.Pin, NewPin)).StatusCode);

        var after = await clinic.ReloadAsync(clinic.TherapistProfile);
        Assert.Equal(0, after.FailedAttempts);
        Assert.Equal(clinic.TherapistProfile.SecretVersion, after.SecretVersion);
    }

    [Fact]
    public async Task ChangesSentTogether_OnlyOneWins()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        var pins = new[] { "730518", "730519", "730520", "730521" };

        var responses = await Task.WhenAll(pins.Select(pin => ChangeAsync(clinic, session, SignInFixture.Pin, pin)));

        var winner = Assert.Single(pins.Zip(responses), r => r.Second.StatusCode == HttpStatusCode.OK).First;
        Assert.Equal(clinic.TherapistProfile.SecretVersion + 1, (await clinic.ReloadAsync(clinic.TherapistProfile)).SecretVersion);
        await clinic.UnlockAsync(clinic.TherapistProfile, winner);
    }

    [Fact]
    public async Task TheLogs_HaveNoSecretsOrTokens()
    {
        await using var clinic = await SignInFixture.CreateAsync();
        var session = await clinic.UnlockAsync(clinic.TherapistProfile, SignInFixture.Pin);
        await ChangeAsync(clinic, session, SignInFixture.WrongPin, NewPin);
        var changed = await SignInFixture.ReadAsync<ProfileSessionDto>(await ChangeAsync(clinic, session, SignInFixture.Pin, NewPin));
        var hash = (await clinic.ReloadAsync(clinic.TherapistProfile)).SecretHash!;

        var logs = clinic.Api.Logs.Text;

        Assert.Contains($"Secret change for profile {clinic.TherapistProfile.ClinicProfileId}: Ok", logs);
        foreach (var secret in new[]
                 {
                     SignInFixture.Pin, SignInFixture.WrongPin, NewPin, hash,
                     session.AccessToken, session.RefreshToken, changed.AccessToken, changed.RefreshToken
                 })
            Assert.DoesNotContain(secret, logs);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static Task<HttpResponseMessage> ChangeAsync(SignInFixture clinic, ProfileSessionDto session, string currentSecret, string newSecret) =>
        clinic.Client(session.AccessToken).PostAsJsonAsync("api/v1/profiles/me/secret",
            new { currentSecret, newSecret, refreshToken = session.RefreshToken });

    private static async Task AssertRefusedAsync(SignInFixture clinic, ClinicProfile profile, ProfileSessionDto session,
        string current, string newSecret, string? code)
    {
        var response = await ChangeAsync(clinic, session, current, newSecret);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, await CodeOf(response));
        Assert.DoesNotContain(newSecret, await response.Content.ReadAsStringAsync());
        var after = await clinic.ReloadAsync(profile);
        Assert.Equal(0, after.FailedAttempts);
        Assert.Equal(profile.SecretVersion, after.SecretVersion);
        Assert.Equal(HttpStatusCode.OK, (await clinic.RefreshProfileAsync(session.RefreshToken)).StatusCode);
    }

    private static async Task<string?> CodeOf(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
