using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SvitloBar.Core.Models;
using SvitloBar.Resources;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SvitloBar.Hosts;

/// <summary>
/// Stage 1 taskbar integration host powered by Windows system tray (<see cref="Forms.NotifyIcon"/>)
/// with dynamic status icons, rich hover tooltips, and a Windows 11 Fluent Dark WPF context menu.
/// </summary>
public sealed class TrayIconHost : IStatusHost
{
    /// <summary>
    /// Maximum tooltip text length accepted by Windows <see cref="Forms.NotifyIcon.Text"/>.
    /// </summary>
    public const int MaxTooltipLength = 127;

    private const int WmActivate = 0x0006;
    private const int WaInactive = 0;

    private const string GlyphOpen = "\uE945";      // LightningBolt
    private const string GlyphRefresh = "\uE72C";   // Refresh
    private const string GlyphSettings = "\uE713";  // Settings
    private const string GlyphExit = "\uE7E8";      // PowerButton

    private Forms.NotifyIcon? _notifyIcon;
    private ContextMenu? _contextMenu;
    private HwndSource? _activePopupSource;
    private Drawing.Icon? _currentIcon;
    private PowerStatus? _renderedStatus;
    private bool? _renderedOffline;
    private bool _disposed;

    /// <inheritdoc />
    public event EventHandler? FlyoutRequested;

    /// <inheritdoc />
    public event EventHandler? RefreshRequested;

    /// <inheritdoc />
    public event EventHandler? SettingsRequested;

    /// <inheritdoc />
    public event EventHandler? ExitRequested;

