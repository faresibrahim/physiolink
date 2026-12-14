using Microsoft.EntityFrameworkCore;
using Npgsql;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Profiles in a real Postgres (TestDb): clinic isolation, database rules, and
// staying in step with the therapist they belong to. Brings its own two clinics and
// removes every row afterwards.
public class ClinicProfileTests : IAsyncLifetime
{
    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();

    // ── in step with the therapist ───────────────────────────────────────────

    [Fact]
    public async Task AddingATherapist_AddsTheirProfile()
    {
        var therapistId = await AddTherapistAsync();

        var profile = await ProfileOfAsync(therapistId);
        Assert.Equal(_clinicA, profile.ClinicId);
        Assert.Equal("Dana Saleh", profile.DisplayName);
        Assert.Equal(ProfileRoles.Therapist, profile.Role);
        Assert.NotNull(profile.SecretHash);
        Assert.True(profile.MustChangeSecret); // the owner chose it
        Assert.True(profile.IsActive);
        Assert.Equal(2, profile.SecretVersion);
    }

    [Fact]
    public async Task EditingATherapist_RenamesTheProfile_AndLeaveDoesNotTouchIt()
    {
        var therapistId = await AddTherapistAsync();

        await using (var db = Context(_clinicA))
            Assert.NotNull(await Therapists(db, _clinicA).UpdateAsync(therapistId, Edit("Nasser", isActive: false)));

        var profile = await ProfileOfAsync(therapistId);
        Assert.Equal("Dana Nasser", profile.DisplayName);
        Assert.True(profile.IsActive); // on leave, but can still unlock
        Assert.Equal(2, profile.SecretVersion);
    }

    [Fact]
    public async Task RemovingATherapist_DeactivatesTheProfile_AndKeepsIt()
    {
        var therapistId = await AddTherapistAsync();

        await using (var db = Context(_clinicA))
            Assert.Equal(DeleteTherapistOutcome.Removed, (await Therapists(db, _clinicA).DeleteAsync(therapistId)).Outcome);

        var profile = await ProfileOfAsync(therapistId);
        Assert.False(profile.IsActive);
        Assert.False(profile.IsDeleted);
        Assert.Equal(3, profile.SecretVersion); // ends their sessions
    }

    [Fact]
    public async Task AnotherClinic_CannotTouchAProfile_ThroughItsTherapist()
    {
        var therapistId = await AddTherapistAsync();

        await using (var db = Context(_clinicB))
        {
            Assert.Null(await Therapists(db, _clinicB).UpdateAsync(therapistId, Edit("Changed", isActive: true)));
            Assert.Equal(DeleteTherapistOutcome.NotFound, (await Therapists(db, _clinicB).DeleteAsync(therapistId)).Outcome);
        }

        var profile = await ProfileOfAsync(therapistId);
        Assert.Equal("Dana Saleh", profile.DisplayName);
        Assert.True(profile.IsActive);
    }

    // A therapist without a profile (there shouldn't be any) can still be edited and removed.
    [Fact]
    public async Task ATherapistWithoutAProfile_StillWorks()
    {
        var therapist = NewTherapist(_clinicA);
        await using (var db = Context(_clinicA))
        {
            db.Therapists.Add(therapist);
            await db.SaveChangesAsync();
        }

        await using var service = Context(_clinicA);
        Assert.NotNull(await Therapists(service, _clinicA).UpdateAsync(therapist.TherapistId, Edit("Nasser", isActive: true)));
        Assert.Equal(DeleteTherapistOutcome.Removed, (await Therapists(service, _clinicA).DeleteAsync(therapist.TherapistId)).Outcome);
    }

    // ── isolation and database rules ─────────────────────────────────────────

    [Fact]
    public async Task AClinic_SeesOnlyItsOwnProfiles()
    {
        await AddTherapistAsync();
        await using (var db = Context(_clinicB))
        {
            db.ClinicProfiles.Add(ClinicProfile.ForOwner(_clinicB, "Owner B"));
            await db.SaveChangesAsync();
        }

        await using var a = Context(_clinicA);
        await using var b = Context(_clinicB);
        Assert.Equal("Dana Saleh", (await a.ClinicProfiles.SingleAsync()).DisplayName);
        Assert.Equal("Owner B", (await b.ClinicProfiles.SingleAsync()).DisplayName);
    }

