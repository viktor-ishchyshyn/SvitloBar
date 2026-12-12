using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;

namespace SvitloBar.Core.Diff;

/// <summary>
/// Compares two <see cref="ScheduleFeed"/> snapshots strictly for the user's watched location profiles,
/// ignoring modifications to unrelated regions or subgroups.
/// </summary>
public sealed class ScheduleDiffDetector
{
    /// <summary>
    /// Detects relevant schedule and emergency transitions affecting <paramref name="watchedProfiles"/>.
    /// Aligns schedules by calendar date so routine midnight rollovers do not generate false alerts.
    /// </summary>
    /// <param name="previous">Previously cached feed snapshot.</param>
    /// <param name="current">Newly fetched feed snapshot.</param>
    /// <param name="watchedProfiles">User-selected location profiles to monitor.</param>
    /// <returns>List of <see cref="ScheduleChangeEvent"/> entries for profiles with actual changes.</returns>
    public IReadOnlyList<ScheduleChangeEvent> DetectChanges(
        ScheduleFeed previous,
        ScheduleFeed current,
        IReadOnlyList<LocationProfile> watchedProfiles)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(watchedProfiles);

        if (watchedProfiles.Count == 0)
        {
            return Array.Empty<ScheduleChangeEvent>();
        }

        var changes = new List<ScheduleChangeEvent>();

        foreach (var profile in watchedProfiles)
        {
            if (profile is null)
            {
                continue;
            }

            var change = DetectProfileChange(previous, current, profile);
            if (change is not null)
            {
                changes.Add(change);
            }
        }

