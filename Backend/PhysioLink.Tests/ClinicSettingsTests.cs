using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PhysioLink.Application.ClinicalNotes.Templates;
using PhysioLink.Application.DTOs.Clinics;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.Interfaces;
using PhysioLink.Application.Services;
using PhysioLink.Application.Validators.Clinics;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The admin panel Settings page's service against a real Postgres (TestDb). Each
// test brings its own two clinics and removes every row it created afterwards.
public class ClinicSettingsServiceTests : IAsyncLifetime
{
    // Smallest valid headers for each accepted type; the service only reads signatures.
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
    private static readonly byte[] Webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();

    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    private static ClinicSettingsService Service(PhysioLinkDbContext db, Guid clinicId) =>
        new(db, new FakeClinicService(clinicId));

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);
        var clinicA = new Clinic("Settings Test A", "Old address A", "+970599200001", $"a.{Guid.NewGuid():N}@example.test", true);
        var clinicB = new Clinic("Settings Test B", "Old address B", "+970599200002", $"b.{Guid.NewGuid():N}@example.test", true);
        typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicA, _clinicA);
        typeof(Clinic).GetProperty(nameof(Clinic.ClinicId))!.SetValue(clinicB, _clinicB);
        db.Clinics.AddRange(clinicA, clinicB);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        // Raw SQL so soft-deleted logos (hidden by the query filter) go too.
        await using var db = Context(_clinicA);
        var ids = new object[] { _clinicA, _clinicB };
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"ClinicLogos\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Clinics\" WHERE \"ClinicId\" IN ({0}, {1})", ids);
    }

    [Fact]
    public async Task Update_ChangesOnlyTheCurrentClinic()
    {
        await using (var db = Context(_clinicA))
        {
            var result = await Service(db, _clinicA).UpdateAsync(new UpdateClinicSettingsDto
            {
                Name = "  عيادة الاختبار  ",
                Address = "Main St 1, Hebron",
                PhoneNumber = "+970599299999",
                Email = "front@clinic-a.example.test"
            });

            Assert.NotNull(result);
            Assert.Equal("عيادة الاختبار", result!.Name); // trimmed
            Assert.Equal("Main St 1, Hebron", result.Address);
            Assert.False(result.HasLogo);
        }

        await using (var db = Context(_clinicB))
        {
            var b = await Service(db, _clinicB).GetAsync();
            Assert.Equal("Settings Test B", b!.Name);
            Assert.Equal("Old address B", b.Address);
        }
    }

    [Fact]
    public async Task AssistantSwitch_StartsOff_AndTurnsOnAndOffForTheCurrentClinicOnly()
    {
        await using (var db = Context(_clinicA))
            Assert.False((await Service(db, _clinicA).GetAsync())!.AssistantEnabled);

        await using (var db = Context(_clinicA))
            Assert.True((await Service(db, _clinicA).SetAssistantEnabledAsync(true))!.AssistantEnabled);

        await using (var db = Context(_clinicA))
            Assert.True((await Service(db, _clinicA).GetAsync())!.AssistantEnabled);

        // Another clinic's switch is its own.
        await using (var db = Context(_clinicB))
            Assert.False((await Service(db, _clinicB).GetAsync())!.AssistantEnabled);

        await using (var db = Context(_clinicA))
            Assert.False((await Service(db, _clinicA).SetAssistantEnabledAsync(false))!.AssistantEnabled);
    }

    [Fact]
    public async Task Logo_IsStoredReplacedAndScopedToTheClinic()
    {
        await using (var db = Context(_clinicA))
        {
            var first = await Service(db, _clinicA).SetLogoAsync(Png);
            Assert.True(first!.HasLogo);
            Assert.NotNull(first.LogoUpdatedAt);
        }

        await using (var db = Context(_clinicA))
        {
            // Replacing keeps one row and switches the type to what the bytes are.
            await Service(db, _clinicA).SetLogoAsync(Jpeg);
            var logo = await Service(db, _clinicA).GetLogoAsync();
            Assert.Equal("image/jpeg", logo!.ContentType);
            Assert.Equal(Jpeg, logo.Content);

            var rows = await db.Database
                .SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ClinicLogos\" WHERE \"ClinicId\" = {0}", _clinicA)
                .SingleAsync();
            Assert.Equal(1, rows);
        }

        await using (var db = Context(_clinicB))
        {
            Assert.Null(await Service(db, _clinicB).GetLogoAsync());
            Assert.False((await Service(db, _clinicB).GetAsync())!.HasLogo);
        }

        // The printed letterhead sees the logo for its own clinic only.
        await using (var db = Context(_clinicA))
            Assert.True((await NoteService(db, _clinicA).GetLetterheadAsync())!.HasLogo);
        await using (var db = Context(_clinicB))
            Assert.False((await NoteService(db, _clinicB).GetLetterheadAsync())!.HasLogo);
    }

    [Fact]
    public async Task Logo_CanBeRemovedAndAddedAgain()
    {
        await using (var db = Context(_clinicA))
            await Service(db, _clinicA).SetLogoAsync(Webp);

        await using (var db = Context(_clinicA))
        {
            Assert.True(await Service(db, _clinicA).RemoveLogoAsync());
            Assert.False(await Service(db, _clinicA).RemoveLogoAsync());
            Assert.Null(await Service(db, _clinicA).GetLogoAsync());
        }

        // The unique index only counts live logos, so a new one can follow.
        await using (var db = Context(_clinicA))
        {
            var again = await Service(db, _clinicA).SetLogoAsync(Png);
            Assert.True(again!.HasLogo);
        }
    }

    [Fact]
    public async Task Logo_RejectsEmptyOversizedAndNonImageFiles()
    {
        await using var db = Context(_clinicA);
        var service = Service(db, _clinicA);

        await Assert.ThrowsAsync<LogoValidationException>(() => service.SetLogoAsync([]));

        var tooBig = new byte[ClinicSettingsService.MaxLogoBytes + 1];
        Png.CopyTo(tooBig, 0);
        await Assert.ThrowsAsync<LogoValidationException>(() => service.SetLogoAsync(tooBig));

        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray();
        await Assert.ThrowsAsync<LogoValidationException>(() => service.SetLogoAsync(svg));

        Assert.Null(await service.GetLogoAsync());
    }

    [Fact]
    public async Task NoClinicInContext_ReadsNothing()
    {
        await using var db = Context(_clinicA);
        var service = new ClinicSettingsService(db, new NoClinic());

        Assert.Null(await service.GetAsync());
        Assert.Null(await service.UpdateAsync(new UpdateClinicSettingsDto { Name = "x", Address = "x", PhoneNumber = "1", Email = "a@b.c" }));
        Assert.Null(await service.SetLogoAsync(Png));
        Assert.Null(await service.SetAssistantEnabledAsync(true));
        Assert.False(await service.RemoveLogoAsync());
    }

    private sealed class NoClinic : ICurrentClinicService
    {
        public Guid? GetCurrentClinicId() => null;
        public Guid? GetCurrentProfileId() => null;
        public string? GetCurrentRole() => null;
        public Guid? GetCurrentTherapistId() => null;
    }

    private static ClinicalNoteService NoteService(PhysioLinkDbContext db, Guid clinicId) =>
        new(db, new FakeClinicService(clinicId), ClinicalNoteTemplateRegistry.CreateDefault(),
            NullLogger<ClinicalNoteService>.Instance);
}

