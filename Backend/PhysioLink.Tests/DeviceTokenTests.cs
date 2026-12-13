using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Repositories;

namespace PhysioLink.Tests;

// An FCM token identifies a phone, not a patient. When a second patient logs in on
// the same phone, the token must move to them and leave the first patient's record —
// otherwise the first patient's appointment/exercise pushes land on the new user's
// phone.
public class DeviceTokenTests : IAsyncLifetime
{
    private readonly Guid _clinic1Id = Guid.NewGuid();
    private readonly Guid _clinic2Id = Guid.NewGuid();
    private Guid _patient1Id;
    private Guid _patient2Id;

    private static string ConnectionString => TestDb.ConnectionString;

    private static PhysioLinkDbContext CreateContext(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    public async Task InitializeAsync()
    {
        using var ctx = CreateContext(_clinic1Id);
        ctx.Clinics.AddRange(
            TestClinic.New(_clinic1Id, "Device token test 1"),
            TestClinic.New(_clinic2Id, "Device token test 2"));
        _patient1Id = AddPatient(ctx, _clinic1Id);
        _patient2Id = AddPatient(ctx, _clinic2Id);
        await ctx.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        using var ctx = CreateContext(_clinic1Id);
        await TestClinic.RemoveAsync(ctx, _clinic1Id, _clinic2Id);
    }

    private static Guid AddPatient(PhysioLinkDbContext ctx, Guid clinicId)
    {
        var user = new ApplicationUser("Device", "Test", null, "not-a-real-hash", "Patient", clinicId)
        {
            Username = $"device.{Guid.NewGuid():N}"
        };
        var patient = new Patient("Device", "Test", "+970599000003", user.ApplicationUserId,
            user.Username, null, "Test fixture")
        {
            ClinicId = clinicId
        };
        ctx.Users.Add(user);
        ctx.Patients.Add(patient);
        return patient.PatientId;
    }

    [Fact]
    public async Task Registering_A_Token_Removes_It_From_The_Previous_Patient_Across_Clinics()
    {
        var (firstId, secondId) = (_patient1Id, _patient2Id);

        var sharedToken = $"test-token-{Guid.NewGuid()}";
        using (var ctx = CreateContext(_clinic1Id))
            Assert.True(await new PatientRepository(ctx).UpdateDeviceTokenAsync(firstId, sharedToken));

        using (var ctx = CreateContext(_clinic2Id))
            Assert.True(await new PatientRepository(ctx).UpdateDeviceTokenAsync(secondId, sharedToken));

        using var verify = CreateContext(_clinic1Id);
        var holders = await verify.Patients.IgnoreQueryFilters()
            .Where(p => p.DeviceToken == sharedToken)
            .Select(p => p.PatientId)
            .ToListAsync();

        Assert.Equal(new[] { secondId }, holders);
    }
}
