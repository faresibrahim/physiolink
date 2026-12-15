using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.DTOs.Therapists;
using PhysioLink.Application.Services;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// Removing a therapist who still has patients: the patients are handed to the therapist the
// owner picks, or left unassigned, and every change goes into the assignment history.
// Runs against the local dev Postgres. Brings its own two clinics and removes them afterwards.
public class RemoveTherapistTests : IAsyncLifetime
{
    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();
    private readonly Guid _ownerProfile = Guid.NewGuid();

    [Fact]
    public async Task WithoutATarget_TheirPatientsBecomeUnassigned_AndTheChangeIsRecorded()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");
        var staying = await AddTherapistAsync(_clinicA, "Omar", "Khoury");
        var active = await AddPatientAsync(_clinicA, "Active", leaving, isActive: true);
        var inactive = await AddPatientAsync(_clinicA, "Inactive", leaving, isActive: false);
        var other = await AddPatientAsync(_clinicA, "Other", staying, isActive: true);

        DeleteTherapistResult result;
        await using (var db = Context(_clinicA))
            result = await Service(db, _clinicA).DeleteAsync(leaving);

        Assert.Equal(DeleteTherapistOutcome.Removed, result.Outcome);
        Assert.Equal(2, result.Patients);
        Assert.Null(await TherapistOfAsync(active));
        Assert.Null(await TherapistOfAsync(inactive));
        Assert.Equal(staying, await TherapistOfAsync(other));
        Assert.True(await IsDeletedAsync(leaving));