// No database: image detection and the request validators.
public class ClinicSettingsRulesTests
{
    [Theory]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "image/png")]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }, "image/jpeg")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)] // GIF
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46 }, null)]             // PDF
    public void DetectImageType_ReadsTheSignature(byte[] bytes, string? expected)
    {
        Assert.Equal(expected, ClinicSettingsService.DetectImageType(bytes));
    }

    [Fact]
    public void AssistantValidator_RequiresOnOrOff()
    {
        var validator = new UpdateAssistantSettingsValidator();

        Assert.True(validator.Validate(new UpdateAssistantSettingsDto { Enabled = false }).IsValid);
        Assert.True(validator.Validate(new UpdateAssistantSettingsDto { Enabled = true }).IsValid);
        Assert.False(validator.Validate(new UpdateAssistantSettingsDto()).IsValid);
    }

    [Fact]
    public void UpdateValidator_RequiresEveryFieldAndAValidEmail()
    {
        var validator = new UpdateClinicSettingsValidator();

        var ok = validator.Validate(new UpdateClinicSettingsDto
        {
            Name = "Clinic", Address = "Street", PhoneNumber = "+970599000000", Email = "info@clinic.example"
        });
        Assert.True(ok.IsValid);

        var bad = validator.Validate(new UpdateClinicSettingsDto
        {
            Name = "", Address = new string('a', 501), PhoneNumber = new string('1', 21), Email = "not-an-email"
        });
        Assert.Equal(
            new[] { "Address", "Email", "Name", "PhoneNumber" },
            bad.Errors.Select(e => e.PropertyName).Distinct().OrderBy(n => n));
    }

    [Fact]
    public void PasswordValidator_RequiresALongNewPasswordThatDiffers()
    {
        var validator = new ChangeAdminPasswordValidator();

        Assert.True(validator.Validate(new ChangeAdminPasswordDto { CurrentPassword = "old-secret", NewPassword = "new-secret-1" }).IsValid);
        Assert.False(validator.Validate(new ChangeAdminPasswordDto { CurrentPassword = "old-secret", NewPassword = "short" }).IsValid);
        Assert.False(validator.Validate(new ChangeAdminPasswordDto { CurrentPassword = "same-secret", NewPassword = "same-secret" }).IsValid);
        Assert.False(validator.Validate(new ChangeAdminPasswordDto { CurrentPassword = "", NewPassword = "new-secret-1" }).IsValid);
    }
}

