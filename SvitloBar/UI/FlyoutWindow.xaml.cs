using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SvitloBar.Hosts.Win32;
using SvitloBar.UI.ViewModels;
using Forms = System.Windows.Forms;

namespace SvitloBar.UI;

/// <summary>
/// Borderless Windows 11 Acrylic flyout anchored in the bottom-right corner above the taskbar,
/// supporting Pin mode, auto-close on focus loss with tray-click debounce, and DPI-aware layout.
/// </summary>
public partial class FlyoutWindow : Window
{
    private const double TaskbarMargin = 12.0;
    private static readonly TimeSpan DeactivateToggleDebounce = TimeSpan.FromMilliseconds(260);

    private readonly FlyoutViewModel _viewModel;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _allowClose;

    /// <summary>
    /// Initializes a new <see cref="FlyoutWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public FlyoutWindow(FlyoutViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        SizeChanged += OnFlyoutSizeChanged;
        PreviewKeyDown += OnFlyoutPreviewKeyDown;
    }

    /// <summary>
    /// Toggles flyout visibility while protecting against immediate deactivate-then-reopen flicker
    /// when the user clicks the system tray icon to dismiss an unpinned flyout.
    /// </summary>
    public void ToggleVisibility()
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }

        if ((DateTime.UtcNow - _lastDeactivatedUtc) < DeactivateToggleDebounce)
        {
            return;
        }

        ShowFlyout();
    }

    /// <summary>
    /// Positions, displays, and activates the flyout with a subtle Windows 11 entrance animation.
    /// </summary>
    public void ShowFlyout()
    {
        PositionAboveTaskbar();
        Show();
        UpdateLayout();
        PositionAboveTaskbar();
        Activate();
        PlayEntranceAnimation();
    }

    /// <summary>
    /// Hides the flyout without destroying the reusable window instance.
    /// </summary>
    public void HideFlyout()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    /// <summary>
    /// Permanently closes the window during application shutdown.
    /// </summary>
    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        bool acrylicApplied = DwmWindowHelper.TryApplyAcrylicBackdrop(this);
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

    private void PositionAboveTaskbar()
    {
        Rect workArea = GetActiveWorkAreaInDips();
        MaxHeight = Math.Max(300.0, workArea.Height - (TaskbarMargin * 2));

        double windowWidth = ActualWidth > 0 ? ActualWidth : Width;
        double windowHeight = ActualHeight > 0 ? ActualHeight : DesiredSize.Height;

        double targetLeft = workArea.Right - windowWidth - TaskbarMargin;
        double targetTop = workArea.Bottom - windowHeight - TaskbarMargin;

        Left = Math.Max(workArea.Left + TaskbarMargin, targetLeft);
        Top = Math.Max(workArea.Top + TaskbarMargin, targetTop);
    }

    private Rect GetActiveWorkAreaInDips()
    {
        try
        {
            var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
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
