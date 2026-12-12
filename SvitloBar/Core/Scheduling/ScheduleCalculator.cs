using SvitloBar.Core.Models;

namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Evaluates real-time power status, merged intervals, cross-midnight countdowns,
/// and offline date rollovers for user location profiles in Kyiv time.
/// </summary>
public sealed class ScheduleCalculator
{
    private readonly IClock _clock;

    /// <summary>
    /// Initializes a new <see cref="ScheduleCalculator"/> backed by the given clock.
    /// </summary>
    /// <param name="clock">Clock providing current UTC time; defaults to <see cref="SystemClock.Instance"/>.</param>
    public ScheduleCalculator(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>
    /// Evaluates the current status snapshot for <paramref name="profile"/> using the calculator's clock.
    /// </summary>
    /// <param name="feed">Latest parsed schedule feed, or <c>null</c> if none is cached yet.</param>
    /// <param name="profile">Target location profile.</param>
    /// <returns>A computed <see cref="LocationStatusSnapshot"/>.</returns>
    public LocationStatusSnapshot Evaluate(ScheduleFeed? feed, LocationProfile profile)
    {
        return Evaluate(feed, profile, _clock.UtcNow);
    }

    /// <summary>
    /// Evaluates the status snapshot for <paramref name="profile"/> at a specific UTC instant.
    /// </summary>
    /// <param name="feed">Latest parsed schedule feed, or <c>null</c> if none is cached yet.</param>
    /// <param name="profile">Target location profile.</param>
    /// <param name="nowUtc">UTC evaluation instant.</param>
    /// <returns>A computed <see cref="LocationStatusSnapshot"/>.</returns>
    public LocationStatusSnapshot Evaluate(ScheduleFeed? feed, LocationProfile profile, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(profile);

        DateTime nowKyiv = KyivTimeProvider.GetKyivLocalDateTime(nowUtc);
        DateOnly nowDate = DateOnly.FromDateTime(nowKyiv);

        if (feed is null)
        {
            return CreateEmptySnapshot(profile, region: null, nowKyiv, isEmergency: false, isStale: true);
        }

        var region = feed.GetRegion(profile.RegionId);
        if (region is null)
        {
            return CreateEmptySnapshot(profile, region: null, nowKyiv, isEmergency: false, isStale: true);
        }

        var group = region.GetGroup(profile.GroupId);

        DaySchedule? effectiveToday;
        DaySchedule? effectiveTomorrow;
        bool isStale;
        bool isEmergencyActive;

        if (nowDate == feed.DateToday)
        {
            effectiveToday = group?.Today;
            effectiveTomorrow = group?.Tomorrow;
            isEmergencyActive = region.IsEmergency;
            isStale = effectiveToday is null && !isEmergencyActive;
        }
        else if (nowDate == feed.DateTomorrow)
        {
            // Offline rollover past midnight: promote previously cached tomorrow schedule to today.
            effectiveToday = group?.Tomorrow;
            effectiveTomorrow = null;
            isEmergencyActive = region.IsEmergency;
            isStale = effectiveToday is null && !isEmergencyActive;
        }
        else if (nowDate < feed.DateToday)
        {
            effectiveToday = null;
            effectiveTomorrow = nowDate.AddDays(1) == feed.DateToday ? group?.Today : null;
            isEmergencyActive = false;
            isStale = true;
        }
        else
        {
            // Cached feed is older than yesterday and cannot represent today's schedule.
            effectiveToday = null;
            effectiveTomorrow = null;
            isEmergencyActive = false;
            isStale = true;
        }

        var todayIntervals = effectiveToday is not null
            ? BuildDayIntervals(effectiveToday)
            : Array.Empty<ScheduleInterval>();

        var tomorrowIntervals = effectiveTomorrow is not null
            ? BuildDayIntervals(effectiveTomorrow)
            : Array.Empty<ScheduleInterval>();

        var combinedIntervals = BuildCombinedIntervals(effectiveToday, effectiveTomorrow);

        ScheduleInterval? currentInterval = null;
        DateTime? nextEventTime = null;
        SlotState? nextEventState = null;
        TimeSpan? timeUntilNextEvent = null;
        ScheduleInterval? nextOutageInterval = null;
        TimeSpan? timeUntilNextOutage = null;

        foreach (var interval in combinedIntervals)
        {
            var end = KyivTimeProvider.ResolveBoundary(interval.EndKyiv);
            if (end <= nowUtc)
            {
                continue;
            }

            var start = KyivTimeProvider.ResolveBoundary(interval.StartKyiv);
            if (start >= end)
            {
                continue; // The entire interval falls inside a DST gap.
            }

            if (start <= nowUtc)
            {
                currentInterval = interval;
                continue;
            }

            if (currentInterval is not null && nextEventTime is null && interval.State != currentInterval.State)
            {
                nextEventTime = start.DateTime;
                nextEventState = interval.State;
                timeUntilNextEvent = start - nowUtc;
            }

            if (interval.State == SlotState.Outage && nextEventTime is not null)
            {
                nextOutageInterval = interval with { StartKyiv = start.DateTime, EndKyiv = end.DateTime };
                timeUntilNextOutage = start - nowUtc;
                break;
            }
        }

        PowerStatus currentStatus = isEmergencyActive
            ? PowerStatus.Emergency
            : MapSlotStateToPowerStatus(currentInterval?.State ?? SlotState.Unknown);

        return new LocationStatusSnapshot(
            Profile: profile,
            Region: region,
            EvaluatedAtKyiv: nowKyiv,
            CurrentStatus: currentStatus,
            IsEmergency: isEmergencyActive,
            IsStale: isStale,
            EffectiveToday: effectiveToday,
            EffectiveTomorrow: effectiveTomorrow,
            CurrentInterval: currentInterval,
            NextEventTimeKyiv: nextEventTime,
            NextEventState: nextEventState,
            TimeUntilNextEvent: timeUntilNextEvent,
            NextOutageInterval: nextOutageInterval,
            TimeUntilNextOutage: timeUntilNextOutage,
            TodayIntervals: todayIntervals,
            TomorrowIntervals: tomorrowIntervals);
    }

    /// <summary>
    /// Merges adjacent identical half-hour slots within a single day into contiguous <see cref="ScheduleInterval"/> blocks.
    /// </summary>
    /// <param name="day">Single-day 48-slot schedule.</param>
    /// <returns>Ordered list of contiguous intervals covering the day.</returns>
    public static IReadOnlyList<ScheduleInterval> BuildDayIntervals(DaySchedule day)
    {
        ArgumentNullException.ThrowIfNull(day);

        var result = new List<ScheduleInterval>();
        DateTime dayStart = day.Date.ToDateTime(TimeOnly.MinValue);

        int runStartIndex = 0;
        SlotState runState = day.Slots[0].State;

        for (int i = 1; i < DaySchedule.SlotsPerDay; i++)
        {
            SlotState state = day.Slots[i].State;
            if (state != runState)
            {
                result.Add(new ScheduleInterval(
                    dayStart.AddMinutes(runStartIndex * 30),
                    dayStart.AddMinutes(i * 30),
                    runState));

                runStartIndex = i;
                runState = state;
            }
        }

        result.Add(new ScheduleInterval(
            dayStart.AddMinutes(runStartIndex * 30),
            dayStart.AddMinutes(DaySchedule.SlotsPerDay * 30),
            runState));

        return result;
    }

    /// <summary>
    /// Resolves the contiguous same-state interval within <paramref name="day"/> that contains the given slot index.
    /// Useful for rendering interactive hover tooltips on the 24-hour timeline bar.
    /// </summary>
    /// <param name="day">Target day schedule.</param>
    /// <param name="slotIndex">Zero-based slot index in range [0, 47].</param>
    /// <returns>The contiguous <see cref="ScheduleInterval"/> covering <paramref name="slotIndex"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="slotIndex"/> is outside [0, 47].</exception>
    public static ScheduleInterval FindIntervalContainingSlot(DaySchedule day, int slotIndex)
    {
        ArgumentNullException.ThrowIfNull(day);

        if (slotIndex is < 0 or >= DaySchedule.SlotsPerDay)
        {
            throw new ArgumentOutOfRangeException(nameof(slotIndex), slotIndex, "Slot index must be between 0 and 47.");
        }

        SlotState targetState = day.Slots[slotIndex].State;

        int startIdx = slotIndex;
        while (startIdx > 0 && day.Slots[startIdx - 1].State == targetState)
        {
            startIdx--;
        }

        int endIdx = slotIndex + 1;
        while (endIdx < DaySchedule.SlotsPerDay && day.Slots[endIdx].State == targetState)
        {
            endIdx++;
        }

        DateTime dayStart = day.Date.ToDateTime(TimeOnly.MinValue);
        return new ScheduleInterval(
            dayStart.AddMinutes(startIdx * 30),
            dayStart.AddMinutes(endIdx * 30),
            targetState);
    }

    private static IReadOnlyList<ScheduleInterval> BuildCombinedIntervals(
        DaySchedule? today,
        DaySchedule? tomorrow)
    {
        if (today is null)
        {
            return Array.Empty<ScheduleInterval>();
        }

        var intervals = new List<ScheduleInterval>(BuildDayIntervals(today));

        if (tomorrow is not null && tomorrow.Date == today.Date.AddDays(1))
        {
            var tomorrowIntervals = BuildDayIntervals(tomorrow);
            foreach (var next in tomorrowIntervals)
            {
                if (intervals.Count > 0 &&
                    intervals[^1].State == next.State &&
                    intervals[^1].EndKyiv == next.StartKyiv)
                {
                    intervals[^1] = intervals[^1] with { EndKyiv = next.EndKyiv };
                }
                else
                {
                    intervals.Add(next);
                }
            }
        }

        return intervals;
    }

    private static PowerStatus MapSlotStateToPowerStatus(SlotState state) => state switch
    {
        SlotState.PowerOn => PowerStatus.PowerOn,
        SlotState.Outage => PowerStatus.Outage,
        SlotState.Possible => PowerStatus.Possible,
        _ => PowerStatus.Unknown
    };

    private static LocationStatusSnapshot CreateEmptySnapshot(
        LocationProfile profile,
        RegionSchedule? region,
        DateTime nowKyiv,
        bool isEmergency,
        bool isStale)
    {
        return new LocationStatusSnapshot(
            Profile: profile,
            Region: region,
            EvaluatedAtKyiv: nowKyiv,
            CurrentStatus: isEmergency ? PowerStatus.Emergency : PowerStatus.Unknown,
            IsEmergency: isEmergency,
            IsStale: isStale,
            EffectiveToday: null,
            EffectiveTomorrow: null,
            CurrentInterval: null,
            NextEventTimeKyiv: null,
            NextEventState: null,
            TimeUntilNextEvent: null,
            NextOutageInterval: null,
            TimeUntilNextOutage: null,
            TodayIntervals: Array.Empty<ScheduleInterval>(),
            TomorrowIntervals: Array.Empty<ScheduleInterval>());
    }
}