// The shared clinic login's password change, with hand-written fakes.
public class ChangeAdminPasswordTests
{
    private readonly PasswordHasher<ApplicationUser> _hasher = new();
    private readonly InMemoryUsers _users = new();
    private readonly FakeSessions _sessions = new();
    private readonly ApplicationUser _admin;

    public ChangeAdminPasswordTests()
    {
        _admin = new ApplicationUser("Clinic", "Admin", "admin@clinic.example.test", "", "ClinicAdmin", Guid.NewGuid());
        _admin.PasswordHash = _hasher.HashPassword(_admin, "current-pass");
        _users.Add(_admin);
    }

    // The patient repository is never touched by this flow.
    private AuthService Service() => new(_hasher, new FakeTokens(), _users, null!, _sessions);

    [Fact]
    public async Task RightCurrentPassword_SetsTheNewOne_AndSignsOutTheOtherDevices()
    {
        var result = await Service().ChangePasswordWithCurrentAsync(_admin.ApplicationUserId, "current-pass", "brand-new-pass");

        Assert.NotNull(result);
        Assert.Equal("ClinicAdmin", result!.Role);
        Assert.Equal("clinic-access", result.AccessToken);
        Assert.Equal("clinic-refresh", result.RefreshToken);
        // The new session starts after the others end, or it would end with them.
        Assert.Equal([$"end all {_admin.ApplicationUserId}", $"start {_admin.ApplicationUserId}"], _sessions.Calls);
        Assert.NotEqual(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_admin, _admin.PasswordHash, "brand-new-pass"));
        Assert.Equal(PasswordVerificationResult.Failed, _hasher.VerifyHashedPassword(_admin, _admin.PasswordHash, "current-pass"));
    }

    [Fact]
    public async Task WrongCurrentPassword_ChangesNothing()
    {
        var hashBefore = _admin.PasswordHash;

        var result = await Service().ChangePasswordWithCurrentAsync(_admin.ApplicationUserId, "wrong-pass", "brand-new-pass");

        Assert.Null(result);
        Assert.Equal(hashBefore, _admin.PasswordHash);
        Assert.Empty(_sessions.Calls);
        Assert.Equal(0, _users.Updates);
    }

    [Fact]
    public async Task CurrentPasswordIsCheckedEvenOnATemporaryPassword()
    {
        _admin.MustChangePassword = true;

        var result = await Service().ChangePasswordWithCurrentAsync(_admin.ApplicationUserId, "wrong-pass", "brand-new-pass");

        Assert.Null(result);
        Assert.Equal(0, _users.Updates);
    }

    private sealed class InMemoryUsers : IUserRepository
    {
        private readonly Dictionary<Guid, ApplicationUser> _byId = new();
        public int Updates { get; private set; }

        public void Add(ApplicationUser user) => _byId[user.ApplicationUserId] = user;

        public Task<ApplicationUser?> GetUserByIdAsync(Guid id) => Task.FromResult(_byId.GetValueOrDefault(id));
        public Task<ApplicationUser?> GetUserByEmailAsync(string email) =>
            Task.FromResult(_byId.Values.FirstOrDefault(u => u.Email == email));
        public Task<ApplicationUser?> GetUserByUsernameAsync(string username) =>
            Task.FromResult(_byId.Values.FirstOrDefault(u => u.Username == username));
        public Task<ApplicationUser?> GetUserByTokenAsync(string token) =>
            Task.FromResult(_byId.Values.FirstOrDefault(u => u.RefreshToken == token));
        public Task UpdateAsync(ApplicationUser user) { Updates++; return Task.CompletedTask; }
        public Task<string?> GetClinicNameAsync(Guid clinicId) => Task.FromResult<string?>("Test Clinic");
    }

    private sealed class FakeTokens : ITokenService
    {
        public string GenerateAccessToken(ApplicationUser user) => "patient-access";
        public string GenerateClinicSessionToken(ApplicationUser clinicUser) => "clinic-access";
        public string GenerateProfileToken(ClinicProfile profile, ApplicationUser clinicUser) => "profile-access";
        public string GenerateRefreshToken() => Guid.NewGuid().ToString("N");
        public string DeriveNextRefreshToken(string refreshToken) => refreshToken + "+1";
    }

    private sealed class FakeSessions : IAuthSessionService
    {
        public List<string> Calls { get; } = [];

        public Task<string> StartClinicSessionAsync(Guid userId, CancellationToken ct = default)
        {
            Calls.Add($"start {userId}");
            return Task.FromResult("clinic-refresh");
        }

        public Task EndAllAsync(Guid userId, Guid? exceptSessionId = null, CancellationToken ct = default)
        {
            Calls.Add($"end all {userId}");
            return Task.CompletedTask;
        }

        public Task<string> StartProfileSessionAsync(Guid userId, ClinicProfile profile, bool keepSignedIn, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<AuthSession?> FindClinicSessionAsync(string token, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<AuthSession?> FindProfileSessionAsync(string token, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<string?> RotateAsync(AuthSession session, string token, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task EndAsync(AuthSession session, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
