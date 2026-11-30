using PhysioLink.Application.DTOs.Patients;

namespace PhysioLink.Application.Services
{
    // Pure progress maths for the admin panel's patient progress page, kept
    // free of EF so it can be unit-tested with plain lists.
    //
    // An exercise is due once a day from the day it was assigned, while it is
    // Active and until the day it was removed. Status history isn't stored, so a
    // Paused/Completed assignment counts as not due on every day; logs against it
    // still show as done.
    public static class PatientProgressCalculator
    {
        public const int TrendWeeks = 12;
        public const int RecentLogCount = 8;

        public sealed record AssignmentInput(
            Guid ExerciseAssignmentId,
            string ExerciseName,
            int Sets,
            int Reps,
            int DurationMinutes,
            string Status,
            DateOnly AssignedOn,
            DateOnly? RemovedOn);

        public sealed record CompletionInput(
            Guid ExerciseAssignmentId,
            DateOnly Day,
            int Rating,
            DateTime CompletedAt);

        public static DateOnly MondayOf(DateOnly day) =>
            day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

        public static bool IsDue(AssignmentInput a, DateOnly day) =>
            a.Status == "Active" &&
            a.AssignedOn <= day &&
            (a.RemovedOn is null || day < a.RemovedOn);

        public static PatientAdherenceDto Build(
            Guid patientId,
            DateOnly today,
            int weekOffset,
            IReadOnlyList<AssignmentInput> assignments,
            IReadOnlyList<CompletionInput> completions)
        {
            var thisMonday = MondayOf(today);

            // Oldest week worth showing: the first assignment or log, capped at a year.
            var firstDay = assignments.Select(a => a.AssignedOn)
                .Concat(completions.Select(c => c.Day))
                .DefaultIfEmpty(today)
                .Min();
            var oldestOffset = Math.Max(-52, -((thisMonday.DayNumber - MondayOf(firstDay).DayNumber) / 7));
            weekOffset = Math.Clamp(weekOffset, oldestOffset, 0);

            var weekStart = thisMonday.AddDays(7 * weekOffset);
            var logsByKey = completions
                .GroupBy(c => (c.ExerciseAssignmentId, c.Day))
                .ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.CompletedAt).First());

            int DoneOn(DateOnly day) =>
                assignments.Count(a => IsDue(a, day) && logsByKey.ContainsKey((a.ExerciseAssignmentId, day)));
            int DueOn(DateOnly day) =>
                day > today ? 0 : assignments.Count(a => IsDue(a, day));

            var weekDays = Enumerable.Range(0, 7).Select(i => weekStart.AddDays(i)).ToList();

            var days = weekDays.Select(d => new ProgressDayDto
            {
                Day = d,
                Done = DoneOn(d),
                Due = DueOn(d),
                IsToday = d == today,
                IsFuture = d > today,
            }).ToList();

            var exercises = assignments
                .Where(a => weekDays.Any(d => IsDue(a, d) || logsByKey.ContainsKey((a.ExerciseAssignmentId, d))))
                .OrderBy(a => a.RemovedOn.HasValue)
                .ThenBy(a => a.ExerciseName, StringComparer.CurrentCultureIgnoreCase)
                .Select(a =>
                {
                    var cells = weekDays.Select(d =>
                    {
                        if (logsByKey.TryGetValue((a.ExerciseAssignmentId, d), out var log))
                            return new ProgressCellDto { Day = d, State = ProgressCellState.Done, Rating = log.Rating };
                        if (!IsDue(a, d))
                            return new ProgressCellDto { Day = d, State = ProgressCellState.NotDue };
                        return new ProgressCellDto
                        {
                            Day = d,
                            State = d >= today ? ProgressCellState.Upcoming : ProgressCellState.Missed,
                        };
                    }).ToList();

                    return new ProgressExerciseDto
                    {
                        ExerciseAssignmentId = a.ExerciseAssignmentId,
                        ExerciseName = a.ExerciseName,
                        Sets = a.Sets,
                        Reps = a.Reps,
                        DurationMinutes = a.DurationMinutes,
                        Status = a.Status,
                        IsRemoved = a.RemovedOn.HasValue && a.RemovedOn <= today,
                        WeekDone = weekDays.Count(d => d <= today && IsDue(a, d) && logsByKey.ContainsKey((a.ExerciseAssignmentId, d))),
                        WeekDue = weekDays.Count(d => d <= today && IsDue(a, d)),
                        Cells = cells,
                    };
                })
                .ToList();

            double? AverageRating(DateOnly from)
            {
                var ratings = completions
                    .Where(c => c.Day >= from && c.Day < from.AddDays(7))
                    .Select(c => c.Rating)
                    .ToList();
                return ratings.Count == 0 ? null : Math.Round(ratings.Average(), 1);
            }

            var weeks = Enumerable.Range(0, TrendWeeks)
                .Select(i => -(TrendWeeks - 1) + i)
                .Select(offset =>
                {
                    var start = thisMonday.AddDays(7 * offset);
                    var range = Enumerable.Range(0, 7).Select(i => start.AddDays(i)).ToList();
                    return new ProgressWeekDto
                    {
                        WeekStart = start,
                        WeekOffset = offset,
                        Done = range.Sum(DoneOn),
                        Due = range.Sum(DueOn),
                    };
                })
                .ToList();

            var loggedDays = completions.Select(c => c.Day).Where(d => d <= today).ToHashSet();
            var (current, longest) = Streaks(loggedDays, today);

            var names = assignments.ToDictionary(a => a.ExerciseAssignmentId, a => a.ExerciseName);

            return new PatientAdherenceDto
            {
                PatientId = patientId,
                Today = today,
                WeekStart = weekStart,
                WeekOffset = weekOffset,
                OldestWeekOffset = oldestOffset,
                WeekDone = days.Sum(d => d.Done),
                WeekDue = days.Sum(d => d.Due),
                WeekActiveDays = weekDays.Count(loggedDays.Contains),
                WeekAverageRating = AverageRating(weekStart),
                PreviousWeekAverageRating = AverageRating(weekStart.AddDays(-7)),
                CurrentStreak = current,
                LongestStreak = longest,
                TotalActiveDays = loggedDays.Count,
                LastLoggedOn = loggedDays.Count == 0 ? null : loggedDays.Max(),
                Days = days,
                Exercises = exercises,
                Weeks = weeks,
                RecentLogs = completions
                    .OrderByDescending(c => c.CompletedAt)
                    .Take(RecentLogCount)
                    .Select(c => new ProgressLogDto
                    {
                        ExerciseName = names.GetValueOrDefault(c.ExerciseAssignmentId, string.Empty),
                        Day = c.Day,
                        Rating = c.Rating,
                        CompletedAt = c.CompletedAt,
                    })
                    .ToList(),
            };
        }

        // Current: consecutive logged days ending today, or yesterday when nothing
        // is logged yet today. Longest: the best run in the history given.
        public static (int Current, int Longest) Streaks(IReadOnlySet<DateOnly> loggedDays, DateOnly today)
        {
            var day = loggedDays.Contains(today) ? today : today.AddDays(-1);
            var current = 0;
            while (loggedDays.Contains(day))
            {
                current++;
                day = day.AddDays(-1);
            }

            var longest = 0;
            foreach (var start in loggedDays.Where(d => !loggedDays.Contains(d.AddDays(-1))))
            {
                var run = 0;
                while (loggedDays.Contains(start.AddDays(run))) run++;
                longest = Math.Max(longest, run);
            }
            return (current, longest);
        }
    }
}