        var history = await HistoryAsync(active);
        var row = Assert.Single(history);
        Assert.Equal(leaving, row.FromTherapistId);
        Assert.Equal("Dana Saleh", row.FromTherapistName);
        Assert.Null(row.ToTherapistId);
        Assert.Null(row.ToTherapistName);
        Assert.Equal(_ownerProfile, row.ReassignedByProfileId);
        Assert.Single(await HistoryAsync(inactive));
        Assert.Empty(await HistoryAsync(other));
    }

    [Fact]
    public async Task WithATarget_TheirPatientsGoToThatTherapist()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");
        var target = await AddTherapistAsync(_clinicA, "Omar", "Khoury");
        var patient = await AddPatientAsync(_clinicA, "Active", leaving, isActive: true);

        await using (var db = Context(_clinicA))
            Assert.Equal(DeleteTherapistOutcome.Removed, (await Service(db, _clinicA).DeleteAsync(leaving, target)).Outcome);

        Assert.Equal(target, await TherapistOfAsync(patient));
        var row = Assert.Single(await HistoryAsync(patient));
        Assert.Equal(leaving, row.FromTherapistId);
        Assert.Equal(target, row.ToTherapistId);
        Assert.Equal("Omar Khoury", row.ToTherapistName);
    }

    [Fact]
    public async Task ATherapistWithNoPatients_IsRemovedWithoutHistory()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");

        await using (var db = Context(_clinicA))
        {
            var result = await Service(db, _clinicA).DeleteAsync(leaving);
            Assert.Equal(DeleteTherapistOutcome.Removed, result.Outcome);
            Assert.Equal(0, result.Patients);
        }

        Assert.True(await IsDeletedAsync(leaving));
    }

    [Fact]
    public async Task ATargetInAnotherClinic_IsRefused_AndNothingChanges()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");
        var foreign = await AddTherapistAsync(_clinicB, "Nour", "Haddad");
        var patient = await AddPatientAsync(_clinicA, "Active", leaving, isActive: true);

        await using (var db = Context(_clinicA))
            Assert.Equal(DeleteTherapistOutcome.TargetNotFound, (await Service(db, _clinicA).DeleteAsync(leaving, foreign)).Outcome);

        Assert.Equal(leaving, await TherapistOfAsync(patient));
        Assert.False(await IsDeletedAsync(leaving));
        Assert.Empty(await HistoryAsync(patient));
    }

    [Fact]
    public async Task TheTherapistThemselves_IsNotATarget()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");
        var patient = await AddPatientAsync(_clinicA, "Active", leaving, isActive: true);

        await using (var db = Context(_clinicA))
            Assert.Equal(DeleteTherapistOutcome.TargetNotFound, (await Service(db, _clinicA).DeleteAsync(leaving, leaving)).Outcome);

        Assert.Equal(leaving, await TherapistOfAsync(patient));
        Assert.False(await IsDeletedAsync(leaving));
    }

    [Fact]
    public async Task AnotherClinic_CannotRemoveTheTherapist_OrMoveTheirPatients()
    {
        var leaving = await AddTherapistAsync(_clinicA, "Dana", "Saleh");
        var ownTarget = await AddTherapistAsync(_clinicB, "Nour", "Haddad");
        var patient = await AddPatientAsync(_clinicA, "Active", leaving, isActive: true);

        await using (var db = Context(_clinicB))
            Assert.Equal(DeleteTherapistOutcome.NotFound, (await Service(db, _clinicB).DeleteAsync(leaving, ownTarget)).Outcome);

        Assert.Equal(leaving, await TherapistOfAsync(patient));
        Assert.False(await IsDeletedAsync(leaving));
    }

    // ── fixture ──────────────────────────────────────────────────────────────

    private static PhysioLinkDbContext Context(Guid clinicId, string? role = null)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId, role: role));
    }

    private AdminTherapistService Service(PhysioLinkDbContext db, Guid clinicId) =>
        new(new FakeClinicService(clinicId, role: ProfileRoles.Owner, profileId: _ownerProfile), db, new SecretHasher());

    private static async Task<Guid> AddTherapistAsync(Guid clinicId, string first, string last)
    {
        await using var db = Context(clinicId);
        var therapist = new Therapist(clinicId, first, last, $"{Guid.NewGuid():N}@example.test", "+970599300002", "Test", isActive: true);
        db.Therapists.Add(therapist);
        await db.SaveChangesAsync();
        return therapist.TherapistId;
    }

    private static async Task<Guid> AddPatientAsync(Guid clinicId, string firstName, Guid therapistId, bool isActive)
    {
        await using var db = Context(clinicId);
        var user = new ApplicationUser(firstName, "Test", null, "not-a-real-hash", "Patient", clinicId)
        {
            Username = $"rt.{Guid.NewGuid().ToString("N")[..12]}"
        };
        var patient = new Patient(firstName, "Test", "+970599400004", user.ApplicationUserId, user.Username, null, "Test fixture")
        {
            ClinicId = clinicId,
            TherapistId = therapistId,
            IsActive = isActive
        };
        db.Users.Add(user);
        db.Patients.Add(patient);
        await db.SaveChangesAsync();
        return patient.PatientId;
    }

    private async Task<Guid?> TherapistOfAsync(Guid patientId)
    {
        await using var db = Context(_clinicA);
        return await db.Patients.AsNoTracking().Where(p => p.PatientId == patientId).Select(p => p.TherapistId).SingleAsync();
    }

    private async Task<List<PatientAssignmentHistory>> HistoryAsync(Guid patientId)
    {
        await using var db = Context(_clinicA);
        return await db.PatientAssignmentHistory.AsNoTracking().Where(h => h.PatientId == patientId).ToListAsync();
    }

    // Raw SQL: the soft-deleted row is hidden by the query filter.
    private static async Task<bool> IsDeletedAsync(Guid therapistId)
    {
        await using var db = Context(Guid.NewGuid());
        return await db.Database
            .SqlQuery<bool>($"""SELECT "IsDeleted" AS "Value" FROM "Therapists" WHERE "TherapistId" = {therapistId}""")
            .SingleAsync();
    }

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);
        db.Clinics.Add(TestClinic.New(_clinicA, "Remove Therapist A"));
        db.Clinics.Add(TestClinic.New(_clinicB, "Remove Therapist B"));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Context(_clinicA);
        await TestClinic.RemoveAsync(db, _clinicA, _clinicB);
    }
}
