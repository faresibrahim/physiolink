using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PhysioLink.API.RateLimiting;
using PhysioLink.Application.DTOs.Auth;
using PhysioLink.Application.DTOs.Profiles;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// A running API and a throwaway clinic with everyone who can sign in to it: the shared
// clinic login, an owner, a therapist and a patient. All of it goes on dispose.
internal sealed class SignInFixture : IAsyncDisposable
{
    public const string ClinicPassword = "Clinic-pass-1";
    public const string PatientPassword = "Patient-pass-1";
    public const string OwnerPassword = "Owner-pass-1";
    public const string Pin = "482913";
    public const string WrongPin = "111222";

    public Guid ClinicId { get; } = Guid.NewGuid();
    public ApiFactory Api { get; } = new();
    public SecretHasher Hasher { get; } = new();

    public ApplicationUser ClinicUser { get; }
    public ApplicationUser PatientUser { get; }
    public Patient Patient { get; }
    public Therapist Therapist { get; }
    public ClinicProfile TherapistProfile { get; }
    public ClinicProfile Owner { get; }
    public AppointmentSlot Slot { get; }

    private SignInFixture()
    {
        var passwords = new PasswordHasher<ApplicationUser>();

        ClinicUser = new ApplicationUser("Clinic", "Admin", $"{ClinicId:N}@signin.example.test", "", UserRoles.ClinicAdmin, ClinicId);
        ClinicUser.PasswordHash = passwords.HashPassword(ClinicUser, ClinicPassword);

        PatientUser = new ApplicationUser("Sign", "In", null, "", UserRoles.Patient, ClinicId)
        {
            Username = $"signin.{Guid.NewGuid().ToString("N")[..12]}"
        };
        PatientUser.PasswordHash = passwords.HashPassword(PatientUser, PatientPassword);

        Therapist = new Therapist(ClinicId, "Lina", "Saleh", $"lina.{Guid.NewGuid():N}@example.test", "+970599400001", "Test", isActive: true);
        TherapistProfile = ClinicProfile.ForTherapist(Therapist);
        TherapistProfile.SetSecret(Hasher.Hash(TherapistProfile, Pin), mustChange: false);

        Owner = ClinicProfile.ForOwner(ClinicId, "Owner");
        Owner.SetSecret(Hasher.Hash(Owner, OwnerPassword), mustChange: false);

        Patient = new Patient("Sign", "In", "+970599400002", PatientUser.ApplicationUserId, PatientUser.Username, null, "Test fixture")
        {
            ClinicId = ClinicId,
            TherapistId = Therapist.TherapistId
        };

        var slotTime = DateTime.UtcNow.Date.AddDays(3).AddHours(9);
        Slot = new AppointmentSlot
        {
            ClinicId = ClinicId,
            TherapistId = Therapist.TherapistId,
            ScheduledAt = slotTime,
            Status = SlotStatus.Available
        };
    }

    public static async Task<SignInFixture> CreateAsync()
    {
        var fixture = new SignInFixture();
        // Starting the API first applies any pending migration.
        _ = fixture.Api.Services;

        await using var db = fixture.Db();
        db.Clinics.Add(TestClinic.New(fixture.ClinicId, "Sign-in test"));
        db.Users.AddRange(fixture.ClinicUser, fixture.PatientUser);
        db.Therapists.Add(fixture.Therapist);
        db.Patients.Add(fixture.Patient);
        db.ClinicProfiles.AddRange(fixture.TherapistProfile, fixture.Owner);
        db.AppointmentSlots.Add(fixture.Slot);
        await db.SaveChangesAsync();
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        await Api.DisposeAsync();
        await using var db = Db();
        await TestClinic.RemoveAsync(db, ClinicId);
    }

