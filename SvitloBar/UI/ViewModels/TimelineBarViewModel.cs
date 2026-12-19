using System.Globalization;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// ViewModel for a 24-hour 48-segment timeline bar supporting current-time marker positioning
/// and contiguous-interval hover highlighting.
/// </summary>
public sealed class TimelineBarViewModel : ObservableObject
{
    private static readonly CultureInfo UkrainianCulture = CultureInfo.GetCultureInfo("uk-UA");

    private bool _hasActiveHover;

    /// <summary>Localized day heading (e.g. today's label and short date).</summary>
    public string Title { get; }

    /// <summary>Calendar date represented by this timeline (Kyiv time).</summary>
    public DateOnly Date { get; }

    /// <summary>Exactly 48 half-hour segments covering 00:00–24:00.</summary>
    public IReadOnlyList<TimelineSegmentViewModel> Segments { get; }

    /// <summary>Whether to render the vertical white current-time marker (Today only).</summary>
    public bool ShowCurrentTimeMarker { get; }

    /// <summary>Normalized horizontal position [0.0, 1.0] for the current-time marker.</summary>
    public double CurrentTimeFraction
    {
        get => _currentTimeFraction;
        private set => SetProperty(ref _currentTimeFraction, value);
    }

    private double _currentTimeFraction;

    internal static TimelineBarViewModel? Reconcile(
        TimelineBarViewModel? current, DaySchedule? day, string label, DateTime? now)
    {
        if (day is null)
        {
            return null;
        }

        bool showMarker = now.HasValue && DateOnly.FromDateTime(now.Value) == day.Date;
        if (current is null || current.Date != day.Date || current.ShowCurrentTimeMarker != showMarker)
        {
            return FromDaySchedule(day, label, now);
        }

        for (int i = 0; i < day.Slots.Count; i++)
        {
            if (current.Segments[i].State != day.Slots[i].State)
            {
                return FromDaySchedule(day, label, now);
            }
        }

        if (showMarker)
        {
            current.CurrentTimeFraction = now!.Value.TimeOfDay.TotalDays;
        }

        return current;
    }

    /// <summary>Indicates whether any segment in this timeline is currently hovered.</summary>
    public bool HasActiveHover
    {
        get => _hasActiveHover;
        private set => SetProperty(ref _hasActiveHover, value);
    }

    private TimelineBarViewModel(
        string title,
        DateOnly date,
        IReadOnlyList<TimelineSegmentViewModel> segments,
        bool showCurrentTimeMarker,
        double currentTimeFraction)
    {
        Title = title;
        Date = date;
        Segments = segments;
        ShowCurrentTimeMarker = showCurrentTimeMarker;
        CurrentTimeFraction = currentTimeFraction;
    }

    /// <summary>
    /// Constructs a 48-segment <see cref="TimelineBarViewModel"/> from a parsed <see cref="DaySchedule"/>.
    /// </summary>
    /// <param name="day">48-slot day schedule.</param>
    /// <param name="dayLabel">Localized day prefix (e.g. <see cref="UiStrings.FlyoutTodayLabel"/>).</param>
    /// <param name="currentKyivTime">Current Kyiv wall-clock time for Today's marker, or <c>null</c> for Tomorrow.</param>
    /// <returns>A fully populated <see cref="TimelineBarViewModel"/>.</returns>
    public static TimelineBarViewModel FromDaySchedule(
        DaySchedule day,
        string dayLabel,
        DateTime? currentKyivTime = null)
    {
        ArgumentNullException.ThrowIfNull(day);

        var culture = UiStrings.Culture ?? UkrainianCulture;
        string shortDate = day.Date.ToString("d MMM", culture);
        string title = string.IsNullOrWhiteSpace(dayLabel)
            ? shortDate
            : $"{dayLabel}, {shortDate}";

        var intervals = ScheduleCalculator.BuildDayIntervals(day);
        var segments = new TimelineSegmentViewModel[DaySchedule.SlotsPerDay];

        int intervalIdx = 0;
        DateTime dayStart = day.Date.ToDateTime(TimeOnly.MinValue);

        for (int i = 0; i < DaySchedule.SlotsPerDay; i++)
        {
            var slot = day.Slots[i];
            DateTime slotStart = dayStart.AddMinutes(i * 30);

            while (intervalIdx + 1 < intervals.Count && slotStart >= intervals[intervalIdx].EndKyiv)
            {
                intervalIdx++;
            }

            var interval = intervals[intervalIdx];
            string intervalRange = interval.FormatTimeRange();
            string slotRange = $"{slot.StartDisplay} – {slot.EndDisplay}";
            string stateLabel = GetSlotStateLabel(slot.State);
            string tooltip = UiStrings.Format(nameof(UiStrings.TimelineTooltipFormat), intervalRange, stateLabel);

            segments[i] = new TimelineSegmentViewModel(
                index: i,
                state: slot.State,
                intervalStartKyiv: interval.StartKyiv,
                intervalEndKyiv: interval.EndKyiv,
                intervalRangeText: intervalRange,
                slotRangeText: slotRange,
                stateLabel: stateLabel,
                tooltipText: tooltip);
        }

        bool showMarker = currentKyivTime.HasValue && DateOnly.FromDateTime(currentKyivTime.Value) == day.Date;
        double markerFraction = showMarker
            ? Math.Clamp(currentKyivTime!.Value.TimeOfDay.TotalMinutes / 1440.0, 0.0, 1.0)
            : 0.0;

        return new TimelineBarViewModel(
            title,
            day.Date,
            Array.AsReadOnly(segments),
            showMarker,
            markerFraction);
    }

    /// <summary>
    /// Highlights all contiguous segments belonging to the same interval as <paramref name="slotIndex"/>.
    /// </summary>
    /// <param name="slotIndex">Hovered half-hour slot index (0..47).</param>
    public void HighlightIntervalForSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= Segments.Count)
        {
            ClearHighlight();
            return;
        }

        var target = Segments[slotIndex];
        foreach (var segment in Segments)
        {
            segment.IsHighlighted =
                segment.IntervalStartKyiv == target.IntervalStartKyiv &&
                segment.IntervalEndKyiv == target.IntervalEndKyiv;
        }

        HasActiveHover = true;
    }

    /// <summary>
    /// Clears hover highlighting across all segments.
    /// </summary>
    public void ClearHighlight()
    {
        foreach (var segment in Segments)
        {
            segment.IsHighlighted = false;
        }

        HasActiveHover = false;
    }

    /// <summary>
    /// Maps a <see cref="SlotState"/> to its localized Ukrainian description for timeline hover tooltips.
    /// </summary>
    public static string GetSlotStateLabel(SlotState state) => state switch
    {
        SlotState.PowerOn => UiStrings.SlotStatusPowerOn,
        SlotState.Outage => UiStrings.SlotStatusOutage,
        SlotState.Possible => UiStrings.SlotStatusPossible,
        _ => UiStrings.SlotStatusUnknown
    };
}
