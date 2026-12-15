using Microsoft.EntityFrameworkCore;
using PhysioLink.Application.Common;
using PhysioLink.Application.DTOs.Clinics;
using PhysioLink.Application.Exceptions;
using PhysioLink.Application.DTOs.Slots;
using PhysioLink.Application.Validators.Clinics;
using PhysioLink.Domain.Entities;
using PhysioLink.Domain.Enums;
using PhysioLink.Infrastructure.Data;
using PhysioLink.Infrastructure.Services;

namespace PhysioLink.Tests;

// The owner's working hours (Settings page) against the real local Postgres: saving
// them, what happens to slots already outside the new window, and that the schedule
// grid and slot creation follow them. Each test class run brings its own two clinics.
public class ClinicWorkingHoursTests : IAsyncLifetime
{
    private readonly Guid _clinicA = Guid.NewGuid();
    private readonly Guid _clinicB = Guid.NewGuid();
    private Guid _therapistA;
    private Guid _therapistB;

    // Far in the future, so every slot below is "upcoming"; a January day, so the
    // clinic's UTC offset is the same for all of them.
    private static readonly DateTime Day = new(2099, 1, 5);
    private static readonly DateTime PastDay = new(2001, 1, 5);

    private static PhysioLinkDbContext Context(Guid clinicId)
    {
        var options = new DbContextOptionsBuilder<PhysioLinkDbContext>()
            .UseNpgsql(TestDb.ConnectionString)
            .EnableServiceProviderCaching(false)
            .Options;
        return new PhysioLinkDbContext(options, new FakeClinicService(clinicId));
    }

    private static ClinicSettingsService Settings(PhysioLinkDbContext db, Guid clinicId) =>
        new(db, new FakeClinicService(clinicId));

    public async Task InitializeAsync()
    {
        await using var db = Context(_clinicA);
        var therapistA = new Therapist(_clinicA, "Hours", "A", $"{Guid.NewGuid():N}@example.test", "+970599000011", "Test", isActive: true);
        var therapistB = new Therapist(_clinicB, "Hours", "B", $"{Guid.NewGuid():N}@example.test", "+970599000012", "Test", isActive: true);
        db.Clinics.AddRange(
            TestClinic.New(_clinicA, "Working hours test A"),
            TestClinic.New(_clinicB, "Working hours test B"));
        db.Therapists.AddRange(therapistA, therapistB);
        await db.SaveChangesAsync();
        _therapistA = therapistA.TherapistId;
        _therapistB = therapistB.TherapistId;
    }

    public async Task DisposeAsync()
    {
        await using var db = Context(_clinicA);
        await TestClinic.RemoveAsync(db, _clinicA, _clinicB);
    }

    // A slot starting at this clinic-local hour on the given clinic-local day.
    private static async Task<Guid> AddSlotAsync(
        Guid clinicId, Guid therapistId, DateTime day, int localHour, SlotStatus status = SlotStatus.Available)
    {
        await using var db = Context(clinicId);
        var slot = new AppointmentSlot
        {
            ClinicId = clinicId,
            TherapistId = therapistId,
            ScheduledAt = ClinicTime.ToUtc(day.AddHours(localHour)),
            Status = status
        };
        db.AppointmentSlots.Add(slot);
        await db.SaveChangesAsync();
        return slot.Id;
    }

    // Live slots of a clinic by local hour (the query filter hides withdrawn ones).
    private static async Task<List<int>> LiveHoursAsync(Guid clinicId, DateTime day)
    {
        await using var db = Context(clinicId);
        var from = ClinicTime.ToUtc(day);
        var to = ClinicTime.ToUtc(day.AddDays(1));
        var times = await db.AppointmentSlots.AsNoTracking()
            .Where(s => s.ScheduledAt >= from && s.ScheduledAt < to)
            .Select(s => s.ScheduledAt)
            .ToListAsync();
        return times.Select(t => ClinicTime.ToLocal(t).Hour).Order().ToList();
    }

