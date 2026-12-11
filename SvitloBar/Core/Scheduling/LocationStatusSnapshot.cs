using SvitloBar.Core.Models;

namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Computed real-time status, active interval, countdown targets, and effective timelines for a location profile.
/// </summary>
/// <param name="Profile">Evaluated user location profile.</param>
/// <param name="Region">Matched region metadata from the feed, or <c>null</c> if unavailable.</param>
/// <param name="EvaluatedAtKyiv">Kyiv wall-clock timestamp at which this snapshot was calculated.</param>
/// <param name="CurrentStatus">Effective live power status (accounting for regional emergency mode).</param>
/// <param name="IsEmergency">Whether regional emergency shutdowns are currently flagged active.</param>
/// <param name="IsStale">Whether today's schedule data is missing or outdated relative to Kyiv's current date.</param>
/// <param name="EffectiveToday">Active 24-hour schedule for today (including offline rollover promotion), or <c>null</c>.</param>
/// <param name="EffectiveTomorrow">Published 24-hour schedule for tomorrow, or <c>null</c> when unpublished or rolled over.</param>
/// <param name="CurrentInterval">Contiguous interval containing <paramref name="EvaluatedAtKyiv"/> (may span midnight into tomorrow).</param>
/// <param name="NextEventTimeKyiv">Exact Kyiv timestamp of the next state change, or <c>null</c> if none is known.</param>
/// <param name="NextEventState">Target <see cref="SlotState"/> after <paramref name="NextEventTimeKyiv"/>.</param>
/// <param name="TimeUntilNextEvent">Remaining duration until <paramref name="NextEventTimeKyiv"/>, or <c>null</c>.</param>
/// <param name="NextOutageInterval">Next scheduled outage interval starting strictly after <paramref name="EvaluatedAtKyiv"/>, or <c>null</c>.</param>
/// <param name="TimeUntilNextOutage">Remaining duration until <paramref name="NextOutageInterval"/> begins, or <c>null</c>.</param>
/// <param name="TodayIntervals">Merged contiguous intervals for <paramref name="EffectiveToday"/>.</param>
/// <param name="TomorrowIntervals">Merged contiguous intervals for <paramref name="EffectiveTomorrow"/>.</param>
public sealed record LocationStatusSnapshot(
    LocationProfile Profile,
    RegionSchedule? Region,
    DateTime EvaluatedAtKyiv,
    PowerStatus CurrentStatus,
    bool IsEmergency,
    bool IsStale,
    DaySchedule? EffectiveToday,
    DaySchedule? EffectiveTomorrow,
    ScheduleInterval? CurrentInterval,
    DateTime? NextEventTimeKyiv,
    SlotState? NextEventState,
    TimeSpan? TimeUntilNextEvent,
    ScheduleInterval? NextOutageInterval,
    TimeSpan? TimeUntilNextOutage,
    IReadOnlyList<ScheduleInterval> TodayIntervals,
    IReadOnlyList<ScheduleInterval> TomorrowIntervals);