        return changes;
    }

    private static ScheduleChangeEvent? DetectProfileChange(
        ScheduleFeed previous,
        ScheduleFeed current,
        LocationProfile profile)
    {
        var currRegion = current.GetRegion(profile.RegionId);
        if (currRegion is null)
        {
            return null;
        }

        var prevRegion = previous.GetRegion(profile.RegionId);
        var prevGroup = prevRegion?.GetGroup(profile.GroupId);
        var currGroup = currRegion.GetGroup(profile.GroupId);

        var changeKind = ScheduleChangeKind.None;
        var affectedDates = new List<DateOnly>();
        var addedOutages = new List<ScheduleInterval>();
        var removedOutages = new List<ScheduleInterval>();
        var newTomorrowOutages = new List<ScheduleInterval>();

        // 1. Regional emergency flag transitions.
        if (prevRegion is not null)
        {
            if (!prevRegion.IsEmergency && currRegion.IsEmergency)
            {
                changeKind |= ScheduleChangeKind.EmergencyStarted;
            }
            else if (prevRegion.IsEmergency && !currRegion.IsEmergency)
            {
                changeKind |= ScheduleChangeKind.EmergencyEnded;
            }
        }

        // 2. Date-aligned comparison for current.DateToday (handles midnight rollover cleanly).
        var currToday = currGroup?.Today;
        var prevMatchingToday = prevGroup?.GetScheduleForDate(current.DateToday);

        if (currToday is not null)
        {
            if (prevMatchingToday is not null)
            {
                if (!prevMatchingToday.HasEquivalentSlots(currToday))
                {
                    changeKind |= ScheduleChangeKind.TodayScheduleChanged;
                    affectedDates.Add(current.DateToday);
                    AppendOutageDeltas(prevMatchingToday, currToday, addedOutages, removedOutages);
                }
            }
            else if (previous.DateToday == current.DateToday)
            {
                // Today's schedule was previously absent on the same calendar day and has now appeared.
                changeKind |= ScheduleChangeKind.TodayScheduleChanged;
                affectedDates.Add(current.DateToday);
                addedOutages.AddRange(ExtractOutageIntervals(currToday));
            }
        }
        else if (prevMatchingToday is not null && previous.DateToday == current.DateToday)
        {
            // Today's schedule was retracted on the same day.
            changeKind |= ScheduleChangeKind.TodayScheduleChanged;
            affectedDates.Add(current.DateToday);
            // A withdrawn schedule is not evidence that power will be restored.
        }

        // 3. Date-aligned comparison for current.DateTomorrow.
        var currTomorrow = currGroup?.Tomorrow;
        var prevMatchingTomorrow = prevGroup?.GetScheduleForDate(current.DateTomorrow);

        if (prevMatchingTomorrow is null && currTomorrow is not null)
        {
            changeKind |= ScheduleChangeKind.TomorrowSchedulePublished;
            affectedDates.Add(current.DateTomorrow);
            newTomorrowOutages.AddRange(ExtractOutageIntervals(currTomorrow));
        }
        else if (prevMatchingTomorrow is not null && currTomorrow is not null)
        {
            if (!prevMatchingTomorrow.HasEquivalentSlots(currTomorrow))
            {
                changeKind |= ScheduleChangeKind.TomorrowScheduleChanged;
                affectedDates.Add(current.DateTomorrow);
                AppendOutageDeltas(prevMatchingTomorrow, currTomorrow, addedOutages, removedOutages);
            }
        }
        else if (prevMatchingTomorrow is not null && currTomorrow is null)
        {
            changeKind |= ScheduleChangeKind.TomorrowScheduleChanged;
            affectedDates.Add(current.DateTomorrow);
            // No confirmed cancellations while the new schedule is unavailable.
        }

        if (changeKind == ScheduleChangeKind.None)
        {
            return null;
        }

        return new ScheduleChangeEvent(
            Profile: profile,
            RegionNameUa: currRegion.NameUa,
            RegionNameEn: currRegion.NameEn,
            ChangeKind: changeKind,
            AffectedDates: affectedDates,
            AddedOutageIntervals: addedOutages,
            RemovedOutageIntervals: removedOutages,
            NewTomorrowOutageIntervals: newTomorrowOutages,
            TomorrowHasUnknownSlots: currTomorrow?.Slots.Any(slot => slot.State == SlotState.Unknown) == true);
    }

    private static IEnumerable<ScheduleInterval> ExtractOutageIntervals(DaySchedule day)
    {
        return ScheduleCalculator.BuildDayIntervals(day)
            .Where(interval => interval.State == SlotState.Outage);
    }

    private static void AppendOutageDeltas(
        DaySchedule previousDay,
        DaySchedule currentDay,
        List<ScheduleInterval> addedOutages,
        List<ScheduleInterval> removedOutages)
    {
        DateTime dayStart = currentDay.Date.ToDateTime(TimeOnly.MinValue);

        AppendContiguousMatchingSlots(
            dayStart,
            slotIndex => previousDay.Slots[slotIndex].State != SlotState.Outage
                && currentDay.Slots[slotIndex].State == SlotState.Outage,
            addedOutages);

        AppendContiguousMatchingSlots(
            dayStart,
            slotIndex => previousDay.Slots[slotIndex].State == SlotState.Outage
                && currentDay.Slots[slotIndex].State is SlotState.PowerOn or SlotState.Possible,
            removedOutages);
    }

    private static void AppendContiguousMatchingSlots(
        DateTime dayStart,
        Func<int, bool> predicate,
        List<ScheduleInterval> target)
    {
        int runStart = -1;

        for (int i = 0; i < DaySchedule.SlotsPerDay; i++)
        {
            if (predicate(i))
            {
                if (runStart < 0)
                {
                    runStart = i;
                }
            }
            else if (runStart >= 0)
            {
                target.Add(new ScheduleInterval(
                    dayStart.AddMinutes(runStart * 30),
                    dayStart.AddMinutes(i * 30),
                    SlotState.Outage));
                runStart = -1;
            }
        }

        if (runStart >= 0)
        {
            target.Add(new ScheduleInterval(
                dayStart.AddMinutes(runStart * 30),
                dayStart.AddMinutes(DaySchedule.SlotsPerDay * 30),
                SlotState.Outage));
        }
    }
}
