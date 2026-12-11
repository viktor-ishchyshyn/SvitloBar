using SvitloBar.Core.Models;
using SvitloBar.Resources;
using SvitloBar.Tests.TestHelpers;
using SvitloBar.UI.Controls;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.UI;

public sealed class TimelineBarViewModelTests
{
    [Fact]
    public void FromDaySchedule_Builds48SegmentsWithContiguousTooltipsAndMarkerFraction()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var day = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage),
            (TestFeedBuilder.Slot(22, 0), DaySchedule.SlotsPerDay, SlotState.Possible));

        // Today at 18:00 Kyiv -> marker shown at 0.75.
        var todayVm = TimelineBarViewModel.FromDaySchedule(
            day,
            UiStrings.FlyoutTodayLabel,
            currentKyivTime: new DateTime(2026, 12, 11, 18, 0, 0));

        Assert.Equal(48, todayVm.Segments.Count);
        Assert.True(todayVm.Segments[0].IsFirstSegment);
        Assert.True(todayVm.Segments[47].IsLastSegment);
        Assert.Equal("23:30 – 24:00", todayVm.Segments[47].SlotRangeText);
        Assert.True(todayVm.ShowCurrentTimeMarker);
        Assert.Equal(0.75, todayVm.CurrentTimeFraction, precision: 4);
        Assert.StartsWith(UiStrings.FlyoutTodayLabel, todayVm.Title);

        // Segment 39 (19:30–20:00) belongs to merged 19:00–21:00 Outage interval.
        var outageSlot = todayVm.Segments[TestFeedBuilder.Slot(19, 30)];
        Assert.Equal(SlotState.Outage, outageSlot.State);
        Assert.Equal("19:00 – 21:00", outageSlot.IntervalRangeText);
        Assert.Equal("19:00 – 21:00 · Планове відключення", outageSlot.TooltipText);

        // Tomorrow timeline has no current-time marker.
        var tomorrowVm = TimelineBarViewModel.FromDaySchedule(
            day,
            UiStrings.FlyoutTomorrowLabel,
            currentKyivTime: null);

        Assert.False(tomorrowVm.ShowCurrentTimeMarker);
        Assert.Equal(0.0, tomorrowVm.CurrentTimeFraction);
    }

    [Fact]
    public void HighlightIntervalForSlot_HighlightsEntireContiguousBlockAndClearsCleanly()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var day = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage));

        var vm = TimelineBarViewModel.FromDaySchedule(day, UiStrings.FlyoutTodayLabel);

        Assert.False(vm.HasActiveHover);
        Assert.All(vm.Segments, s => Assert.False(s.IsHighlighted));

        // Hover slot 39 (19:30) -> all 4 slots of 19:00–21:00 (indices 38, 39, 40, 41) highlight together.
        vm.HighlightIntervalForSlot(TestFeedBuilder.Slot(19, 30));

        Assert.True(vm.HasActiveHover);
        var highlightedIndices = vm.Segments.Where(s => s.IsHighlighted).Select(s => s.Index).ToArray();
        Assert.Equal([38, 39, 40, 41], highlightedIndices);

        // Clear hover resets everything.
        vm.ClearHighlight();

        Assert.False(vm.HasActiveHover);
        Assert.All(vm.Segments, s => Assert.False(s.IsHighlighted));
    }

    [Fact]
    public void ScalePositioning_Aligns00Left_24Right_AndIntermediate3HourMarksStrictlyCentered()
    {
        const double totalWidth = 384.0;
        const double labelWidth = 12.0;
        const double tickWidth = 1.0;

        // 00 flush left (0%), 24 flush right (100%).
        Assert.Equal(0.0, TimelineBarControl.ComputeTickLeft(0, totalWidth, tickWidth), precision: 4);
        Assert.Equal(0.0, TimelineBarControl.ComputeLabelLeft(0, totalWidth, labelWidth), precision: 4);
        Assert.Equal(totalWidth - tickWidth, TimelineBarControl.ComputeTickLeft(24, totalWidth, tickWidth), precision: 4);
        Assert.Equal(totalWidth - labelWidth, TimelineBarControl.ComputeLabelLeft(24, totalWidth, labelWidth), precision: 4);

        // 03..21 ticks and labels strictly centered on (hour / 24.0 * totalWidth).
        int[] intermediateHours = [3, 6, 9, 12, 15, 18, 21];
        foreach (int hour in intermediateHours)
        {
            double expectedCenter = (hour / 24.0) * totalWidth;

            double tickLeft = TimelineBarControl.ComputeTickLeft(hour, totalWidth, tickWidth);
            Assert.Equal(expectedCenter, tickLeft + (tickWidth / 2.0), precision: 4);

            double labelLeft = TimelineBarControl.ComputeLabelLeft(hour, totalWidth, labelWidth);
            Assert.Equal(expectedCenter, labelLeft + (labelWidth / 2.0), precision: 4);
        }
    }
}
