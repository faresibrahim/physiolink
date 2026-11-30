using PhysioLink.Application.DTOs.Patients;
using PhysioLink.Application.Services;
using static PhysioLink.Application.Services.PatientProgressCalculator;

namespace PhysioLink.Tests;

// The admin panel's patient progress page: what counts as due, done and missed,
// streaks, and the week window. Pure maths, no database.
public class PatientProgressCalculatorTests
{
    // Wednesday 2 Dec 2026; the week is Mon 30 Nov – Sun 6 Dec.
    private static readonly DateOnly Wed = new(2026, 12, 2);
    private static DateOnly D(int month, int day) => new(2026, month, day);

    private static readonly Guid Squat = Guid.NewGuid();
    private static readonly Guid Bridge = Guid.NewGuid();

    private static AssignmentInput Assignment(Guid id, string name, DateOnly assignedOn,
        string status = "Active", DateOnly? removedOn = null) =>
        new(id, name, 3, 10, 5, status, assignedOn, removedOn);

    private static CompletionInput Log(Guid id, DateOnly day, int rating = 4) =>
        new(id, day, rating, day.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc));

    [Fact]
    public void Each_Active_Exercise_Is_Due_Daily_Up_To_Today()
    {
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(11, 1)), Assignment(Bridge, "Bridge", D(11, 1))],
            [Log(Squat, D(11, 30)), Log(Bridge, D(11, 30)), Log(Squat, D(12, 1))]);

        Assert.Equal(D(11, 30), result.WeekStart);
        Assert.Equal(new[] { 2, 2, 2, 0, 0, 0, 0 }, result.Days.Select(d => d.Due));
        Assert.Equal(new[] { 2, 1, 0, 0, 0, 0, 0 }, result.Days.Select(d => d.Done));
        Assert.Equal(6, result.WeekDue);
        Assert.Equal(3, result.WeekDone);
        Assert.Equal(2, result.WeekActiveDays);
        Assert.True(result.Days[2].IsToday);
        Assert.True(result.Days[3].IsFuture);
    }

    [Fact]
    public void Cells_Show_Done_Missed_Upcoming_And_NotDue()
    {
        // Squat assigned Tuesday: Monday isn't due; Tuesday is logged; today is
        // still open; Thursday onwards is upcoming.
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(12, 1)), Assignment(Bridge, "Bridge", D(11, 1))],
            [Log(Squat, D(12, 1), rating: 7)]);

        var squat = result.Exercises.Single(e => e.ExerciseName == "Squat");
        Assert.Equal(
            new[] { "NotDue", "Done", "Upcoming", "Upcoming", "Upcoming", "Upcoming", "Upcoming" },
            squat.Cells.Select(c => c.State));
        Assert.Equal(7, squat.Cells[1].Rating);
        Assert.Equal((1, 2), (squat.WeekDone, squat.WeekDue));

        var bridge = result.Exercises.Single(e => e.ExerciseName == "Bridge");
        Assert.Equal(ProgressCellState.Missed, bridge.Cells[0].State);
        Assert.Equal(ProgressCellState.Missed, bridge.Cells[1].State);
    }

    [Fact]
    public void Removed_Exercise_Is_Due_Only_Before_Removal_And_Keeps_Its_Logs()
    {
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(11, 1), removedOn: D(12, 1))],
            [Log(Squat, D(11, 30))]);

        var squat = Assert.Single(result.Exercises);
        Assert.True(squat.IsRemoved);
        Assert.Equal(new[] { "Done", "NotDue", "NotDue" }, squat.Cells.Take(3).Select(c => c.State));
        Assert.Equal(1, result.WeekDue);
        Assert.Equal(1, result.WeekDone);
    }

    [Fact]
    public void Paused_Exercise_Is_Never_Due_But_Its_Logs_Still_Show()
    {
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(11, 1), status: "Paused")],
            [Log(Squat, D(11, 30))]);

        Assert.Equal(0, result.WeekDue);
        Assert.Equal(ProgressCellState.Done, result.Exercises.Single().Cells[0].State);
    }

    [Fact]
    public void Week_Offset_Moves_The_Detail_Week_And_Is_Clamped()
    {
        var assignments = new[] { Assignment(Squat, "Squat", D(11, 10)) };

        var lastWeek = Build(Guid.NewGuid(), Wed, -1, assignments, []);
        Assert.Equal(D(11, 23), lastWeek.WeekStart);
        Assert.Equal(7, lastWeek.WeekDue); // a whole past week is due

        // Nothing before the week of 9 Nov exists, so -10 clamps to -3.
        var clamped = Build(Guid.NewGuid(), Wed, -10, assignments, []);
        Assert.Equal(-3, clamped.OldestWeekOffset);
        Assert.Equal(-3, clamped.WeekOffset);
        Assert.Equal(D(11, 9), clamped.WeekStart);

        Assert.Equal(0, Build(Guid.NewGuid(), Wed, 5, assignments, []).WeekOffset);
    }

    [Fact]
    public void Trend_Has_Twelve_Weeks_Ending_This_Week()
    {
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(11, 23))],
            [Log(Squat, D(11, 23)), Log(Squat, D(11, 24))]);

        Assert.Equal(TrendWeeks, result.Weeks.Count);
        Assert.Equal(0, result.Weeks[^1].WeekOffset);
        Assert.Equal(D(11, 30), result.Weeks[^1].WeekStart);
        Assert.Equal((2, 7), (result.Weeks[^2].Done, result.Weeks[^2].Due));
        Assert.Equal((0, 3), (result.Weeks[^1].Done, result.Weeks[^1].Due));
        Assert.All(result.Weeks.Take(10), w => Assert.Equal(0, w.Due));
    }

    [Fact]
    public void Streaks_Count_Consecutive_Logged_Days()
    {
        var days = new HashSet<DateOnly> { D(11, 20), D(11, 21), D(11, 22), D(11, 23), D(11, 29), D(11, 30), D(12, 1) };

        // Nothing yet today, so the current streak runs through yesterday.
        Assert.Equal((3, 4), Streaks(days, Wed));
        days.Add(Wed);
        Assert.Equal((4, 4), Streaks(days, Wed));
        Assert.Equal((0, 0), Streaks(new HashSet<DateOnly>(), Wed));
        Assert.Equal(0, Streaks(new HashSet<DateOnly> { D(11, 29) }, Wed).Current);
    }

    [Fact]
    public void Average_Rating_Compares_With_The_Week_Before()
    {
        var result = Build(Guid.NewGuid(), Wed, 0,
            [Assignment(Squat, "Squat", D(11, 1))],
            [Log(Squat, D(11, 24), 2), Log(Squat, D(11, 25), 4), Log(Squat, D(11, 30), 6), Log(Squat, D(12, 1), 7)]);

        Assert.Equal(6.5, result.WeekAverageRating);
        Assert.Equal(3.0, result.PreviousWeekAverageRating);
        Assert.Null(Build(Guid.NewGuid(), Wed, 0, [Assignment(Squat, "Squat", D(11, 1))], []).WeekAverageRating);
    }

    [Fact]
    public void Recent_Logs_Are_Newest_First_With_Names()
    {
        var logs = Enumerable.Range(0, 10).Select(i => Log(Squat, D(11, 20).AddDays(i))).ToArray();
        var result = Build(Guid.NewGuid(), Wed, 0, [Assignment(Squat, "Squat", D(11, 1))], logs);

        Assert.Equal(RecentLogCount, result.RecentLogs.Count);
        Assert.Equal(D(11, 29), result.RecentLogs[0].Day);
        Assert.All(result.RecentLogs, l => Assert.Equal("Squat", l.ExerciseName));
    }

    [Fact]
    public void Monday_Is_The_Start_Of_The_Week()
    {
        Assert.Equal(D(11, 30), MondayOf(D(11, 30)));
        Assert.Equal(D(11, 30), MondayOf(D(12, 6))); // Sunday
        Assert.Equal(D(11, 30), MondayOf(Wed));
    }
}
