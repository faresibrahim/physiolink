using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PhysioLink.API.RateLimiting;
using PhysioLink.API.Support;
using PhysioLink.Application.DTOs.Support;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// The PhysioLink support endpoints, called over HTTP on the in-memory API. Each test
// starts its own API (its own rate-limit counters) and brings its own two clinics,
// removed afterwards.
public class SupportEndpointTests : IAsyncLifetime
{
    private const string Key = "support-key-for-tests-0123456789abcdef";
    private const string Password = "Temp-password-1";
    private const string Clinics = "api/internal/support/clinics";

    private readonly Guid _clinic = Guid.NewGuid();
    private readonly Guid _otherClinic = Guid.NewGuid();
    private readonly SecretHasher _hasher = new();

    // ── the key ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task WithoutTheRightKey_EveryEndpointRefuses()
    {
        var owner = await AddOwnerAsync("Owner");
        await using var api = new ApiFactory(Key);

        foreach (var key in new[] { null, "", "wrong" })
        {
            var client = Client(api, key);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Clinics)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await CreateAsync(client, _clinic, "Another")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await ResetAsync(client, owner, Password)).StatusCode);
        }

        Assert.Equal("Owner", Assert.Single(await ProfilesAsync()).DisplayName);
        Assert.Equal(1, (await ProfileAsync(owner)).SecretVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("support-key-for-tests-0123456789abcdex")]
    [InlineData("support-key-for-tests-0123456789abcde")]
    [InlineData("SUPPORT-KEY-FOR-TESTS-0123456789ABCDEF")]
    public async Task ANearMissOfTheKey_IsRefused(string key)
    {
        await using var api = new ApiFactory(Key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(api, key).GetAsync(Clinics)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("only-31-characters-long-key-123")]
    public async Task WithNoUsableKeyConfigured_TheEndpointsDoNotExist(string? configured)
    {
        var owner = await AddOwnerAsync("Owner");
        await using var api = new ApiFactory(configured);

        foreach (var key in new[] { null, configured, Key })
        {
            var client = Client(api, key);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Clinics)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await CreateAsync(client, _clinic, "Another")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(client, owner, Password)).StatusCode);
        }

        Assert.Single(await ProfilesAsync());
    }

    [Fact]
    public async Task AnUnlockedOwner_DoesNotOpenSupport()
    {
        await using var api = new ApiFactory(Key);
        string token;
        using (var scope = api.Services.CreateScope())
            token = scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateProfileToken(
                ClinicProfile.ForOwner(_clinic, "Owner"),
                new ApplicationUser("Clinic", "Admin", "admin@example.test", "not-a-real-hash", "ClinicAdmin", _clinic));

        var client = Client(api, key: null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // The token itself is good...
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("api/v1/admin/therapists")).StatusCode);
        // ...but it isn't the support key.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Clinics)).StatusCode);
    }

    // ── listing ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheList_ShowsEachClinicWithItsOwnOwners_AndNoTherapists()
    {
        var owner = await AddOwnerAsync("Owner", locked: true);
        await AddTherapistAsync();
        await using var api = new ApiFactory(Key);

        var clinics = await Client(api).GetFromJsonAsync<List<SupportClinicDto>>(Clinics);

        var listed = Assert.Single(clinics!.Single(c => c.ClinicId == _clinic).Owners);
        Assert.Equal(owner, listed.ProfileId);
        Assert.Equal("Owner", listed.DisplayName);
        Assert.True(listed.IsLocked);
        Assert.Empty(clinics!.Single(c => c.ClinicId == _otherClinic).Owners);
    }

    // ── creating an owner ────────────────────────────────────────────────────

    [Fact]
    public async Task CreatingAnOwner_GivesThemATemporaryPassword()
    {
        await using var api = new ApiFactory(Key);

        var response = await CreateAsync(Client(api), _clinic, "  مدير العيادة ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<SupportOwnerDto>();
        var profile = await ProfileAsync(created!.ProfileId);
        Assert.Equal(_clinic, profile.ClinicId);
        Assert.Equal("مدير العيادة", profile.DisplayName);
        Assert.Equal(ProfileRoles.Owner, profile.Role);
        Assert.Null(profile.TherapistId);
        Assert.True(profile.MustChangeSecret);
        Assert.True(_hasher.Verify(profile, Password));
        Assert.DoesNotContain(profile.SecretHash!, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CreatingAnOwner_TwiceWithTheSameName_IsRefused()
    {
        await using var api = new ApiFactory(Key);
        var client = Client(api);

        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(client, _clinic, "Rana Odeh")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await CreateAsync(client, _clinic, "rana odeh ")).StatusCode);
        // A second owner, or the same name in another clinic, is fine.
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(client, _clinic, "Sami Odeh")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await CreateAsync(client, _otherClinic, "Rana Odeh")).StatusCode);

        Assert.Equal(2, (await ProfilesAsync()).Count(p => p.ClinicId == _clinic));
    }

    [Fact]
    public async Task CreatingAnOwner_InAnUnknownClinic_IsNotFound()
    {
        await using var api = new ApiFactory(Key);
        Assert.Equal(HttpStatusCode.NotFound, (await CreateAsync(Client(api), Guid.NewGuid(), "Owner")).StatusCode);
    }

    [Theory]
    [InlineData("Owner", "sh0rt!!")]
    [InlineData("Owner", "          ")]
    [InlineData("   ", Password)]
    public async Task BadInput_IsRefused_WithoutRepeatingThePassword(string name, string password)
    {
        await using var api = new ApiFactory(Key);

        var response = await CreateAsync(Client(api), _clinic, name, password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(password, await response.Content.ReadAsStringAsync());
        Assert.Empty(await ProfilesAsync());
    }

    // ── resetting a password ─────────────────────────────────────────────────

    [Fact]
    public async Task AReset_ReplacesThePassword_ClearsTheLockout_AndEndsSessions()
    {
        var owner = await AddOwnerAsync("Owner", "Old-password-1", locked: true);
        var before = await ProfileAsync(owner);
        await using var api = new ApiFactory(Key);

        Assert.Equal(HttpStatusCode.OK, (await ResetAsync(Client(api), owner, Password)).StatusCode);

        var after = await ProfileAsync(owner);
        Assert.True(_hasher.Verify(after, Password));
        Assert.False(_hasher.Verify(after, "Old-password-1"));
        Assert.True(after.MustChangeSecret);
        Assert.Null(after.LockedUntilUtc);
        Assert.Equal(0, after.FailedAttempts);
        Assert.Equal(before.SecretVersion + 1, after.SecretVersion);
    }

    [Fact]
    public async Task AReset_NeverTouchesATherapist()
    {
        var therapistProfile = await AddTherapistAsync();
        await using var api = new ApiFactory(Key);

        Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(Client(api), therapistProfile, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ResetAsync(Client(api), Guid.NewGuid(), Password)).StatusCode);

        var profile = await ProfileAsync(therapistProfile);
        Assert.Null(profile.SecretHash);
        Assert.Equal(1, profile.SecretVersion);
    }

    [Fact]
    public async Task AReset_OfAnInactiveOwner_IsRefused()
    {
        var owner = await AddOwnerAsync("Owner", "Old-password-1", active: false);
        await using var api = new ApiFactory(Key);

        Assert.Equal(HttpStatusCode.Conflict, (await ResetAsync(Client(api), owner, Password)).StatusCode);
        Assert.True(_hasher.Verify(await ProfileAsync(owner), "Old-password-1"));
    }

    [Fact]
    public async Task AReset_WithAShortPassword_IsRefused()
    {
        var owner = await AddOwnerAsync("Owner", "Old-password-1");
        await using var api = new ApiFactory(Key);

        Assert.Equal(HttpStatusCode.BadRequest, (await ResetAsync(Client(api), owner, "short")).StatusCode);
        Assert.True(_hasher.Verify(await ProfileAsync(owner), "Old-password-1"));
    }

    // ── rate limit and logs ──────────────────────────────────────────────────

    [Fact]
    public async Task TenCallsAMinute_AndWrongKeysCannotUseThemUp()
    {
        await using var api = new ApiFactory(Key);
        var wrong = Client(api, "wrong");
        // Neither of these gets a caller past the limit.
        wrong.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);

        for (var i = 0; i < 12; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Clinics);
            request.Headers.Add("X-Forwarded-For", $"203.0.113.{i}");
            var expected = i < 10 ? HttpStatusCode.Unauthorized : HttpStatusCode.TooManyRequests;
            Assert.Equal(expected, (await wrong.SendAsync(request)).StatusCode);
        }

        var right = Client(api);
        for (var i = 0; i < 11; i++)
        {
            var expected = i < 10 ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests;
            Assert.Equal(expected, (await right.GetAsync(Clinics)).StatusCode);
        }
    }

    [Fact]
    public async Task TheLogs_SayWhatHappened_WithoutSecretsOrNames()
    {
        await using var api = new ApiFactory(Key);
        var client = Client(api);

        var created = await (await CreateAsync(client, _clinic, "Rana Odeh")).Content.ReadFromJsonAsync<SupportOwnerDto>();
        await ResetAsync(client, created!.ProfileId, "Another-password-2");
        await CreateAsync(client, _clinic, "Rana Odeh", "short");
        await Client(api, "a-wrong-key").GetAsync(Clinics);

        var logs = api.Logs.Text;
        Assert.Contains($"Support created owner profile {created.ProfileId} in clinic {_clinic}", logs);
        Assert.Contains($"Support reset the password of owner profile {created.ProfileId}", logs);
        Assert.Contains("Support call rejected", logs);

        var hash = (await ProfileAsync(created.ProfileId)).SecretHash!;
        foreach (var secret in new[] { Password, "Another-password-2", Key, "a-wrong-key", hash, "Rana Odeh" })
            Assert.DoesNotContain(secret, logs);
    }

    // ── fixture ──────────────────────────────────────────────────────────────

    private static HttpClient Client(ApiFactory api, string? key = Key)
    {
        var client = api.CreateClient();
        if (key != null)
            client.DefaultRequestHeaders.TryAddWithoutValidation(SupportKey.HeaderName, key);
        return client;
    }

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, Guid clinicId, string name, string password = Password) =>
        client.PostAsJsonAsync($"{Clinics}/{clinicId}/owners", new { displayName = name, temporaryPassword = password });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, Guid profileId, string password) =>
        client.PostAsJsonAsync($"api/internal/support/owners/{profileId}/reset-password", new { temporaryPassword = password });

    private PhysioLinkDbContext Context()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(_clinic));
    }

    private async Task<List<ClinicProfile>> ProfilesAsync()
    {
        await using var db = Context();
        return await db.ClinicProfiles.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ClinicId == _clinic || p.ClinicId == _otherClinic)
            .ToListAsync();
    }

    private async Task<ClinicProfile> ProfileAsync(Guid profileId) =>
        (await ProfilesAsync()).Single(p => p.ClinicProfileId == profileId);

    private async Task<Guid> AddOwnerAsync(string name, string? password = null, bool locked = false, bool active = true)
    {
        await using var db = Context();
        var owner = ClinicProfile.ForOwner(_clinic, name);
        if (password != null) owner.SetSecret(_hasher.Hash(owner, password), mustChange: false);
        if (!active) owner.Deactivate();
        db.ClinicProfiles.Add(owner);
        if (locked)
        {
            db.Entry(owner).Property(p => p.FailedAttempts).CurrentValue = 5;
            db.Entry(owner).Property(p => p.LockedUntilUtc).CurrentValue = DateTime.UtcNow.AddMinutes(15);
        }
        await db.SaveChangesAsync();
        return owner.ClinicProfileId;
    }

    private async Task<Guid> AddTherapistAsync()
    {
        await using var db = Context();
        var therapist = new Therapist(_clinic, "Dana", "Saleh", $"{Guid.NewGuid():N}@example.test", "+970599500001", "Test", isActive: true);
        var profile = ClinicProfile.ForTherapist(therapist);
        db.Therapists.Add(therapist);
        db.ClinicProfiles.Add(profile);
        await db.SaveChangesAsync();
        return profile.ClinicProfileId;
    }

    public async Task InitializeAsync()
    {
        await using var db = Context();
        foreach (var (id, name) in new[] { (_clinic, "Support Test A"), (_otherClinic, "Support Test B") })
            db.Clinics.Add(new Clinic(name, "Addr", "+970599500002", $"{id:N}@example.test", true) { ClinicId = id });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Context();
        foreach (var table in new[] { "ClinicProfiles", "Therapists", "Clinics" })
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\" WHERE \"ClinicId\" IN ({{0}}, {{1}})", _clinic, _otherClinic);
    }
}
