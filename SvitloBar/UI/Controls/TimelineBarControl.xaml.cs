using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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

    private static readonly int[] ScaleHours = [0, 3, 6, 9, 12, 15, 18, 21, 24];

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
        InitializeHourScale();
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
    /// Computes the horizontal left offset for a 3-hour scale label at <paramref name="hour"/> (0..24):
    /// <c>00</c> left-aligned at 0%, <c>24</c> right-aligned at 100%, and <c>03</c>–<c>21</c> strictly centered
    /// at <c>hour / 24.0 * totalWidth</c>.
    /// </summary>
    internal static double ComputeLabelLeft(int hour, double totalWidth, double labelWidth)
    {
        if (totalWidth <= 0)
        {
            return 0.0;
        }

        double maxLeft = Math.Max(0.0, totalWidth - labelWidth);
        return hour switch
        {
            <= 0 => 0.0,
            >= 24 => maxLeft,
            _ => Math.Clamp(((hour / 24.0) * totalWidth) - (labelWidth / 2.0), 0.0, maxLeft)
        };
    }

    private static void OnTimelineChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TimelineBarControl control)
        {
            control.UpdateMarkerPosition();
            control.UpdateHourScalePositions();
        }
    }

    private void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        UpdateBarClip();
        UpdateMarkerPosition();
        UpdateHourScalePositions();
    }

    private void InitializeHourScale()
    {
        HourLabelsCanvas.Children.Clear();
        _scaleElements.Clear();

        foreach (int hour in ScaleHours)
        {
            var tick = new Rectangle
            {
                Width = TickWidth,
                Height = TickHeight,
                SnapsToDevicePixels = true
            };
            tick.SetResourceReference(Shape.FillProperty, "TimelineTickBrush");
            Canvas.SetTop(tick, 0.0);

            var label = new TextBlock
            {
                Text = hour.ToString("00"),
                FontSize = 10,
                SnapsToDevicePixels = true
            };
            label.SetResourceReference(TextBlock.FontFamilyProperty, "AppFontFamily");
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            Canvas.SetTop(label, LabelTopOffset);

            HourLabelsCanvas.Children.Add(tick);
            HourLabelsCanvas.Children.Add(label);
            _scaleElements.Add((hour, tick, label));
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

        UpdateMarkerPosition();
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
        double width = BarHostGrid.ActualWidth > 0 ? BarHostGrid.ActualWidth : HourLabelsCanvas.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        foreach (var (hour, tick, label) in _scaleElements)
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