    [Fact]
    public async Task ATherapist_HasAtMostOneProfile()
    {
        var therapist = NewTherapist(_clinicA);
        await using var db = Context(_clinicA);
        db.Therapists.Add(therapist);
        db.ClinicProfiles.AddRange(ClinicProfile.ForTherapist(therapist), ClinicProfile.ForTherapist(therapist));

        await AssertRejectedAsync(db, PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task AnOwnerProfile_CannotPointAtATherapist()
    {
        var therapist = NewTherapist(_clinicA);
        await using var db = Context(_clinicA);
        var owner = ClinicProfile.ForOwner(_clinicA, "Owner A");
        db.Therapists.Add(therapist);
        db.ClinicProfiles.Add(owner);
        db.Entry(owner).Property(p => p.TherapistId).CurrentValue = therapist.TherapistId;

        await AssertRejectedAsync(db, PostgresErrorCodes.CheckViolation);
    }

    [Fact]
    public async Task ALockout_SurvivesTheDatabase_AndANewSecretClearsIt()
    {
        var therapistId = await AddTherapistAsync();
        await using (var db = Context(_clinicA))
        {
            var profile = await db.ClinicProfiles.SingleAsync(p => p.TherapistId == therapistId);
            db.Entry(profile).Property(p => p.FailedAttempts).CurrentValue = 5;
            db.Entry(profile).Property(p => p.LockedUntilUtc).CurrentValue = ClinicProfile.LockedUntilOwnerUnlocks;
            await db.SaveChangesAsync();
        }

        await using (var db = Context(_clinicA))
        {
            var profile = await db.ClinicProfiles.SingleAsync(p => p.TherapistId == therapistId);
            Assert.Equal(ClinicProfile.LockedUntilOwnerUnlocks, profile.LockedUntilUtc);
            Assert.True(await db.ClinicProfiles.AnyAsync(p => p.TherapistId == therapistId && p.LockedUntilUtc > DateTime.UtcNow));

            profile.SetSecret("new-hash", mustChange: true);
            await db.SaveChangesAsync();
        }

        var cleared = await ProfileOfAsync(therapistId);
        Assert.Null(cleared.LockedUntilUtc);
        Assert.Equal(0, cleared.FailedAttempts);
        Assert.Equal("new-hash", cleared.SecretHash);
    }

    // ── fixture ──────────────────────────────────────────────────────────────

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    private static AdminTherapistService Therapists(PhysioLinkDbContext db, Guid clinicId) =>
        new(new FakeClinicService(clinicId), db, new SecretHasher());

    private async Task<Guid> AddTherapistAsync()
    {
        await using var db = Context(_clinicA);
        var created = await Therapists(db, _clinicA).CreateAsync(new CreateTherapistDto
        {
            FirstName = "Dana", LastName = "Saleh", Email = $"{Guid.NewGuid():N}@example.test",
            PhoneNumber = "+970599300002", Speciality = "Test", TemporaryPin = "905172"
        });
        return created.TherapistId;
    }

    private static UpdateTherapistDto Edit(string lastName, bool isActive) => new()
    {
        FirstName = "Dana", LastName = lastName, Email = $"{Guid.NewGuid():N}@example.test",
        PhoneNumber = "+970599300002", Speciality = "Test", IsActive = isActive
    };

    private async Task<ClinicProfile> ProfileOfAsync(Guid therapistId)
    {
        await using var db = Context(_clinicA);
        return await db.ClinicProfiles.AsNoTracking().SingleAsync(p => p.TherapistId == therapistId);
    }

    private static Therapist NewTherapist(Guid clinicId) =>
        new(clinicId, "Dana", "Saleh", $"{Guid.NewGuid():N}@example.test", "+970599300002", "Test", isActive: true);

    private static async Task AssertRejectedAsync(PhysioLinkDbContext db, string sqlState)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(ex.InnerException).SqlState);
    }

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);
        foreach (var (id, name) in new[] { (_clinicA, "Profile Test A"), (_clinicB, "Profile Test B") })
            db.Clinics.Add(new Clinic(name, "Addr", "+970599300003", $"{id:N}@example.test", true) { ClinicId = id });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Context(_clinicA);
        foreach (var table in new[] { "ClinicProfiles", "Therapists", "Clinics" })
            await db.Database.ExecuteSqlRawAsync($"DELETE FROM \"{table}\" WHERE \"ClinicId\" IN ({{0}}, {{1}})", _clinicA, _clinicB);
    }
}
