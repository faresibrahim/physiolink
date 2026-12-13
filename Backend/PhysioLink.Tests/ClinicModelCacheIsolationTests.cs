using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Regression test for the cross-tenant data leak (docs/tenancy-leak-query-filter.md).
//
// The existing ClinicIsolationTests / AppointmentSlotIsolationTests build a FRESH
// DbContextOptions per context with EnableServiceProviderCaching(false), so each context
// gets a newly-compiled model carrying the right clinic — they can never observe the bug.
//
// In production the EF model is compiled ONCE (startup migration) and cached app-wide, then
// reused by every request. This test reproduces that by sharing a SINGLE DbContextOptions
// instance across two contexts scoped to different clinics: the model is built once (by the
// clinic-1 context) and reused (by the clinic-2 context). With the old frozen-constant filter
// the clinic-2 context inherits clinic 1's scope and sees its data; with the per-request
// context-rooted filter it correctly sees only its own.
public class ClinicModelCacheIsolationTests : IAsyncLifetime
{
    private readonly Guid _clinic1Id = Guid.NewGuid();
    private readonly Guid _clinic2Id = Guid.NewGuid();

    private Guid _clinic1TherapistId;

    private static string ConnectionString => TestDb.ConnectionString;

    // ONE options instance, deliberately WITHOUT EnableServiceProviderCaching(false), reused
    // for both clinics so the compiled model is shared — the cached-model path where the leak lives.
    private static DbContextOptions<PhysioLinkDbContext> BuildSharedOptions() =>
        new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

    private static PhysioLinkDbContext CreateContext(
        DbContextOptions<PhysioLinkDbContext> options, Guid clinicId)
        => new PhysioLinkDbContext(options, new FakeClinicService(clinicId));

    // Setup and cleanup stay off the shared options, so the test itself still decides
    // which clinic's context is the first to use them.
    private PhysioLinkDbContext FixtureContext() =>
        new(new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options, new FakeClinicService(_clinic1Id));

    public async Task InitializeAsync()
    {
        await using var db = FixtureContext();
        var therapist = new Therapist(_clinic1Id, "Slot", "Fixture",
            $"{Guid.NewGuid():N}@example.test", "+970599000004", "Test", isActive: true);
        db.Clinics.AddRange(
            TestClinic.New(_clinic1Id, "Model cache test 1"),
            TestClinic.New(_clinic2Id, "Model cache test 2"));
        db.Therapists.Add(therapist);
        await db.SaveChangesAsync();
        _clinic1TherapistId = therapist.TherapistId;
    }

    public async Task DisposeAsync()
    {
        await using var db = FixtureContext();
        await TestClinic.RemoveAsync(db, _clinic1Id, _clinic2Id);
    }

    [Fact]
    public async Task Clinic2_Reusing_Cached_Model_Cannot_See_Clinic1_Data()
    {
        var options = BuildSharedOptions();
        var scheduledAt = new DateTime(2099, 1, 2, 9, 0, 0, DateTimeKind.Utc);

        Guid slotId;
        // Clinic 1 context is created FIRST — it triggers model compilation and caching.
        await using (var clinic1 = CreateContext(options, _clinic1Id))
        {
            var slot = new AppointmentSlot
            {
                ClinicId = _clinic1Id,
                TherapistId = _clinic1TherapistId,
                ScheduledAt = scheduledAt,
                Status = SlotStatus.Available
            };
            clinic1.AppointmentSlots.Add(slot);
            await clinic1.SaveChangesAsync();
            slotId = slot.Id;
        }

        // Clinic 2 reuses the SAME options -> SAME cached model. It must still be scoped
        // to clinic 2 and therefore must NOT see clinic 1's slot. This assertion fails on
        // the frozen-constant bug and passes once the filter resolves the clinic per request.
        await using var clinic2 = CreateContext(options, _clinic2Id);
        var visibleToClinic2 = await clinic2.AppointmentSlots.AnyAsync(s => s.Id == slotId);
        Assert.False(visibleToClinic2,
            "Clinic 2 reusing the cached model must not see clinic 1's slot (tenancy leak regression).");

        // Sanity: the clinic-1 scope, on the same shared model, still sees its own row.
        await using var clinic1Again = CreateContext(options, _clinic1Id);
        var visibleToClinic1 = await clinic1Again.AppointmentSlots.AnyAsync(s => s.Id == slotId);
        Assert.True(visibleToClinic1, "Clinic 1 must still see its own slot on the shared model.");
    }
}