    private static async Task<(int Open, int Close)> HoursAsync(Guid clinicId)
    {
        await using var db = Context(clinicId);
        var dto = await Settings(db, clinicId).GetAsync();
        return (dto!.OpenHour, dto.CloseHour);
    }

    [Fact]
    public async Task NewClinic_HasTheDefaultHours()
    {
        Assert.Equal((8, 18), await HoursAsync(_clinicA));
    }

    [Fact]
    public async Task ClinicWithNoValidHours_ReadsAsTheDefault()
    {
        await using var db = Context(_clinicA);
        await db.Database.ExecuteSqlAsync($"""UPDATE "Clinics" SET "OpenHour" = 0, "CloseHour" = 0 WHERE "ClinicId" = {_clinicA}""");

        Assert.Equal((8, 18), await HoursAsync(_clinicA));
    }

    [Fact]
    public async Task SetWorkingHours_ChangesOnlyTheCurrentClinic()
    {
        await using (var db = Context(_clinicA))
        {
            var saved = await Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 9, CloseHour = 15 });

            Assert.NotNull(saved);
            Assert.Equal((9, 15), (saved!.OpenHour, saved.CloseHour));
            Assert.Equal(0, saved.WithdrawnSlots);
        }

        Assert.Equal((9, 15), await HoursAsync(_clinicA));
        Assert.Equal((8, 18), await HoursAsync(_clinicB));
    }

    [Fact]
    public async Task Narrowing_WithdrawsOnlyUpcomingOpenSlotsOutsideTheNewWindow()
    {
        await AddSlotAsync(_clinicA, _therapistA, Day, 8);   // outside 9-15
        await AddSlotAsync(_clinicA, _therapistA, Day, 10);  // inside
        await AddSlotAsync(_clinicA, _therapistA, Day, 15);  // outside: closing hour is exclusive
        await AddSlotAsync(_clinicA, _therapistA, PastDay, 8); // history is left alone
        await AddSlotAsync(_clinicB, _therapistB, Day, 8);   // another clinic's, untouched

        await using (var db = Context(_clinicA))
        {
            var saved = await Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 9, CloseHour = 15 });
            Assert.Equal(2, saved!.WithdrawnSlots);
        }

        Assert.Equal([10], await LiveHoursAsync(_clinicA, Day));
        Assert.Equal([8], await LiveHoursAsync(_clinicA, PastDay));
        Assert.Equal([8], await LiveHoursAsync(_clinicB, Day));
    }

    [Fact]
    public async Task Narrowing_IsRefused_WhileBookedOrRequestedSlotsFallOutside_AndNothingChanges()
    {
        await AddSlotAsync(_clinicA, _therapistA, Day, 17, SlotStatus.Booked);
        await AddSlotAsync(_clinicA, _therapistA, Day, 16, SlotStatus.Requested);
        await AddSlotAsync(_clinicA, _therapistA, Day, 8);   // open and outside: must survive the refusal

        await using (var db = Context(_clinicA))
        {
            var refused = await Assert.ThrowsAsync<WorkingHoursConflictException>(() =>
                Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 9, CloseHour = 15 }));
            Assert.Equal(2, refused.Slots);
        }

        Assert.Equal((8, 18), await HoursAsync(_clinicA));
        Assert.Equal([8, 16, 17], await LiveHoursAsync(_clinicA, Day));
    }

    [Fact]
    public async Task Widening_IsAllowed_EvenWithBookedSlots()
    {
        await AddSlotAsync(_clinicA, _therapistA, Day, 10, SlotStatus.Booked);

        await using (var db = Context(_clinicA))
        {
            var saved = await Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 6, CloseHour = 22 });
            Assert.Equal(0, saved!.WithdrawnSlots);
        }

        Assert.Equal((6, 22), await HoursAsync(_clinicA));
        Assert.Equal([10], await LiveHoursAsync(_clinicA, Day));
    }

    [Fact]
    public async Task Schedule_FollowsTheNewHours()
    {
        await using (var db = Context(_clinicA))
            await Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 9, CloseHour = 15 });

        await using var slotsDb = Context(_clinicA);
        var slots = new AdminSlotService(slotsDb, new FakeClinicService(_clinicA));

        var grid = await slots.GetWeekGridAsync(_therapistA, Day.AddDays(-(int)Day.DayOfWeek + 1));
        Assert.NotNull(grid);
        Assert.Equal((9, 15), (grid!.OpenHour, grid.CloseHour));
        Assert.Equal(7 * 6, grid.Cells.Count);
        Assert.Equal(9, grid.Cells.Min(c => c.Hour));
        Assert.Equal(14, grid.Cells.Max(c => c.Hour));

        // Opening a slot is allowed on the new hours and refused just outside them.
        Assert.Equal(SlotWriteOutcome.Ok, await slots.CreateSlotAsync(_therapistA, ClinicTime.ToUtc(Day.AddHours(9))));
        Assert.Equal(SlotWriteOutcome.Ok, await slots.CreateSlotAsync(_therapistA, ClinicTime.ToUtc(Day.AddHours(14))));
        Assert.Equal(SlotWriteOutcome.OutsideOperatingWindow, await slots.CreateSlotAsync(_therapistA, ClinicTime.ToUtc(Day.AddHours(8))));
        Assert.Equal(SlotWriteOutcome.OutsideOperatingWindow, await slots.CreateSlotAsync(_therapistA, ClinicTime.ToUtc(Day.AddHours(15))));
    }

    [Fact]
    public async Task NoClinicInContext_SavesNothing()
    {
        await using var db = Context(_clinicA);
        var service = new ClinicSettingsService(db, new NoClinic());

        Assert.Null(await service.SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 9, CloseHour = 15 }));
        Assert.Equal((8, 18), await HoursAsync(_clinicA));
    }

    [Fact]
    public async Task ASetOfHoursThatIsNotAWindow_IsRejectedByTheService()
    {
        await using var db = Context(_clinicA);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            Settings(db, _clinicA).SetWorkingHoursAsync(new UpdateWorkingHoursDto { OpenHour = 15, CloseHour = 9 }));
    }

    private sealed class NoClinic : PhysioLink.Application.Interfaces.ICurrentClinicService
    {
        public Guid? GetCurrentClinicId() => null;
        public Guid? GetCurrentProfileId() => null;
        public string? GetCurrentRole() => null;
        public Guid? GetCurrentTherapistId() => null;
    }
}

