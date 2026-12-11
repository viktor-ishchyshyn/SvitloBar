namespace SvitloBar.Core.Models;

/// <summary>
/// Schedule data for a single outage subgroup (e.g. <c>1.1</c>, <c>2.2</c>, <c>60.1</c>).
/// </summary>
/// <param name="GroupId">Subgroup identifier within its region.</param>
/// <param name="Today">Schedule for <see cref="ScheduleFeed.DateToday"/>, or <c>null</c> if unavailable.</param>
/// <param name="Tomorrow">Schedule for <see cref="ScheduleFeed.DateTomorrow"/>, or <c>null</c> if not yet published.</param>
public sealed record GroupSchedule(string GroupId, DaySchedule? Today, DaySchedule? Tomorrow)
{
    /// <summary>
    /// Indicates whether a published schedule exists for tomorrow.
    /// </summary>
    public bool HasTomorrowSchedule => Tomorrow is not null;

    /// <summary>
    /// Returns the day schedule matching a specific calendar date, if present in today or tomorrow slots.
    /// </summary>
    /// <param name="date">Target calendar date in Kyiv time.</param>
    /// <returns>Matching <see cref="DaySchedule"/>, or <c>null</c> if not present.</returns>
    public DaySchedule? GetScheduleForDate(DateOnly date)
    {
        if (Today is not null && Today.Date == date)
        {
            return Today;
        }

        if (Tomorrow is not null && Tomorrow.Date == date)
        {
            return Tomorrow;
        }

        return null;
    }
}
