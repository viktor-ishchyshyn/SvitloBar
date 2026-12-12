using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SvitloBar.Resources;

namespace SvitloBar.Hosts;

/// <summary>
/// Builds and manages the shared Windows 11 Fluent Dark context menu used by both
/// <see cref="TrayIconHost"/> and <see cref="TaskbarWidgetHost"/>.
/// Uses a dedicated lightweight top-level <see cref="TrayMenuWindow"/> at runtime for reliable
/// right-click focus handling on Windows 11 (eliminating cross-process <c>Mouse.Capture</c> collapse)
/// and raises <see cref="MenuOpened"/> / <see cref="MenuClosed"/> lifecycle notifications.
/// </summary>
internal sealed class TrayContextMenuController : IDisposable
{
    private const string GlyphOpen = "\uE945";      // LightningBolt
    private const string GlyphRefresh = "\uE72C";   // Refresh
    private const string GlyphSettings = "\uE713";  // Settings
    private const string GlyphExit = "\uE7E8";      // PowerButton

    private readonly Action _onOpen;
    private readonly Action _onRefresh;
    private readonly Action _onSettings;
    private readonly Action _onExit;

    private TrayMenuWindow? _activeMenuWindow;
    private ContextMenu? _legacyContextMenu;
    private bool _disposed;

    /// <summary>Raised immediately when the context menu opens.</summary>
    public event EventHandler? MenuOpened;

    /// <summary>Raised when the context menu closes (via click, outside click, Escape, or disposal).</summary>
    public event EventHandler? MenuClosed;

    public TrayContextMenuController(
        Action onOpen,
        Action onRefresh,
        Action onSettings,
        Action onExit)
    {
        ArgumentNullException.ThrowIfNull(onOpen);
        ArgumentNullException.ThrowIfNull(onRefresh);
        ArgumentNullException.ThrowIfNull(onSettings);
        ArgumentNullException.ThrowIfNull(onExit);

        _onOpen = onOpen;
        _onRefresh = onRefresh;
        _onSettings = onSettings;
        _onExit = onExit;
    }

    /// <summary>Indicates whether the context menu is currently open.</summary>
    public bool IsOpen => _activeMenuWindow is not null;

    /// <summary>
    /// Builds a WPF <see cref="ContextMenu"/> instance with the localized Fluent Dark items
    /// (retained for backwards compatibility with inspection/tests).
    /// </summary>
    public ContextMenu EnsureMenu()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _legacyContextMenu ??= BuildLegacyContextMenu();
    }

    /// <summary>
    /// Displays the Fluent Dark menu anchored cleanly near the current cursor position.
    /// </summary>
    public void ShowAtCursor(Rect anchor)
    {
        if (_disposed)
        {
            return;
        }

        CloseIfOpen();

        var menuWindow = new TrayMenuWindow(_onOpen, _onRefresh, _onSettings, _onExit);
        menuWindow.Closed += OnMenuWindowClosed;
        _activeMenuWindow = menuWindow;

        MenuOpened?.Invoke(this, EventArgs.Empty);
        menuWindow.ShowAtCursor(anchor);
    }

    /// <summary>
    /// Closes the menu immediately if it is currently visible.
    /// </summary>
    public void CloseIfOpen()
    {
        TrayMenuWindow? window = _activeMenuWindow;
        if (window is null)
        {
            return;
        }

        try
        {
            window.Close();
        }
        catch
        {
            OnMenuWindowClosed(window, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseIfOpen();

        if (_legacyContextMenu is not null)
        {
            _legacyContextMenu.IsOpen = false;
            _legacyContextMenu = null;
        }
    }

    private void OnMenuWindowClosed(object? sender, EventArgs e)
    {
        if (sender is TrayMenuWindow closedWindow)
        {
            closedWindow.Closed -= OnMenuWindowClosed;
        }

        if (_activeMenuWindow == sender)
        {
            _activeMenuWindow = null;
            MenuClosed?.Invoke(this, EventArgs.Empty);
        }
    }

    private ContextMenu BuildLegacyContextMenu()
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

        menu.Items.Add(CreateMenuItem(UiStrings.MenuOpen, GlyphOpen, iconFont, primaryBrush, itemStyle, FontWeights.SemiBold, _onOpen));
        menu.Items.Add(CreateMenuItem(UiStrings.MenuRefreshNow, GlyphRefresh, iconFont, secondaryBrush, itemStyle, FontWeights.Normal, _onRefresh));
        menu.Items.Add(CreateMenuItem(UiStrings.MenuSettings, GlyphSettings, iconFont, secondaryBrush, itemStyle, FontWeights.Normal, _onSettings));

        var separator = new Separator();
        if (separatorStyle is not null)
        {
            separator.Style = separatorStyle;
        }

        menu.Items.Add(separator);
        menu.Items.Add(CreateMenuItem(UiStrings.MenuExit, GlyphExit, iconFont, secondaryBrush, itemStyle, FontWeights.Normal, _onExit));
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

    private static object? TryFindAppResource(string key) =>
        Application.Current?.TryFindResource(key);
}
