using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Diff;

public sealed class ScheduleDiffDetectorTests
{
    private readonly ScheduleDiffDetector _detector = new();

    private static readonly LocationProfile Lviv11 = new()
    {
        Id = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"),
        Label = "Home",
        RegionId = "lvivska-oblast",
        GroupId = "1.1",
        IsPrimary = true
    };

    private static readonly LocationProfile Ternopil22 = new()
    {
        Id = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"),
        Label = "Friend",
        RegionId = "ternopilska-oblast",
        GroupId = "2.2",
        IsPrimary = false
    };

    private static ScheduleFeed BuildFeed(
        DateOnly dateToday,
        params (string RegionId, string NameUa, bool Emergency, (string GroupId, DaySchedule? Today, DaySchedule? Tomorrow)[] Groups)[] regions)
    {
        var regionDict = new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase);

        foreach (var (regionId, nameUa, emergency, groups) in regions)
        {
            var groupDict = new Dictionary<string, GroupSchedule>(StringComparer.OrdinalIgnoreCase);
            foreach (var (groupId, today, tomorrow) in groups)
            {
                groupDict[groupId] = new GroupSchedule(groupId, today, tomorrow);
            }

            regionDict[regionId] = new RegionSchedule(
                regionId,
                nameUa,
                regionId,
                emergency,
                groupDict,
                groupDict.Keys.ToArray());
        }