// No database: the request validator and the window rules.
public class WorkingHoursRulesTests
{
    [Theory]
    [InlineData(8, 18, true)]
    [InlineData(0, 24, true)]
    [InlineData(23, 24, true)]
    [InlineData(9, 10, true)]
    [InlineData(9, 9, false)]   // closes when it opens
    [InlineData(15, 9, false)]  // closes before it opens
    [InlineData(-1, 10, false)]
    [InlineData(8, 25, false)]
    [InlineData(24, 24, false)]
    public void Validator_AcceptsOnlyAWindowWithinTheDay(int open, int close, bool valid)
    {
        var result = new UpdateWorkingHoursValidator().Validate(new UpdateWorkingHoursDto { OpenHour = open, CloseHour = close });

        Assert.Equal(valid, result.IsValid);
        Assert.Equal(valid, ClinicOperatingHours.IsValid(open, close));
    }

    [Theory]
    [InlineData(8, 18, 8, true)]
    [InlineData(8, 18, 17, true)]
    [InlineData(8, 18, 18, false)] // closing hour: the last slot starts an hour before
    [InlineData(8, 18, 7, false)]
    public void Contains_IncludesTheOpeningHourAndExcludesTheClosingHour(int open, int close, int hour, bool inside)
    {
        Assert.Equal(inside, ClinicOperatingHours.Contains(open, close, hour));
    }

    [Fact]
    public void Normalize_KeepsAValidWindowAndDefaultsTheRest()
    {
        Assert.Equal((9, 15), ClinicOperatingHours.Normalize(9, 15));
        Assert.Equal((8, 18), ClinicOperatingHours.Normalize(0, 0));
        Assert.Equal((8, 18), ClinicOperatingHours.Normalize(15, 9));
    }
}
