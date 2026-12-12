using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;

namespace SvitloBar.Core.Diff;

/// <summary>
/// Describes schedule or emergency status changes detected between two feed snapshots for a watched profile.
/// </summary>
/// <param name="Profile">The user location profile affected by this change.</param>
/// <param name="RegionNameUa">Ukrainian display name of the region.</param>
/// <param name="RegionNameEn">English display name of the region.</param>
/// <param name="ChangeKind">Bitmask describing all categories of changes detected.</param>
/// <param name="AffectedDates">Calendar dates (Kyiv time) whose slot schedules changed or were published.</param>
/// <param name="AddedOutageIntervals">Newly added outage intervals on modified dates.</param>
/// <param name="RemovedOutageIntervals">Previously scheduled outage intervals that were removed on modified dates.</param>
/// <param name="NewTomorrowOutageIntervals">Outage intervals contained in a newly published tomorrow schedule.</param>
public sealed record ScheduleChangeEvent(
    LocationProfile Profile,
    string RegionNameUa,
    string RegionNameEn,
    ScheduleChangeKind ChangeKind,
    IReadOnlyList<DateOnly> AffectedDates,
    IReadOnlyList<ScheduleInterval> AddedOutageIntervals,
    IReadOnlyList<ScheduleInterval> RemovedOutageIntervals,
    IReadOnlyList<ScheduleInterval> NewTomorrowOutageIntervals,
    bool TomorrowHasUnknownSlots = false);
