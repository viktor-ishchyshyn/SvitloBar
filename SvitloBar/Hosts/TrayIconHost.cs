using System.Windows;
using SvitloBar.Core.Models;
using SvitloBar.Resources;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SvitloBar.Hosts;

/// <summary>
/// Stage 1 taskbar integration host powered by Windows system tray (<see cref="Forms.NotifyIcon"/>)
/// with dynamic status icons, rich hover tooltips, and localized Ukrainian context menu.
/// </summary>
public sealed class TrayIconHost : IStatusHost
{
    /// <summary>
    /// Maximum tooltip text length accepted by Windows <see cref="Forms.NotifyIcon.Text"/>.
    /// </summary>
    public const int MaxTooltipLength = 127;

    private Forms.NotifyIcon? _notifyIcon;
    private Forms.ContextMenuStrip? _contextMenu;
    private Drawing.Font? _boldMenuFont;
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

        _contextMenu = BuildContextMenu();
        _currentIcon = TrayIconRenderer.CreateIcon(PowerStatus.Unknown, isOffline: false);
        _renderedStatus = PowerStatus.Unknown;
        _renderedOffline = false;

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = TruncateTooltip(UiStrings.TooltipLoading),
            ContextMenuStrip = _contextMenu,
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

        if (_notifyIcon is not null)
        {
            _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
            _notifyIcon.Visible = false;
            _notifyIcon.Icon = null;
            _notifyIcon.ContextMenuStrip = null;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _currentIcon?.Dispose();
        _currentIcon = null;

        _contextMenu?.Dispose();
        _contextMenu = null;

        _boldMenuFont?.Dispose();
        _boldMenuFont = null;
    }

    private Forms.ContextMenuStrip BuildContextMenu()
    {
        var menu = new Forms.ContextMenuStrip();

        var openItem = new Forms.ToolStripMenuItem(UiStrings.MenuOpen);
        _boldMenuFont = new Drawing.Font(openItem.Font, Drawing.FontStyle.Bold);
        openItem.Font = _boldMenuFont;
        openItem.Click += (_, _) => FlyoutRequested?.Invoke(this, EventArgs.Empty);

        var refreshItem = new Forms.ToolStripMenuItem(UiStrings.MenuRefreshNow);
        refreshItem.Click += (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty);

        var settingsItem = new Forms.ToolStripMenuItem(UiStrings.MenuSettings);
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new Forms.ToolStripMenuItem(UiStrings.MenuExit);
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(openItem);
        menu.Items.Add(refreshItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        return menu;
    }

    private void OnNotifyIconMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            FlyoutRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
