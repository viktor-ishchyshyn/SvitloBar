using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SvitloBar.Core.Models;
using SvitloBar.UI.Converters;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI.Controls;

/// <summary>
/// Interactive 24-hour 48-segment timeline bar with current-time marker, 3-hour tick marks and
/// precisely positioned scale labels, contiguous interval hover highlighting/tooltips, and a slim 4px compact variant.
/// </summary>
public partial class TimelineBarControl : UserControl
{
    private const double TickWidth = 1.0;
    private const double TickHeight = 4.0;
    private const double LabelTopOffset = 5.0;
    private const double CompactTickHeight = 2.5;
    private const double CompactLabelTopOffset = 3.0;

    private static readonly int[] ScaleHours = [0, 3, 6, 9, 12, 15, 18, 21, 24];
    private static readonly SlotStateToBrushConverter CompactSlotBrushConverter = new();

    /// <summary>Identifies the <see cref="Timeline"/> dependency property.</summary>
    public static readonly DependencyProperty TimelineProperty = DependencyProperty.Register(
        nameof(Timeline),
        typeof(TimelineBarViewModel),
        typeof(TimelineBarControl),
        new PropertyMetadata(null, OnTimelineChanged));

    /// <summary>Identifies the <see cref="IsCompact"/> dependency property.</summary>
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(
        nameof(IsCompact),
        typeof(bool),
        typeof(TimelineBarControl),
        new PropertyMetadata(false));

    private readonly List<(int Hour, Rectangle Tick, TextBlock Label)> _scaleElements = [];
    private readonly List<(int Hour, Rectangle Tick, TextBlock Label)> _compactScaleElements = [];
    private Size _lastFullClipSize;
    private Size _lastCompactClipSize;

    /// <summary>Gets or sets the timeline ViewModel bound to this control.</summary>
    public TimelineBarViewModel? Timeline
    {
        get => (TimelineBarViewModel?)GetValue(TimelineProperty);
        set => SetValue(TimelineProperty, value);
    }

    /// <summary>Gets or sets whether this control renders as a 4px mini-timeline without labels or tooltips.</summary>
    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>Initializes a new <see cref="TimelineBarControl"/>.</summary>
    public TimelineBarControl()
    {
        InitializeComponent();
        InitializeHourScale(HourLabelsCanvas, _scaleElements, TickHeight, LabelTopOffset, fontSize: 10.0, opacity: 1.0);
        InitializeHourScale(CompactHourLabelsCanvas, _compactScaleElements, CompactTickHeight, CompactLabelTopOffset, fontSize: 8.5, opacity: 0.85);
        Loaded += OnControlLoaded;
    }

    /// <summary>
    /// Computes the horizontal left offset for a vertical 3-hour tick mark at <paramref name="hour"/> (0..24).
    /// </summary>
    internal static double ComputeTickLeft(int hour, double totalWidth, double tickWidth = TickWidth)
    {
        if (totalWidth <= 0)
        {
            return 0.0;
        }

        double maxLeft = Math.Max(0.0, totalWidth - tickWidth);
        return hour switch
        {
            <= 0 => 0.0,
            >= 24 => maxLeft,
            _ => Math.Clamp(((hour / 24.0) * totalWidth) - (tickWidth / 2.0), 0.0, maxLeft)
        };
    }

    /// <summary>
    /// Computes the horizontal left offset for a 3-hour scale label at <paramref name="hour"/> (0..24),
    /// strictly centered beneath its corresponding vertical tick mark (including <c>00</c> and <c>24</c>).
    /// </summary>
    internal static double ComputeLabelLeft(int hour, double totalWidth, double labelWidth, double tickWidth = TickWidth)
    {
        if (totalWidth <= 0)
        {
            return 0.0;
        }

        double tickCenter = ComputeTickLeft(hour, totalWidth, tickWidth) + (tickWidth / 2.0);
        return tickCenter - (labelWidth / 2.0);
    }

    /// <summary>
    /// Merges adjacent equal-state timeline segments into exact fractional slot runs
    /// so compact 4px bars render with mathematically proportional widths and zero sub-pixel aliasing gaps.
    /// </summary>
    internal static IReadOnlyList<(int StartSlot, int EndSlotExclusive, SlotState State)> BuildCompactSegmentRuns(
        IReadOnlyList<TimelineSegmentViewModel> segments)
    {
        if (segments.Count == 0)
        {
            return Array.Empty<(int, int, SlotState)>();
        }

        var runs = new List<(int StartSlot, int EndSlotExclusive, SlotState State)>();
        int start = 0;
        SlotState currentState = segments[0].State;

        for (int i = 1; i < segments.Count; i++)
        {
            if (segments[i].State != currentState)
            {
                runs.Add((start, i, currentState));
                start = i;
                currentState = segments[i].State;
            }
        }

        runs.Add((start, segments.Count, currentState));
        return runs;
    }

