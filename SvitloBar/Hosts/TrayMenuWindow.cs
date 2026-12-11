using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using SvitloBar.Hosts.Win32;
using SvitloBar.Resources;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SvitloBar.Hosts;

/// <summary>
/// Lightweight, borderless Windows 11 Fluent Dark top-level popup menu window used by
/// <see cref="TrayContextMenuController"/>. Unlike WPF's <see cref="ContextMenu"/> (which relies on
/// fragile cross-process <c>Mouse.Capture</c> and collapses immediately when opened from a
/// <c>Shell_TrayWnd</c> child widget), this real top-level <see cref="Window"/> stays reliably open
/// across right-click focus transitions, dismisses cleanly on outside click or Escape, and frees
/// all WPF visuals immediately upon closing.
/// </summary>
internal sealed class TrayMenuWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const uint WmNull = 0x0000;
    private const double ShadowMargin = 10.0;
    private const double ScreenEdgeMargin = 8.0;
    private const double CursorVerticalGap = 6.0;

    private static readonly TimeSpan OpenDeactivateGuard = TimeSpan.FromMilliseconds(180);

    private const string GlyphOpen = "\uE945";      // LightningBolt
    private const string GlyphRefresh = "\uE72C";   // Refresh
    private const string GlyphSettings = "\uE713";  // Settings
    private const string GlyphExit = "\uE7E8";      // PowerButton

    private readonly Action _onOpen;
    private readonly Action _onRefresh;
    private readonly Action _onSettings;
    private readonly Action _onExit;

    private IntPtr _hwnd;
    private DateTime _openedUtc = DateTime.MinValue;
    private bool _reassertedForeground;
    private bool _closing;

    public TrayMenuWindow(
        Action onOpen,
        Action onRefresh,
        Action onSettings,
        Action onExit)
    {
        _onOpen = onOpen;
        _onRefresh = onRefresh;
        _onSettings = onSettings;
        _onExit = onExit;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        Content = BuildVisualTree();
        PreviewKeyDown += OnMenuPreviewKeyDown;
    }

    public void ShowAtCursor()
    {
        _openedUtc = DateTime.UtcNow;
        _reassertedForeground = false;

        Left = -20000;
        Top = -20000;
        Show();
        UpdateLayout();
        PositionNearCursor();

        Activate();
        if (_hwnd != IntPtr.Zero)
        {
            _ = SetForegroundWindow(_hwnd);
            _ = PostMessage(_hwnd, WmNull, IntPtr.Zero, IntPtr.Zero);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd != IntPtr.Zero)
        {
            long exStyle = GetWindowLongPtrCompat(_hwnd, GwlExStyle).ToInt64();
            long updated = (exStyle & ~WsExAppWindow) | WsExToolWindow;
            _ = SetWindowLongPtrCompat(_hwnd, GwlExStyle, new IntPtr(updated));
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        if (_closing)
        {
            return;
        }

        // Guard against a transient WM_ACTIVATE(WA_INACTIVE) focus bounce from Shell_TrayWnd
        // right after WM_RBUTTONUP finishes on the taskbar widget.
        if (!_reassertedForeground && (DateTime.UtcNow - _openedUtc) < OpenDeactivateGuard)
        {
            _reassertedForeground = true;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (!_closing && IsVisible)
                {
                    Activate();
                    if (_hwnd != IntPtr.Zero)
                    {
                        _ = SetForegroundWindow(_hwnd);
                    }
                }
            });
            return;
        }

        CloseSafely();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        PreviewKeyDown -= OnMenuPreviewKeyDown;
        base.OnClosed(e);
    }

    private UIElement BuildVisualTree()
    {
        var appFont = TryFindAppResource("AppFontFamily") as FontFamily
            ?? new FontFamily("Segoe UI Variable Text, Segoe UI");
        var iconFont = TryFindAppResource("IconFontFamily") as FontFamily
            ?? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        var primaryBrush = TryFindAppResource("PrimaryTextBrush") as Brush
            ?? new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5));
        var secondaryBrush = TryFindAppResource("SecondaryTextBrush") as Brush
            ?? new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
        var menuSurfaceBrush = TryFindAppResource("MenuSurfaceBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0xF5, 0x24, 0x24, 0x24));
        var menuBorderBrush = TryFindAppResource("MenuBorderBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        var menuSeparatorBrush = TryFindAppResource("MenuSeparatorBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        var itemHoverBrush = TryFindAppResource("MenuItemHoverBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        var itemPressedBrush = TryFindAppResource("MenuItemPressedBrush") as Brush
            ?? new SolidColorBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF));
        var itemStyle = CreateMenuItemButtonStyle(itemHoverBrush, itemPressedBrush);

        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical
        };

        stack.Children.Add(CreateMenuButton(
            UiStrings.MenuOpen,
            GlyphOpen,
            appFont,
            iconFont,
            primaryBrush,
            primaryBrush,
            FontWeights.SemiBold,
            itemStyle,
            _onOpen));

        stack.Children.Add(CreateMenuButton(
            UiStrings.MenuRefreshNow,
            GlyphRefresh,
            appFont,
            iconFont,
            secondaryBrush,
            primaryBrush,
            FontWeights.Normal,
            itemStyle,
            _onRefresh));

        stack.Children.Add(CreateMenuButton(
            UiStrings.MenuSettings,
            GlyphSettings,
            appFont,
            iconFont,
            secondaryBrush,
            primaryBrush,
            FontWeights.Normal,
            itemStyle,
            _onSettings));

        stack.Children.Add(new Border
        {
            Height = 1,
            Margin = new Thickness(8, 4, 8, 4),
            Background = menuSeparatorBrush
        });

        stack.Children.Add(CreateMenuButton(
            UiStrings.MenuExit,
            GlyphExit,
            appFont,
            iconFont,
            secondaryBrush,
            primaryBrush,
            FontWeights.Normal,
            itemStyle,
            _onExit));

        var surface = new Border
        {
            Margin = new Thickness(ShadowMargin),
            MinWidth = 196,
            Padding = new Thickness(5),
            CornerRadius = new CornerRadius(8),
            Background = menuSurfaceBrush,
            BorderBrush = menuBorderBrush,
            BorderThickness = new Thickness(1),
            Child = stack,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 14,
                ShadowDepth = 4,
                Opacity = 0.28
            }
        };

        return surface;
    }

    private Button CreateMenuButton(
        string text,
        string glyph,
        FontFamily appFont,
        FontFamily iconFont,
        Brush iconBrush,
        Brush textBrush,
        FontWeight fontWeight,
        Style itemStyle,
        Action onClick)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var iconText = new TextBlock
        {
            Text = glyph,
            FontFamily = iconFont,
            FontSize = 13,
            Foreground = iconBrush,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Grid.SetColumn(iconText, 0);

        var labelText = new TextBlock
        {
            Text = text,
            FontFamily = appFont,
            FontSize = 13,
            FontWeight = fontWeight,
            Foreground = textBrush,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(labelText, 1);

        row.Children.Add(iconText);
        row.Children.Add(labelText);

        var button = new Button
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(10, 7, 14, 7),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Focusable = true,
            Style = itemStyle
        };

        button.Click += (_, _) =>
        {
            CloseSafely();
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, onClick);
        };

        return button;
    }

    private static Style CreateMenuItemButtonStyle(Brush hoverBrush, Brush pressedBrush)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));

        var template = new ControlTemplate(typeof(Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "MenuItemBd");
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        presenterFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
        borderFactory.AppendChild(presenterFactory);
        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBrush, "MenuItemBd"));
        template.Triggers.Add(hoverTrigger);

        var pressedTrigger = new Trigger { Property = Button.IsPressedProperty, Value = true };
        pressedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, pressedBrush, "MenuItemBd"));
        template.Triggers.Add(pressedTrigger);

        style.Setters.Add(new Setter(TemplateProperty, template));
        return style;
    }

    private void PositionNearCursor()
    {
        if (!TaskbarInterop.TryGetCursorPos(out int cursorPxX, out int cursorPxY))
        {
            var fallback = SystemParameters.WorkArea;
            Left = Math.Max(fallback.Left, fallback.Right - ActualWidth - ScreenEdgeMargin);
            Top = Math.Max(fallback.Top, fallback.Bottom - ActualHeight - ScreenEdgeMargin);
            return;
        }

        Point cursorDips;
        Rect screenBoundsDips;

        var screen = Forms.Screen.FromPoint(new Drawing.Point(cursorPxX, cursorPxY));
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
            cursorDips = fromDevice.Transform(new Point(cursorPxX, cursorPxY));
            Point topLeft = fromDevice.Transform(new Point(screen.Bounds.Left, screen.Bounds.Top));
            Point bottomRight = fromDevice.Transform(new Point(screen.Bounds.Right, screen.Bounds.Bottom));
            screenBoundsDips = new Rect(topLeft, bottomRight);
        }
        else
        {
            cursorDips = new Point(cursorPxX, cursorPxY);
            screenBoundsDips = new Rect(screen.Bounds.Left, screen.Bounds.Top, screen.Bounds.Width, screen.Bounds.Height);
        }

        double visualWidth = Math.Max(0.0, ActualWidth - (ShadowMargin * 2.0));
        double visualHeight = Math.Max(0.0, ActualHeight - (ShadowMargin * 2.0));

        // Open upward above the cursor when clicking near the taskbar; open downward if near the top edge.
        double visualTop = cursorDips.Y - visualHeight - CursorVerticalGap;
        if (visualTop < screenBoundsDips.Top + ScreenEdgeMargin)
        {
            visualTop = cursorDips.Y + CursorVerticalGap;
        }

        double maxVisualTop = Math.Max(screenBoundsDips.Top + ScreenEdgeMargin, screenBoundsDips.Bottom - visualHeight - ScreenEdgeMargin);
        visualTop = Math.Clamp(visualTop, screenBoundsDips.Top + ScreenEdgeMargin, maxVisualTop);

        double maxVisualLeft = Math.Max(screenBoundsDips.Left + ScreenEdgeMargin, screenBoundsDips.Right - visualWidth - ScreenEdgeMargin);
        double visualLeft = Math.Clamp(cursorDips.X - (visualWidth * 0.25), screenBoundsDips.Left + ScreenEdgeMargin, maxVisualLeft);

        Left = visualLeft - ShadowMargin;
        Top = visualTop - ShadowMargin;
    }

    private void OnMenuPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseSafely();
        }
    }

    private void CloseSafely()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            Close();
        }
        catch
        {
            // Ignore close races if window is already tearing down.
        }
    }

    private static object? TryFindAppResource(string key) =>
        Application.Current?.TryFindResource(key);

    private static IntPtr GetWindowLongPtrCompat(IntPtr hwnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, nIndex) : new IntPtr(GetWindowLong32(hwnd, nIndex));

    private static IntPtr SetWindowLongPtrCompat(IntPtr hwnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hwnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