    public PhysioLinkDbContext Db()
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(ClinicId));
    }

    // ── calling the API ──────────────────────────────────────────────────────

    // Sends the internal key, as the panel does, so the rate limits stay out of the way.
    public HttpClient Client(string? accessToken = null)
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Add(RateLimitingExtensions.InternalApiKeyHeader, ApiFactory.InternalApiKey);
        if (accessToken != null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public Task<HttpResponseMessage> LoginAsync(object credentials) =>
        Client().PostAsJsonAsync("api/v1/auth/login", credentials);

    public async Task<AuthResponseDto> LoginClinicAsync(string password = ClinicPassword) =>
        await ReadAsync<AuthResponseDto>(await LoginAsync(new { email = ClinicUser.Email, password }));

    public async Task<AuthResponseDto> LoginPatientAsync(string password = PatientPassword) =>
        await ReadAsync<AuthResponseDto>(await LoginAsync(new { username = PatientUser.Username, password }));

    public async Task<HttpResponseMessage> TryUnlockAsync(ClinicProfile profile, string secret, bool keepSignedIn = false)
    {
        _clinicToken ??= (await LoginClinicAsync()).AccessToken;
        return await Client(_clinicToken).PostAsJsonAsync(
            $"api/v1/profiles/{profile.ClinicProfileId}/unlock", new { secret, keepSignedIn });
    }

    private string? _clinicToken;

    public async Task<ProfileSessionDto> UnlockAsync(ClinicProfile profile, string secret, bool keepSignedIn = false) =>
        await ReadAsync<ProfileSessionDto>(await TryUnlockAsync(profile, secret, keepSignedIn));

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        Client().PostAsJsonAsync("api/v1/auth/refresh", new { refreshToken });

    public Task<HttpResponseMessage> RefreshProfileAsync(string refreshToken) =>
        Client().PostAsJsonAsync("api/v1/profiles/refresh", new { refreshToken });

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    // ── looking at and changing the database ─────────────────────────────────

    public async Task<ClinicProfile> ReloadAsync(ClinicProfile profile)
    {
        await using var db = Db();
        return await db.ClinicProfiles.AsNoTracking().SingleAsync(p => p.ClinicProfileId == profile.ClinicProfileId);
    }

    public async Task ChangeAsync(ClinicProfile profile, Action<ClinicProfile> change)
    {
        await using var db = Db();
        change(await db.ClinicProfiles.SingleAsync(p => p.ClinicProfileId == profile.ClinicProfileId));
        await db.SaveChangesAsync();
    }

    // The owner's assistant switch, off for a new clinic.
    public async Task SetAssistantAsync(bool enabled)
    {
        await using var db = Db();
        var clinic = await db.Clinics.SingleAsync(c => c.ClinicId == ClinicId);
        clinic.AssistantEnabled = enabled;
        await db.SaveChangesAsync();
    }

    // As if a manager (or support) had just handed out this PIN or password.
    public Task MakeTemporaryAsync(ClinicProfile profile, string secret) =>
        ChangeAsync(profile, p => p.SetSecret(Hasher.Hash(p, secret), mustChange: true));

    public async Task<List<AuthSession>> SessionsAsync()
    {
        await using var db = Db();
        return await db.AuthSessions.AsNoTracking()
            .Where(s => s.ApplicationUserId == ClinicUser.ApplicationUserId || s.ApplicationUserId == PatientUser.ApplicationUserId)
            .ToListAsync();
    }

    // Makes this clinic's sessions look as if that much time has passed.
    public async Task AgeSessionsAsync(TimeSpan by)
    {
        await using var db = Db();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE "AuthSessions"
            SET "RotatedAtUtc" = "RotatedAtUtc" - {by}, "ExpiresAtUtc" = "ExpiresAtUtc" - {by}
            WHERE "ApplicationUserId" = {ClinicUser.ApplicationUserId}
            """);
    }

    public async Task AgeLockAsync(ClinicProfile profile, TimeSpan by)
    {
        await using var db = Db();
        await db.Database.ExecuteSqlAsync($"""
            UPDATE "ClinicProfiles" SET "LockedUntilUtc" = "LockedUntilUtc" - {by}
            WHERE "ClinicProfileId" = {profile.ClinicProfileId}
            """);
    }
}
