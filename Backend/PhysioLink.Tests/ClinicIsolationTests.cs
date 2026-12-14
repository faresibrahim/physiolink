using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.Interfaces;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

public class ClinicIsolationTests
{
    private static readonly Guid Clinic1Id = new Guid("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Clinic2Id = new Guid("22222222-2222-2222-2222-222222222222");

    private static string ConnectionString => TestDb.ConnectionString;

    private PhysioLinkDbContext CreateContext(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    [Fact]
    public async Task Clinic1_Query_Returns_Only_Clinic1_Patients()
    {
        using var context = CreateContext(Clinic1Id);

        var patients = await context.Patients.ToListAsync();

        Assert.NotEmpty(patients);
        Assert.All(patients, p => Assert.Equal(Clinic1Id, p.ClinicId));
        Assert.DoesNotContain(patients, p => p.ClinicId == Clinic2Id);
    }

    [Fact]
    public async Task Clinic2_Query_Returns_Only_Clinic2_Patients()
    {
        using var context = CreateContext(Clinic2Id);

        var patients = await context.Patients.ToListAsync();

        Assert.NotEmpty(patients);
        Assert.All(patients, p => Assert.Equal(Clinic2Id, p.ClinicId));
        Assert.DoesNotContain(patients, p => p.ClinicId == Clinic1Id);
    }
}

// The clinic, and who is signed in. On its own: no profile and no limit within the clinic,
// like a patient or a background job. With a therapist: that therapist's profile.
internal class FakeClinicService : ICurrentClinicService
{
    private readonly Guid _clinicId;
    private readonly Guid? _therapistId;
    private readonly string? _role;
    private readonly Guid? _profileId;

    public FakeClinicService(Guid clinicId, Guid? therapistId = null, string? role = null, Guid? profileId = null)
    {
        _clinicId = clinicId;
        _therapistId = therapistId;
        _role = role ?? (therapistId == null ? null : ProfileRoles.Therapist);
        _profileId = profileId;
    }

    public Guid? GetCurrentClinicId() => _clinicId;
    public Guid? GetCurrentProfileId() => _profileId;
    public string? GetCurrentRole() => _role;
    public Guid? GetCurrentTherapistId() => _therapistId;
}