    /// <inheritdoc />
    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_notifyIcon is not null)
        {
            return;
        }

        _contextMenu = BuildWpfContextMenu();
        _currentIcon = TrayIconRenderer.CreateIcon(PowerStatus.Unknown, isOffline: false);
        _renderedStatus = PowerStatus.Unknown;
        _renderedOffline = false;

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = TruncateTooltip(UiStrings.TooltipLoading),
            Visible = true
        };

        _notifyIcon.MouseUp += OnNotifyIconMouseUp;
    }

    /// <inheritdoc />
    public void UpdateStatus(HostStatusPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_notifyIcon is null)
        {
            Initialize();
        }

        if (_notifyIcon is null)
        {
            return;
        }

        if (_renderedStatus != presentation.Status || _renderedOffline != presentation.IsOffline)
        {
            var nextIcon = TrayIconRenderer.CreateIcon(presentation.Status, presentation.IsOffline);
            var previousIcon = _currentIcon;

            _notifyIcon.Icon = nextIcon;
            _currentIcon = nextIcon;
            _renderedStatus = presentation.Status;
            _renderedOffline = presentation.IsOffline;

            previousIcon?.Dispose();
        }

        _notifyIcon.Text = TruncateTooltip(presentation.TooltipText);
    }

    /// <inheritdoc />
    public Rect GetAnchorBounds()
    {
        var workArea = SystemParameters.WorkArea;
        const double anchorSize = 32;
        return new Rect(
            Math.Max(workArea.Left, workArea.Right - anchorSize),
            workArea.Bottom,
            anchorSize,
            0);
    }

    /// <summary>
    /// Truncates tooltip text safely within Windows' 127-character <see cref="Forms.NotifyIcon.Text"/> limit.
    /// </summary>
    /// <param name="text">Raw tooltip text.</param>
    /// <returns>Safe tooltip string with length &lt;= 127.</returns>
    public static string TruncateTooltip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return UiStrings.AppName;
        }

        var normalized = text.Trim();
        if (normalized.Length <= MaxTooltipLength)
        {
            return normalized;
        }

        return string.Concat(normalized.AsSpan(0, MaxTooltipLength - 1).TrimEnd(), "…");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        DetachPopupHook();

        if (_contextMenu is not null)
        {
            _contextMenu.Opened -= OnContextMenuOpened;
            _contextMenu.Closed -= OnContextMenuClosed;
            _contextMenu.IsOpen = false;
            _contextMenu = null;
        }

        if (_notifyIcon is not null)
        {
            _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
            _notifyIcon.Visible = false;
            _notifyIcon.Icon = null;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _currentIcon?.Dispose();
        _currentIcon = null;
    }

    internal ContextMenu BuildWpfContextMenu()
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false
        };

        if (TryFindAppResource("FluentContextMenuStyle") is Style menuStyle)
        {
            menu.Style = menuStyle;
        }

        var itemStyle = TryFindAppResource("FluentMenuItemStyle") as Style;
        var separatorStyle = TryFindAppResource("FluentMenuSeparatorStyle") as Style;
        var iconFont = TryFindAppResource("IconFontFamily") as FontFamily
            ?? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        var primaryBrush = TryFindAppResource("PrimaryTextBrush") as Brush ?? Brushes.White;
        var secondaryBrush = TryFindAppResource("SecondaryTextBrush") as Brush ?? Brushes.LightGray;

        var openItem = CreateMenuItem(
            UiStrings.MenuOpen,
            GlyphOpen,
            iconFont,
            primaryBrush,
            itemStyle,
            FontWeights.SemiBold,
            () => FlyoutRequested?.Invoke(this, EventArgs.Empty));

        var refreshItem = CreateMenuItem(
            UiStrings.MenuRefreshNow,
            GlyphRefresh,
            iconFont,
            secondaryBrush,
            itemStyle,
            FontWeights.Normal,
            () => RefreshRequested?.Invoke(this, EventArgs.Empty));

        var settingsItem = CreateMenuItem(
            UiStrings.MenuSettings,
            GlyphSettings,
            iconFont,
            secondaryBrush,
            itemStyle,
            FontWeights.Normal,
            () => SettingsRequested?.Invoke(this, EventArgs.Empty));

        var separator = new Separator();
        if (separatorStyle is not null)
        {
            separator.Style = separatorStyle;
        }

        var exitItem = CreateMenuItem(
            UiStrings.MenuExit,
            GlyphExit,
            iconFont,
            secondaryBrush,
            itemStyle,
            FontWeights.Normal,
            () => ExitRequested?.Invoke(this, EventArgs.Empty));

        menu.Items.Add(openItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(separator);
        menu.Items.Add(exitItem);

        menu.Opened += OnContextMenuOpened;
        menu.Closed += OnContextMenuClosed;

        return menu;
    }

    private static MenuItem CreateMenuItem(
        string header,
        string glyph,
        FontFamily iconFont,
        Brush iconBrush,
        Style? itemStyle,
        FontWeight fontWeight,
        Action onClick)
    {
        var icon = new TextBlock
        {
            Text = glyph,
            FontFamily = iconFont,
            FontSize = 13,
            Foreground = iconBrush,
            VerticalAlignment = VerticalAlignment.Center
        };

        var item = new MenuItem
        {
            Header = header,
            Icon = icon,
            FontWeight = fontWeight
        };

        if (itemStyle is not null)
        {
            item.Style = itemStyle;
        }

        item.Click += (_, _) => onClick();
        return item;
    }

    private void OnNotifyIconMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Button == Forms.MouseButtons.Left)
        {
            if (_contextMenu is { IsOpen: true })
            {
                _contextMenu.IsOpen = false;
            }

            FlyoutRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            ShowWpfContextMenu();
        }
    }

    private void ShowWpfContextMenu()
    {
        _contextMenu ??= BuildWpfContextMenu();

        if (_contextMenu.IsOpen)
        {
            _contextMenu.IsOpen = false;
        }

        _contextMenu.Placement = PlacementMode.MousePoint;
        _contextMenu.IsOpen = true;
    }

    private void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (_contextMenu is null)
        {
            return;
        }

        DetachPopupHook();

        if (PresentationSource.FromVisual(_contextMenu) is HwndSource popupSource &&
            popupSource.Handle != IntPtr.Zero)
        {
            // Bring the popup's Win32 HWND to the foreground so outside clicks trigger WM_ACTIVATE(WA_INACTIVE) cleanly.
            _ = SetForegroundWindow(popupSource.Handle);
            _activePopupSource = popupSource;
            _activePopupSource.AddHook(OnPopupWndProc);
        }

        _ = _contextMenu.Focus();
        Keyboard.Focus(_contextMenu);
    }

    private void OnContextMenuClosed(object sender, RoutedEventArgs e)
    {
        DetachPopupHook();
    }

    private IntPtr OnPopupWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmActivate && (wParam.ToInt64() & 0xFFFF) == WaInactive)
        {
            if (_contextMenu is { IsOpen: true })
            {
                _contextMenu.IsOpen = false;
            }
        }

        return IntPtr.Zero;
    }

    private void DetachPopupHook()
    {
        if (_activePopupSource is not null)
        {
            _activePopupSource.RemoveHook(OnPopupWndProc);
            _activePopupSource = null;
        }
    }

    private static object? TryFindAppResource(string key) =>
        Application.Current?.TryFindResource(key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
