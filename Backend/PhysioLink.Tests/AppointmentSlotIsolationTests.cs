using Microsoft.EntityFrameworkCore;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;

namespace PhysioLink.Tests;

// Phase 1 STOP gate (spec §1.8): prove that a slot created under clinic A's context
// is invisible under clinic B's context — the global clinic query filter must cover
// the new AppointmentSlot entity too. Runs against the same local Postgres the
// existing ClinicIsolationTests use, with its own two clinics (removed afterwards).
public class AppointmentSlotIsolationTests : IAsyncLifetime
{
    private readonly Guid _clinic1Id = Guid.NewGuid();
    private readonly Guid _clinic2Id = Guid.NewGuid();

    private Guid _clinic1TherapistId;

    private static string ConnectionString => TestDb.ConnectionString;

    private PhysioLinkDbContext CreateContext(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext(_clinic1Id);
        var therapist = new Therapist(_clinic1Id, "Slot", "Fixture",
            $"{Guid.NewGuid():N}@example.test", "+970599000004", "Test", isActive: true);
        db.Clinics.AddRange(
            TestClinic.New(_clinic1Id, "Slot isolation test 1"),
            TestClinic.New(_clinic2Id, "Slot isolation test 2"));
        db.Therapists.Add(therapist);
        await db.SaveChangesAsync();
        _clinic1TherapistId = therapist.TherapistId;
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext(_clinic1Id);
        await TestClinic.RemoveAsync(db, _clinic1Id, _clinic2Id);
    }

    [Fact]
    public async Task Slot_Created_Under_Clinic1_Is_Invisible_Under_Clinic2()
    {
        var scheduledAt = new DateTime(2099, 1, 1, 9, 0, 0, DateTimeKind.Utc);

        Guid slotId;
        await using (var clinic1 = CreateContext(_clinic1Id))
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

        // Clinic 2 must not see it.
        await using (var clinic2 = CreateContext(_clinic2Id))
        {
            var visibleToClinic2 = await clinic2.AppointmentSlots
                .AnyAsync(s => s.Id == slotId);
            Assert.False(visibleToClinic2, "Clinic 2 must not see a slot created under clinic 1.");
        }

        // Clinic 1 still sees it.
        await using (var clinic1 = CreateContext(_clinic1Id))
        {
            var visibleToClinic1 = await clinic1.AppointmentSlots
                .AnyAsync(s => s.Id == slotId);
            Assert.True(visibleToClinic1, "Clinic 1 must see its own slot.");
        }
    }
}
