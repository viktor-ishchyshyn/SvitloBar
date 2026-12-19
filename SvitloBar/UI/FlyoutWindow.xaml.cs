using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SvitloBar.Hosts.Win32;
using SvitloBar.UI.Theming;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI;

/// <summary>
/// Borderless Windows 11 Acrylic flyout anchored in the bottom-right corner above the taskbar,
/// supporting Pin mode, hover-to-open/hover-to-dismiss in taskbar widget mode, auto-close on focus loss
/// with click debounce, clean animation clock teardown on hide, and DPI-aware layout.
/// </summary>
public partial class FlyoutWindow : Window
{
    private const double TaskbarMargin = 12.0;
    private static readonly TimeSpan DeactivateToggleDebounce = TimeSpan.FromMilliseconds(260);
    private static readonly TimeSpan HostClickDeactivateWindow = TimeSpan.FromMilliseconds(1000);
    private static readonly TimeSpan HoverToClickPromoteWindow = TimeSpan.FromMilliseconds(550);
    private static readonly TimeSpan HoverCloseDelay = TimeSpan.FromMilliseconds(380);

    private readonly FlyoutViewModel _viewModel;
    private readonly DispatcherTimer _hoverCloseTimer;

    private Func<bool>? _isCursorOverHost;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private DateTime _hoverOpenedUtc = DateTime.MinValue;
    private Rect? _lastAnchorBounds;
    private IntPtr _hwnd;
    private bool _openedByHover;
    private bool _deactivatedWhileCursorOverHost;
    private bool _isFadingOut;
    private bool _allowClose;

    /// <summary>
    /// Raised whenever the flyout transitions from visible to hidden (used to trigger idle memory trimming).
    /// </summary>
    public event EventHandler? FlyoutHidden;

    /// <summary>
    /// Initializes a new <see cref="FlyoutWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public FlyoutWindow(FlyoutViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _hoverCloseTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher)
        {
            Interval = HoverCloseDelay
        };
        _hoverCloseTimer.Tick += OnHoverCloseTimerTick;

