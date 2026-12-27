using GallowsGame.Models;

namespace GallowsGame.Infrastructure;

public readonly record struct StreakUpdate(int PreviousStreak, int CurrentStreak, bool Updated);

public static class StreakTracker
{
    /// <summary>Counts at most one active day per UTC calendar date.
    /// Registration alone does not count: a zero streak becomes one on the first authenticated visit.
    /// </summary>
    public static StreakUpdate UpdateIfNeeded(User user, DateTime nowUtc, bool refreshLastEntryOnSameDay = false)
    {
        var previousStreak = user.DayOfStreak;
        var today = DateOnly.FromDateTime(nowUtc);
        var lastDay = DateOnly.FromDateTime(DateTime.SpecifyKind(user.LastEntry, DateTimeKind.Utc));

        if (user.DayOfStreak <= 0)
        {
            user.DayOfStreak = 1;
        }
        else if (lastDay == today)
        {
            if (refreshLastEntryOnSameDay)
                user.LastEntry = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            return new StreakUpdate(previousStreak, user.DayOfStreak, false);
        }
        else if (lastDay == today.AddDays(-1))
        {
            user.DayOfStreak++;
        }
        else
        {
            user.DayOfStreak = 1;
        }

        user.LastEntry = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        return new StreakUpdate(previousStreak, user.DayOfStreak, true);
    }
}