    /// <summary>
    /// Computes exact device-pixel-snapped X coordinates for the 30-minute dividers between
    /// <paramref name="totalSlots"/> equal segments so every divider renders crisply at 1 physical pixel
    /// without Moiré or uneven multi-slot gaps.
    /// </summary>
    internal static IReadOnlyList<double> ComputeCompactDividerPositions(
        double totalWidth,
        int totalSlots,
        double dpiScale)
    {
        if (totalWidth <= 0 || totalSlots <= 1)
        {
            return Array.Empty<double>();
        }

        double safeScale = dpiScale > 0 && double.IsFinite(dpiScale) ? dpiScale : 1.0;
        var positions = new double[totalSlots - 1];

        for (int slot = 1; slot < totalSlots; slot++)
        {
            double rawX = (slot / (double)totalSlots) * totalWidth;
            positions[slot - 1] = Math.Round(rawX * safeScale) / safeScale;
        }

        return positions;
    }

    private static void OnTimelineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TimelineBarControl control)
        {
            if (e.OldValue is TimelineBarViewModel previous)
            {
                PropertyChangedEventManager.RemoveHandler(previous, control.OnMarkerChanged,
                    nameof(TimelineBarViewModel.CurrentTimeFraction));
            }
            if (e.NewValue is TimelineBarViewModel current)
            {
                PropertyChangedEventManager.AddHandler(current, control.OnMarkerChanged,
                    nameof(TimelineBarViewModel.CurrentTimeFraction));
            }

            control.RenderCompactSegments();
            control.UpdateMarkerPosition();
            control.UpdateHourScalePositions();
        }
    }

    private void OnMarkerChanged(object? sender, PropertyChangedEventArgs e) => UpdateMarkerPosition();

    private void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        UpdateBarClip();
        RenderCompactSegments();
        UpdateMarkerPosition();
        UpdateHourScalePositions();
    }

    private static void InitializeHourScale(
        Canvas targetCanvas,
        List<(int Hour, Rectangle Tick, TextBlock Label)> elements,
        double tickHeight,
        double labelTopOffset,
        double fontSize,
        double opacity)
    {
        targetCanvas.Children.Clear();
        elements.Clear();

        foreach (int hour in ScaleHours)
        {
            var tick = new Rectangle
            {
                Width = TickWidth,
                Height = tickHeight,
                Opacity = opacity,
                SnapsToDevicePixels = true
            };
            tick.SetResourceReference(Shape.FillProperty, "TimelineTickBrush");
            Canvas.SetTop(tick, 0.0);

            var label = new TextBlock
            {
                Text = hour.ToString("00"),
                FontSize = fontSize,
                Opacity = opacity,
                SnapsToDevicePixels = true
            };
            label.SetResourceReference(TextBlock.FontFamilyProperty, "AppFontFamily");
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            Canvas.SetTop(label, labelTopOffset);

            targetCanvas.Children.Add(tick);
            targetCanvas.Children.Add(label);
            elements.Add((hour, tick, label));
        }
    }

    private void OnBarHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBarClip();
        UpdateMarkerPosition();
        UpdateHourScalePositions();
    }

    private void OnScaleCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHourScalePositions();
    }

    private void OnCompactScaleCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHourScalePositions();
    }

    private void OnCompactBarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CompactBarSurface.ActualWidth > 0 && CompactBarSurface.ActualHeight > 0)
        {
            var size = new Size(CompactBarSurface.ActualWidth, CompactBarSurface.ActualHeight);
            if (size != _lastCompactClipSize)
            {
                _lastCompactClipSize = size;
                var clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), radiusX: 2, radiusY: 2);
                clip.Freeze();
                CompactBarSurface.Clip = clip;
            }
        }

        RenderCompactSegments();
        UpdateMarkerPosition();
        UpdateHourScalePositions();
    }

    private void RenderCompactSegments()
    {
        if (!IsCompact || CompactSegmentsCanvas is null)
        {
            return;
        }

        CompactSegmentsCanvas.Children.Clear();

        double totalWidth = CompactBarSurface.ActualWidth;
        double totalHeight = CompactBarSurface.ActualHeight > 0 ? CompactBarSurface.ActualHeight : 4.0;
        if (totalWidth <= 0 || Timeline is null || Timeline.Segments.Count == 0)
        {
            return;
        }

        int totalSlots = Timeline.Segments.Count;
        var runs = BuildCompactSegmentRuns(Timeline.Segments);

        foreach (var (startSlot, endSlotExclusive, state) in runs)
        {
            double left = (startSlot / (double)totalSlots) * totalWidth;
            double right = (endSlotExclusive / (double)totalSlots) * totalWidth;
            // Extend internal right edge slightly so underlying fills never leave random layout-rounding seams.
            double width = Math.Max(0.5, (right - left) + (endSlotExclusive < totalSlots ? 0.25 : 0.0));

            var rect = new Rectangle
            {
                Width = width,
                Height = totalHeight,
                Fill = (Brush)CompactSlotBrushConverter.Convert(state, typeof(Brush), null, System.Globalization.CultureInfo.InvariantCulture),
                UseLayoutRounding = false,
                SnapsToDevicePixels = false
            };

            Canvas.SetLeft(rect, left);
            Canvas.SetTop(rect, 0.0);
            CompactSegmentsCanvas.Children.Add(rect);
        }

        // Overlay crisp 1px pixel-aligned dividers between all 48 half-hour slots.
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double safeScale = dpiScale > 0 && double.IsFinite(dpiScale) ? dpiScale : 1.0;
        double dividerWidth = 1.0 / safeScale;
        var dividerPositions = ComputeCompactDividerPositions(totalWidth, totalSlots, safeScale);

        foreach (double dividerX in dividerPositions)
        {
            var divider = new Rectangle
            {
                Width = dividerWidth,
                Height = totalHeight,
                UseLayoutRounding = false,
                SnapsToDevicePixels = false
            };
            divider.SetResourceReference(Shape.FillProperty, "CompactTimelineDividerBrush");

            Canvas.SetLeft(divider, dividerX);
            Canvas.SetTop(divider, 0.0);
            CompactSegmentsCanvas.Children.Add(divider);
        }
    }

    private void UpdateBarClip()
    {
        if (FullBarSurface.ActualWidth > 0 && FullBarSurface.ActualHeight > 0)
        {
            var size = new Size(FullBarSurface.ActualWidth, FullBarSurface.ActualHeight);
            if (size != _lastFullClipSize)
            {
                _lastFullClipSize = size;
                var clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), radiusX: 5, radiusY: 5);
                clip.Freeze();
                FullBarSurface.Clip = clip;
            }
        }
    }

    private void UpdateMarkerPosition()
    {
        if (Timeline is null || !Timeline.ShowCurrentTimeMarker)
        {
            return;
        }

        double fraction = Math.Clamp(Timeline.CurrentTimeFraction, 0.0, 1.0);

        double fullWidth = BarHostGrid.ActualWidth;
        if (fullWidth > 0)
        {
            double markerWidth = CurrentTimeMarker.Width;
            double x = (fraction * fullWidth) - (markerWidth / 2.0);
            Canvas.SetLeft(CurrentTimeMarker, Math.Clamp(x, 0.0, Math.Max(0.0, fullWidth - markerWidth)));
        }

        double compactWidth = CompactBarHost.ActualWidth;
        if (compactWidth > 0)
        {
            double compactMarkerWidth = CompactCurrentTimeMarker.Width;
            double x = (fraction * compactWidth) - (compactMarkerWidth / 2.0);
            Canvas.SetLeft(CompactCurrentTimeMarker, Math.Clamp(x, 0.0, Math.Max(0.0, compactWidth - compactMarkerWidth)));
        }
    }

    private void UpdateHourScalePositions()
    {
        double fullWidth = BarHostGrid.ActualWidth > 0 ? BarHostGrid.ActualWidth : HourLabelsCanvas.ActualWidth;
        PositionHourScale(fullWidth, _scaleElements);

        double compactWidth = CompactBarHost.ActualWidth > 0 ? CompactBarHost.ActualWidth : CompactHourLabelsCanvas.ActualWidth;
        PositionHourScale(compactWidth, _compactScaleElements);
    }

    private static void PositionHourScale(
        double width,
        List<(int Hour, Rectangle Tick, TextBlock Label)> elements)
    {
        if (width <= 0)
        {
            return;
        }

        foreach (var (hour, tick, label) in elements)
        {
            double tickX = ComputeTickLeft(hour, width, tick.Width);
            Canvas.SetLeft(tick, tickX);

            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double labelWidth = label.DesiredSize.Width;
            double labelX = ComputeLabelLeft(hour, width, labelWidth);
            Canvas.SetLeft(label, labelX);
        }
    }

    private void OnSegmentMouseEnter(object sender, MouseEventArgs e)
    {
        if (IsCompact || Timeline is null)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: TimelineSegmentViewModel segment })
        {
            Timeline.HighlightIntervalForSlot(segment.Index);
        }
    }

    private void OnSegmentsMouseLeave(object sender, MouseEventArgs e)
    {
        Timeline?.ClearHighlight();
    }
}