        SizeChanged += OnFlyoutSizeChanged;
        PreviewKeyDown += OnFlyoutPreviewKeyDown;
        MouseEnter += OnFlyoutMouseEnter;
        MouseLeave += OnFlyoutMouseLeave;
    }

    // Allocate the hidden HWND and realize the templates without showing or activating the window.
    internal void PrepareHidden()
    {
        if (IsVisible)
        {
            return;
        }

        _ = new WindowInteropHelper(this).EnsureHandle();
        var root = (FrameworkElement)Content;
        root.Measure(new Size(Width, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();
    }

    /// <summary>
    /// Toggles flyout visibility while protecting against immediate deactivate-then-reopen flicker
    /// and promoting a freshly hover-opened flyout to click-active mode instead of slamming it shut.
    /// </summary>
    public void ToggleVisibility(Rect? anchorBounds = null, Func<bool>? isCursorOverHost = null)
    {
        _hoverCloseTimer.Stop();

        if (IsVisible && !_isFadingOut)
        {
            if (_openedByHover && (DateTime.UtcNow - _hoverOpenedUtc) < HoverToClickPromoteWindow)
            {
                // User hovered on the way to clicking the widget — promote to activated click mode instead of closing.
                _openedByHover = false;
                _isCursorOverHost = isCursorOverHost;
                Activate();
                return;
            }

            HideFlyout();
            return;
        }

        if (_deactivatedWhileCursorOverHost)
        {
            _deactivatedWhileCursorOverHost = false;
            if ((DateTime.UtcNow - _lastDeactivatedUtc) < HostClickDeactivateWindow)
            {
                return;
            }
        }
        else if ((DateTime.UtcNow - _lastDeactivatedUtc) < DeactivateToggleDebounce)
        {
            return;
        }

        ShowFlyout(anchorBounds, isCursorOverHost);
    }

    /// <summary>
    /// Positions, displays, and activates the flyout with a subtle Windows 11 entrance animation.
    /// </summary>
    public void ShowFlyout(Rect? anchorBounds = null, Func<bool>? isCursorOverHost = null)
    {
        CancelFadeOutAndHoverTimer();

        _openedByHover = false;
        _deactivatedWhileCursorOverHost = false;
        _isCursorOverHost = isCursorOverHost;
        _lastAnchorBounds = anchorBounds;

        ShowActivated = true;
        PositionAboveTaskbar();
        Show();
        UpdateLayout();
        PositionAboveTaskbar();
        Activate();
        PlayEntranceAnimation();
    }

    /// <summary>
    /// Opens the flyout in non-intrusive hover mode anchored above the taskbar widget without stealing focus.
    /// Stays open while the cursor remains over either the taskbar widget or the flyout, and smoothly
    /// dismisses ~380 ms after the cursor leaves both zones unless pinned.
    /// </summary>
    public void ShowFromHover(Rect? anchorBounds, Func<bool>? isCursorOverHost)
    {
        _isCursorOverHost = isCursorOverHost;
        _hoverCloseTimer.Stop();

        if (IsVisible)
        {
            if (_isFadingOut)
            {
                CancelFadeOutAndHoverTimer();
                ClearAnimationClocks();
            }

            return;
        }

        _openedByHover = true;
        _deactivatedWhileCursorOverHost = false;
        _hoverOpenedUtc = DateTime.UtcNow;
        _lastAnchorBounds = anchorBounds;

        ShowActivated = false;
        PositionAboveTaskbar();
        Show();
        UpdateLayout();
        PositionAboveTaskbar();
        PlayEntranceAnimation();
    }

    /// <summary>
    /// Called immediately when the pointer enters the taskbar widget, cancelling any pending
    /// hover-close grace timer or in-flight fade-out animation with zero flicker.
    /// </summary>
    public void NotifyHostHoverEnter()
    {
        _hoverCloseTimer.Stop();

        if (_isFadingOut)
        {
            _isFadingOut = false;
            ClearAnimationClocks();
        }
    }

    /// <summary>
    /// Called when the pointer leaves the taskbar widget so a hover-opened unpinned flyout
    /// begins its ~380 ms grace period before checking whether the pointer moved into the flyout.
    /// </summary>
    public void NotifyHostHoverLeave()
    {
        if (!IsVisible || !_openedByHover || _viewModel.IsPinned)
        {
            return;
        }

        RestartHoverCloseTimer();
    }

    /// <summary>
    /// Hides the flyout without destroying the reusable window instance, releasing active animation clocks.
    /// </summary>
    public void HideFlyout()
    {
        CancelFadeOutAndHoverTimer();
        _openedByHover = false;

        ClearAnimationClocks();

        if (IsVisible)
        {
            Hide();
            FlyoutHidden?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Permanently closes the window during application shutdown.
    /// </summary>
    public void ForceClose()
    {
        _allowClose = true;
        CancelFadeOutAndHoverTimer();
        ClearAnimationClocks();
        Close();
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;

        bool acrylicApplied = DwmWindowHelper.TryApplyAcrylicBackdrop(this, isDarkTheme: !ThemeManager.IsLightTheme);
        if (acrylicApplied)
        {
            // Native DWM DWMWCP_ROUND clips the window cleanly to 8px with its native 1px border;
            // keeping the root tint edge-to-edge eliminates corner mismatch artifacts at all DPIs.
            RootSurface.CornerRadius = new CornerRadius(0);
            RootSurface.BorderThickness = new Thickness(0);
        }
        else
        {
            RootSurface.SetResourceReference(Border.BackgroundProperty, "FlyoutFallbackSurfaceBrush");
            RootSurface.CornerRadius = new CornerRadius(8);
            RootSurface.BorderThickness = new Thickness(1);
        }
    }

    /// <inheritdoc />
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        if (!_viewModel.IsPinned && IsVisible)
        {
            _lastDeactivatedUtc = DateTime.UtcNow;
            _deactivatedWhileCursorOverHost = _isCursorOverHost?.Invoke() ?? false;
            HideFlyout();
        }
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HideFlyout();
            return;
        }

        base.OnClosing(e);
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        CancelFadeOutAndHoverTimer();
        ClearAnimationClocks();

        _hoverCloseTimer.Tick -= OnHoverCloseTimerTick;
        SizeChanged -= OnFlyoutSizeChanged;
        PreviewKeyDown -= OnFlyoutPreviewKeyDown;
        MouseEnter -= OnFlyoutMouseEnter;
        MouseLeave -= OnFlyoutMouseLeave;
        DataContext = null;

        base.OnClosed(e);
    }

    private void OnFlyoutSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            PositionAboveTaskbar();
        }
    }

    private void OnFlyoutPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_viewModel.IsPinned)
        {
            e.Handled = true;
            HideFlyout();
        }
    }

    private void OnFlyoutMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverCloseTimer.Stop();

        if (_isFadingOut)
        {
            _isFadingOut = false;
            ClearAnimationClocks();
        }
    }

    private void OnFlyoutMouseLeave(object sender, MouseEventArgs e)
    {
        if (_openedByHover && !_viewModel.IsPinned && IsVisible)
        {
            RestartHoverCloseTimer();
        }
    }

    private void RestartHoverCloseTimer()
    {
        _hoverCloseTimer.Stop();
        _hoverCloseTimer.Start();
    }

    private void OnHoverCloseTimerTick(object? sender, EventArgs e)
    {
        _hoverCloseTimer.Stop();

        if (!IsVisible || !_openedByHover || _viewModel.IsPinned)
        {
            return;
        }

        if (IsCursorInsideFlyout() || (_isCursorOverHost?.Invoke() ?? false))
        {
            return;
        }

        PlayHoverFadeOutAndHide();
    }

    private bool IsCursorInsideFlyout() =>
        _hwnd != IntPtr.Zero && TaskbarInterop.IsCursorInsideWindow(_hwnd);

    private void PlayHoverFadeOutAndHide()
    {
        if (_isFadingOut || !IsVisible)
        {
            return;
        }

        _isFadingOut = true;

        var fadeOut = new DoubleAnimation
        {
            From = ContentHost.Opacity,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(110),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };

        fadeOut.Completed += (_, _) =>
        {
            if (!_isFadingOut)
            {
                return;
            }

            if (_viewModel.IsPinned || IsCursorInsideFlyout() || (_isCursorOverHost?.Invoke() ?? false))
            {
                _isFadingOut = false;
                ClearAnimationClocks();
                return;
            }

            HideFlyout();
        };

        ContentHost.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void CancelFadeOutAndHoverTimer()
    {
        _hoverCloseTimer.Stop();
        _isFadingOut = false;
    }

    private void ClearAnimationClocks()
    {
        EntranceTransform.BeginAnimation(TranslateTransform.YProperty, null);
        ContentHost.BeginAnimation(OpacityProperty, null);
        EntranceTransform.Y = 0.0;
        ContentHost.Opacity = 1.0;
    }

    private void PositionAboveTaskbar()
    {
        Rect workArea = GetActiveWorkAreaInDips();
        MaxHeight = Math.Max(300.0, workArea.Height - (TaskbarMargin * 2));

        double windowWidth = ActualWidth > 0 ? ActualWidth : Width;
        double windowHeight = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        double maxLeft = Math.Max(workArea.Left + TaskbarMargin, workArea.Right - windowWidth - TaskbarMargin);
        double targetLeft = maxLeft;

        // When anchored to a real taskbar widget rect (with non-zero height), center horizontally above it
        // while staying cleanly clamped inside the monitor work area.
        if (_lastAnchorBounds is { Width: > 0, Height: > 0 } anchor)
        {
            double centeredLeft = anchor.Left + (anchor.Width / 2.0) - (windowWidth / 2.0);
            targetLeft = Math.Clamp(centeredLeft, workArea.Left + TaskbarMargin, maxLeft);
        }

        double targetTop = workArea.Bottom - windowHeight - TaskbarMargin;

        Left = Math.Max(workArea.Left + TaskbarMargin, targetLeft);
        Top = Math.Max(workArea.Top + TaskbarMargin, targetTop);
    }

    private Rect GetActiveWorkAreaInDips()
    {
        try
        {
            var screen = TaskbarInterop.ScreenFromAnchor(_lastAnchorBounds);
            var pixelWorkArea = screen.WorkingArea;

            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is not null)
            {
                Matrix transform = source.CompositionTarget.TransformFromDevice;
                Point topLeft = transform.Transform(new Point(pixelWorkArea.Left, pixelWorkArea.Top));
                Point bottomRight = transform.Transform(new Point(pixelWorkArea.Right, pixelWorkArea.Bottom));
                return new Rect(topLeft, bottomRight);
            }
        }
        catch
        {
            // Fall back to primary monitor WPF SystemParameters.WorkArea.
        }

        return SystemParameters.WorkArea;
    }

    private void PlayEntranceAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var slide = new DoubleAnimation
        {
            From = 10.0,
            To = 0.0,
            Duration = TimeSpan.FromMilliseconds(150),
            EasingFunction = ease
        };

        var fade = new DoubleAnimation
        {
            From = 0.0,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(130),
            EasingFunction = ease
        };

        EntranceTransform.BeginAnimation(TranslateTransform.YProperty, slide);
        ContentHost.BeginAnimation(OpacityProperty, fade);
    }
}