        return new ScheduleFeed(dateToday, dateToday.AddDays(1), DateTimeOffset.UtcNow, regionDict);
    }

    [Fact]
    public void MissingOrUnknownSlots_DoNotConfirmCancellation()
    {
        var date = new DateOnly(2026, 12, 11);
        ScheduleFeed WithDay(DaySchedule? day) =>
            BuildFeed(date, (Lviv11.RegionId, "Lviv", false, [("1.1", day, null)]));
        var before = WithDay(TestFeedBuilder.BuildDaySchedule(date, SlotState.Outage));
        var unknown = WithDay(TestFeedBuilder.BuildDaySchedule(date, SlotState.Unknown));
        foreach (var next in new[] { unknown, WithDay(null) })
        {
            var change = Assert.Single(_detector.DetectChanges(before, next, [Lviv11]));
            Assert.Empty(change.RemovedOutageIntervals);
            Assert.Equal(ScheduleChangeKind.TodayScheduleChanged, change.ChangeKind);
        }
    }

    [Fact]
    public void DetectChanges_UnselectedGroupOrRegionModified_ReturnsEmpty()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var greenDay = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var modifiedDay = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(12, 0), TestFeedBuilder.Slot(14, 0), SlotState.Outage));

        var prev = BuildFeed(
            dec11,
            ("lvivska-oblast", "Львівська область", false, [("1.1", greenDay, null), ("1.2", greenDay, null)]),
            ("kyiv", "Київ", false, [("1.1", greenDay, null)]));

        // Only unselected Lviv 1.2 and unselected Kyiv 1.1 changed.
        var curr = BuildFeed(
            dec11,
            ("lvivska-oblast", "Львівська область", false, [("1.1", greenDay, null), ("1.2", modifiedDay, null)]),
            ("kyiv", "Київ", true, [("1.1", modifiedDay, null)]));

        var changes = _detector.DetectChanges(prev, curr, [Lviv11]);

        Assert.Empty(changes);
    }

    [Fact]
    public void DetectChanges_WatchedGroupTodayChanged_ReturnsExactAddedAndRemovedOutages()
    {
        var dec11 = new DateOnly(2026, 12, 11);

        var prevToday = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(10, 0), TestFeedBuilder.Slot(12, 0), SlotState.Outage));

        var currToday = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(10, 0), TestFeedBuilder.Slot(11, 0), SlotState.Outage), // 11:00–12:00 removed
            (TestFeedBuilder.Slot(18, 0), TestFeedBuilder.Slot(20, 0), SlotState.Outage)); // 18:00–20:00 added

        var prev = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", prevToday, null)]));
        var curr = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", currToday, null)]));

        var changes = _detector.DetectChanges(prev, curr, [Lviv11]);

        var evt = Assert.Single(changes);
        Assert.Equal(Lviv11, evt.Profile);
        Assert.Equal(ScheduleChangeKind.TodayScheduleChanged, evt.ChangeKind);
        Assert.Equal([dec11], evt.AffectedDates);

        var added = Assert.Single(evt.AddedOutageIntervals);
        Assert.Equal("18:00 – 20:00", added.FormatTimeRange());

        var removed = Assert.Single(evt.RemovedOutageIntervals);
        Assert.Equal("11:00 – 12:00", removed.FormatTimeRange());
    }

    [Fact]
    public void DetectChanges_TomorrowNewlyPublishedAndLaterModified_EmitsDistinctChangeKinds()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var today = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var tomorrowV1 = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(9, 0), TestFeedBuilder.Slot(11, 0), SlotState.Outage));
        var tomorrowV2 = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(9, 0), TestFeedBuilder.Slot(12, 0), SlotState.Outage));

        var feedWithoutTomorrow = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", today, null)]));
        var feedWithTomorrowV1 = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", today, tomorrowV1)]));
        var feedWithTomorrowV2 = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", today, tomorrowV2)]));

        var publishedChanges = _detector.DetectChanges(feedWithoutTomorrow, feedWithTomorrowV1, [Lviv11]);
        var published = Assert.Single(publishedChanges);
        Assert.Equal(ScheduleChangeKind.TomorrowSchedulePublished, published.ChangeKind);
        Assert.Equal([dec12], published.AffectedDates);
        Assert.Equal("09:00 – 11:00", Assert.Single(published.NewTomorrowOutageIntervals).FormatTimeRange());

        var modifiedChanges = _detector.DetectChanges(feedWithTomorrowV1, feedWithTomorrowV2, [Lviv11]);
        var modified = Assert.Single(modifiedChanges);
        Assert.Equal(ScheduleChangeKind.TomorrowScheduleChanged, modified.ChangeKind);
        Assert.Equal("11:00 – 12:00", Assert.Single(modified.AddedOutageIntervals).FormatTimeRange());
        Assert.Empty(modified.RemovedOutageIntervals);
    }

    [Fact]
    public void DetectChanges_RoutineMidnightRollover_DoesNotEmitFalseAlerts()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var dec11Day = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var dec12Day = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(14, 0), TestFeedBuilder.Slot(16, 0), SlotState.Outage));

        // Before midnight: Dec 11 is Today, Dec 12 is Tomorrow.
        var beforeMidnight = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", dec11Day, dec12Day)]));

        // After midnight: Dec 12 is now Today (identical slots), Dec 13 Tomorrow is unpublished.
        var afterMidnight = BuildFeed(dec12, ("lvivska-oblast", "Львівська область", false, [("1.1", dec12Day, null)]));

        var changes = _detector.DetectChanges(beforeMidnight, afterMidnight, [Lviv11]);

        Assert.Empty(changes);
    }

    [Fact]
    public void DetectChanges_MidnightRolloverWithRevision_EmitsTodayScheduleChanged()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var dec11Day = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var dec12Original = TestFeedBuilder.BuildDaySchedule(dec12, SlotState.PowerOn);
        var dec12Revised = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(15, 0), TestFeedBuilder.Slot(17, 0), SlotState.Outage));

        var beforeMidnight = BuildFeed(dec11, ("lvivska-oblast", "Львівська область", false, [("1.1", dec11Day, dec12Original)]));
        var afterMidnightRevised = BuildFeed(dec12, ("lvivska-oblast", "Львівська область", false, [("1.1", dec12Revised, null)]));

        var changes = _detector.DetectChanges(beforeMidnight, afterMidnightRevised, [Lviv11]);

        var evt = Assert.Single(changes);
        Assert.Equal(ScheduleChangeKind.TodayScheduleChanged, evt.ChangeKind);
        Assert.Equal("15:00 – 17:00", Assert.Single(evt.AddedOutageIntervals).FormatTimeRange());
    }

    [Fact]
    public void DetectChanges_EmergencyTransitionsAndMultipleWatchedProfiles_ReportsEachAffectedProfile()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var greenDay = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var outageDay = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(20, 0), TestFeedBuilder.Slot(22, 0), SlotState.Outage));

        var prev = BuildFeed(
            dec11,
            ("lvivska-oblast", "Львівська область", false, [("1.1", greenDay, null)]),
            ("ternopilska-oblast", "Тернопільська область", true, [("2.2", greenDay, null)]));

        var curr = BuildFeed(
            dec11,
            ("lvivska-oblast", "Львівська область", true, [("1.1", greenDay, null)]),
            ("ternopilska-oblast", "Тернопільська область", false, [("2.2", outageDay, null)]));

        var changes = _detector.DetectChanges(prev, curr, [Lviv11, Ternopil22]);

        Assert.Equal(2, changes.Count);

        var lvivChange = changes.Single(c => c.Profile.Id == Lviv11.Id);
        Assert.Equal(ScheduleChangeKind.EmergencyStarted, lvivChange.ChangeKind);

        var ternopilChange = changes.Single(c => c.Profile.Id == Ternopil22.Id);
        Assert.True(ternopilChange.ChangeKind.HasFlag(ScheduleChangeKind.EmergencyEnded));
        Assert.True(ternopilChange.ChangeKind.HasFlag(ScheduleChangeKind.TodayScheduleChanged));
    }
}
