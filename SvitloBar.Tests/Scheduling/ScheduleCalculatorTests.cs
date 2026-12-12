using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Scheduling;

public sealed class ScheduleCalculatorTests
{
    private static readonly LocationProfile LvivProfile = new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Label = "Home",
        RegionId = "lvivska-oblast",
        GroupId = "1.1",
        IsPrimary = true
    };

    private static ScheduleFeed CreateFeed(
        DateOnly dateToday,
        DaySchedule? today,
        DaySchedule? tomorrow = null,
        bool isEmergency = false)
    {
        var group = new GroupSchedule("1.1", today, tomorrow);
        var region = new RegionSchedule(
            "lvivska-oblast",
            "Львівська область",
            "Lviv Region",
            isEmergency,
            new Dictionary<string, GroupSchedule>(StringComparer.OrdinalIgnoreCase) { ["1.1"] = group },
            ["1.1"]);

        return new ScheduleFeed(
            dateToday,
            dateToday.AddDays(1),
            DateTimeOffset.UtcNow,
            new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase) { ["lvivska-oblast"] = region });
    }

    [Theory]
    [InlineData(3, 29, 60)]
    [InlineData(10, 25, 180)]
    public void Countdown_UsesElapsedTimeAcrossKyivDst(int month, int day, int expectedMinutes)
    {
        var date = new DateOnly(2026, month, day);
        var schedule = TestFeedBuilder.BuildDaySchedule(date, SlotState.PowerOn, (9, 12, SlotState.Outage));
        var now = FakeClock.FromKyivLocal(2026, month, day, 2, 30);
        var result = new ScheduleCalculator().Evaluate(CreateFeed(date, schedule), LvivProfile, now);
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), result.TimeUntilNextEvent);
        Assert.Equal(result.TimeUntilNextEvent, result.TimeUntilNextOutage);
    }

    [Fact]
    public void RepeatedHour_DoesNotRestartOutageOrWarnTwice()
    {
        var date = new DateOnly(2026, 10, 25);
        var schedule = TestFeedBuilder.BuildDaySchedule(date, SlotState.PowerOn, (7, 8, SlotState.Outage));
        var secondOccurrence = new DateTimeOffset(2026, 10, 25, 3, 15, 0, TimeSpan.FromHours(2));
        var result = new ScheduleCalculator().Evaluate(CreateFeed(date, schedule), LvivProfile, secondOccurrence);
        Assert.Equal(PowerStatus.Outage, result.CurrentStatus);
        Assert.Equal(TimeSpan.FromMinutes(45), result.TimeUntilNextEvent);
        Assert.Null(result.NextOutageInterval);
    }

    [Fact]
    public void SpringGap_SkipsNonexistentOutage()
    {
        var date = new DateOnly(2026, 3, 29);
        var schedule = TestFeedBuilder.BuildDaySchedule(date, SlotState.PowerOn, (6, 8, SlotState.Outage));
        var beforeGap = FakeClock.FromKyivLocal(2026, 3, 29, 2, 45);
        var result = new ScheduleCalculator().Evaluate(CreateFeed(date, schedule), LvivProfile, beforeGap);
        Assert.Null(result.NextEventTimeKyiv);
        Assert.Null(result.NextOutageInterval);
    }

    [Fact]
    public void Evaluate_MidIntervalAndExactBoundaries_ComputesAccurateStatusAndCountdown()
    {
        var date = new DateOnly(2026, 12, 11);
        var today = TestFeedBuilder.BuildDaySchedule(
            date,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage));
        var feed = CreateFeed(date, today);

        var calculator = new ScheduleCalculator();

        // 17:40 Kyiv -> PowerOn, outage starts in 1h 20m at 19:00.
        var beforeOutage = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 17, 40));
        Assert.Equal(PowerStatus.PowerOn, beforeOutage.CurrentStatus);
        Assert.False(beforeOutage.IsStale);
        Assert.Equal(new DateTime(2026, 12, 11, 0, 0, 0), beforeOutage.CurrentInterval!.StartKyiv);
        Assert.Equal(new DateTime(2026, 12, 11, 19, 0, 0), beforeOutage.CurrentInterval.EndKyiv);
        Assert.Equal(new DateTime(2026, 12, 11, 19, 0, 0), beforeOutage.NextEventTimeKyiv);
        Assert.Equal(SlotState.Outage, beforeOutage.NextEventState);
        Assert.Equal(TimeSpan.FromMinutes(80), beforeOutage.TimeUntilNextEvent);
        Assert.Equal(new DateTime(2026, 12, 11, 19, 0, 0), beforeOutage.NextOutageInterval!.StartKyiv);
        Assert.Equal(TimeSpan.FromMinutes(80), beforeOutage.TimeUntilNextOutage);

        // Exact boundary 19:00:00 Kyiv -> immediately Outage for 2h 00m.
        var exactStart = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 19, 0, 0));
        Assert.Equal(PowerStatus.Outage, exactStart.CurrentStatus);
        Assert.Equal("19:00 – 21:00", exactStart.CurrentInterval!.FormatTimeRange());
        Assert.Equal(TimeSpan.FromHours(2), exactStart.TimeUntilNextEvent);
        Assert.Equal(SlotState.PowerOn, exactStart.NextEventState);
        Assert.Null(exactStart.NextOutageInterval);

        // Exact half-hour boundary 19:30:00 Kyiv -> still in 19:00–21:00 outage with 1h 30m left.
        var halfHourBoundary = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 19, 30, 0));
        Assert.Equal(PowerStatus.Outage, halfHourBoundary.CurrentStatus);
        Assert.Equal(TimeSpan.FromMinutes(90), halfHourBoundary.TimeUntilNextEvent);

        // Exact end boundary 21:00:00 Kyiv -> back to PowerOn, tomorrow unpublished -> no next event.
        var exactEnd = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 21, 0, 0));
        Assert.Equal(PowerStatus.PowerOn, exactEnd.CurrentStatus);
        Assert.Equal("21:00 – 24:00", exactEnd.CurrentInterval!.FormatTimeRange());
        Assert.Null(exactEnd.NextEventTimeKyiv);
        Assert.Null(exactEnd.TimeUntilNextEvent);
    }

    [Fact]
    public void Evaluate_CrossMidnightOutageWithPublishedTomorrow_MergesIntervalAcrossMidnight()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var today = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(22, 0), DaySchedule.SlotsPerDay, SlotState.Outage));

        var tomorrow = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (0, TestFeedBuilder.Slot(1, 30), SlotState.Outage));

        var feed = CreateFeed(dec11, today, tomorrow);
        var calculator = new ScheduleCalculator();

        var snapshot = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 22, 30));

        Assert.Equal(PowerStatus.Outage, snapshot.CurrentStatus);
        Assert.NotNull(snapshot.CurrentInterval);
        Assert.True(snapshot.CurrentInterval.SpansMidnight);
        Assert.Equal(new DateTime(2026, 12, 11, 22, 0, 0), snapshot.CurrentInterval.StartKyiv);
        Assert.Equal(new DateTime(2026, 12, 12, 1, 30, 0), snapshot.CurrentInterval.EndKyiv);
        Assert.Equal(new DateTime(2026, 12, 12, 1, 30, 0), snapshot.NextEventTimeKyiv);
        Assert.Equal(SlotState.PowerOn, snapshot.NextEventState);
        Assert.Equal(TimeSpan.FromHours(3), snapshot.TimeUntilNextEvent);
        Assert.NotNull(snapshot.EffectiveTomorrow);
    }

    [Fact]
    public void Evaluate_UpcomingOutageAtTomorrowMidnight_DetectsCountdownBeforeMidnight()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var today = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var tomorrow = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (0, TestFeedBuilder.Slot(2, 0), SlotState.Outage));

        var feed = CreateFeed(dec11, today, tomorrow);
        var calculator = new ScheduleCalculator();

        var snapshot = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 23, 45));

        Assert.Equal(PowerStatus.PowerOn, snapshot.CurrentStatus);
        Assert.Equal(new DateTime(2026, 12, 12, 0, 0, 0), snapshot.NextEventTimeKyiv);
        Assert.Equal(SlotState.Outage, snapshot.NextEventState);
        Assert.Equal(TimeSpan.FromMinutes(15), snapshot.TimeUntilNextEvent);
        Assert.Equal(TimeSpan.FromMinutes(15), snapshot.TimeUntilNextOutage);
    }

    [Fact]
    public void Evaluate_OfflineDateRolloverPastMidnight_PromotesCachedTomorrowToToday()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var today = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var tomorrow = TestFeedBuilder.BuildDaySchedule(
            dec12,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(8, 0), TestFeedBuilder.Slot(10, 0), SlotState.Outage));

        // Feed was fetched on Dec 11, now clock is Dec 12 08:20 while offline.
        var feed = CreateFeed(dec11, today, tomorrow);
        var clock = new FakeClock(FakeClock.FromKyivLocal(2026, 12, 12, 8, 20));
        var calculator = new ScheduleCalculator(clock);

        var snapshot = calculator.Evaluate(feed, LvivProfile);

        Assert.False(snapshot.IsStale);
        Assert.Equal(PowerStatus.Outage, snapshot.CurrentStatus);
        Assert.NotNull(snapshot.EffectiveToday);
        Assert.Equal(dec12, snapshot.EffectiveToday.Date);
        Assert.Null(snapshot.EffectiveTomorrow);
        Assert.Equal(TimeSpan.FromMinutes(100), snapshot.TimeUntilNextEvent);
    }

    [Fact]
    public void Evaluate_OfflineRolloverWithoutTomorrowOrTwoDaysOld_MarksStaleAndUnknown()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var today = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var feedWithoutTomorrow = CreateFeed(dec11, today, tomorrow: null);
        var calculator = new ScheduleCalculator();

        // Dec 12 without cached tomorrow -> stale/unknown.
        var nextDay = calculator.Evaluate(feedWithoutTomorrow, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 12, 9, 0));
        Assert.True(nextDay.IsStale);
        Assert.Equal(PowerStatus.Unknown, nextDay.CurrentStatus);
        Assert.Null(nextDay.EffectiveToday);

        // Dec 13 (2 days later) even if Dec 12 had been cached -> stale/unknown.
        var feedWithTomorrow = CreateFeed(dec11, today, TestFeedBuilder.BuildDaySchedule(dec11.AddDays(1), SlotState.PowerOn));
        var twoDaysLater = calculator.Evaluate(feedWithTomorrow, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 13, 9, 0));
        Assert.True(twoDaysLater.IsStale);
        Assert.Equal(PowerStatus.Unknown, twoDaysLater.CurrentStatus);
    }

    [Fact]
    public void Evaluate_RegionalEmergencyFlag_OverridesPowerOnSlotWithEmergencyStatus()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var today = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);
        var feed = CreateFeed(dec11, today, isEmergency: true);
        var calculator = new ScheduleCalculator();

        var snapshot = calculator.Evaluate(feed, LvivProfile, FakeClock.FromKyivLocal(2026, 12, 11, 12, 0));

        Assert.True(snapshot.IsEmergency);
        Assert.False(snapshot.IsStale);
        Assert.Equal(PowerStatus.Emergency, snapshot.CurrentStatus);
    }

    [Fact]
    public void Evaluate_UtcTimestampsConvertAccuratelyToKyivWinterAndSummerTime()
    {
        // Winter (EET = UTC+2): 17:00 UTC == 19:00 Kyiv.
        var winterDate = new DateOnly(2026, 12, 11);
        var winterSchedule = TestFeedBuilder.BuildDaySchedule(
            winterDate,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(20, 0), SlotState.Outage));
        var winterFeed = CreateFeed(winterDate, winterSchedule);

        var calculator = new ScheduleCalculator();
        var winterSnap = calculator.Evaluate(winterFeed, LvivProfile, new DateTimeOffset(2026, 12, 11, 17, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTime(2026, 12, 11, 19, 0, 0), winterSnap.EvaluatedAtKyiv);
        Assert.Equal(PowerStatus.Outage, winterSnap.CurrentStatus);

        // Summer DST (EEST = UTC+3): 16:00 UTC == 19:00 Kyiv.
        var summerDate = new DateOnly(2026, 7, 15);
        var summerSchedule = TestFeedBuilder.BuildDaySchedule(
            summerDate,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(20, 0), SlotState.Outage));
        var summerFeed = CreateFeed(summerDate, summerSchedule);

        var summerSnap = calculator.Evaluate(summerFeed, LvivProfile, new DateTimeOffset(2026, 7, 15, 16, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTime(2026, 7, 15, 19, 0, 0), summerSnap.EvaluatedAtKyiv);
        Assert.Equal(PowerStatus.Outage, summerSnap.CurrentStatus);
    }

    [Fact]
    public void FindIntervalContainingSlot_ReturnsContiguousHoverInterval()
    {
        var date = new DateOnly(2026, 12, 11);
        var day = TestFeedBuilder.BuildDaySchedule(
            date,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(14, 30), TestFeedBuilder.Slot(17, 0), SlotState.Outage),
            (TestFeedBuilder.Slot(22, 0), DaySchedule.SlotsPerDay, SlotState.Possible));

        var outageInterval = ScheduleCalculator.FindIntervalContainingSlot(day, TestFeedBuilder.Slot(15, 30));
        Assert.Equal(SlotState.Outage, outageInterval.State);
        Assert.Equal("14:30 – 17:00", outageInterval.FormatTimeRange());

        var endOfDayInterval = ScheduleCalculator.FindIntervalContainingSlot(day, 47);
        Assert.Equal(SlotState.Possible, endOfDayInterval.State);
        Assert.Equal("22:00 – 24:00", endOfDayInterval.FormatTimeRange());
    }
}
