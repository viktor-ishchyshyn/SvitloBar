using SvitloBar.Core.Models;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// Presentation model for one of the 48 half-hour segments inside a 24-hour timeline bar.
/// </summary>
public sealed class TimelineSegmentViewModel : ObservableObject
{
    private bool _isHighlighted;

    /// <summary>Zero-based half-hour slot index (0 through 47).</summary>
    public int Index { get; }

    /// <summary>Normalized power availability state for this segment.</summary>
    public SlotState State { get; }

    /// <summary>Start of the contiguous same-state interval containing this segment (Kyiv time).</summary>
    public DateTime IntervalStartKyiv { get; }

    /// <summary>End of the contiguous same-state interval containing this segment (Kyiv time).</summary>
    public DateTime IntervalEndKyiv { get; }

    /// <summary>Formatted contiguous interval range (e.g. <c>19:00 – 21:00</c>).</summary>
    public string IntervalRangeText { get; }

    /// <summary>Formatted single half-hour slot range (e.g. <c>19:30 – 20:00</c>).</summary>
    public string SlotRangeText { get; }

    /// <summary>Localized Ukrainian state description (e.g. <c>Планове відключення</c>).</summary>
    public string StateLabel { get; }

    /// <summary>Complete hover tooltip string (e.g. <c>19:00 – 21:00 · Планове відключення</c>).</summary>
    public string TooltipText { get; }

    /// <summary>Whether this segment is the first half-hour slot of the day (00:00–00:30).</summary>
    public bool IsFirstSegment => Index == 0;

    /// <summary>Whether this segment is the last half-hour slot of the day (23:30–24:00).</summary>
    public bool IsLastSegment => Index == DaySchedule.SlotsPerDay - 1;

    /// <summary>
    /// Indicates whether this segment (and its contiguous interval) is currently highlighted by mouse hover.
    /// </summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetProperty(ref _isHighlighted, value);
    }

    /// <summary>
    /// Initializes a new <see cref="TimelineSegmentViewModel"/>.
    /// </summary>
    public TimelineSegmentViewModel(
        int index,
        SlotState state,
        DateTime intervalStartKyiv,
        DateTime intervalEndKyiv,
        string intervalRangeText,
        string slotRangeText,
        string stateLabel,
        string tooltipText)
    {
        Index = index;
        State = state;
        IntervalStartKyiv = intervalStartKyiv;
        IntervalEndKyiv = intervalEndKyiv;
        IntervalRangeText = intervalRangeText;
        SlotRangeText = slotRangeText;
        StateLabel = stateLabel;
        TooltipText = tooltipText;
    }
}
