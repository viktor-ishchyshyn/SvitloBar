using System.Windows;
using System.Windows.Controls;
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

    private readonly System.Windows.Threading.Dispatcher _owner = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private Forms.NotifyIcon? _notifyIcon;
    private TrayContextMenuController? _menuController;
    private Drawing.Icon? _currentIcon;
    private PowerStatus? _renderedStatus;
    private bool? _renderedOffline;
    private bool _disposed;
    private readonly DispatcherCleanup _cleanup;

    public TrayIconHost()
    {
        _cleanup = new DispatcherCleanup(_owner, DisposeCore);
    }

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
        _owner.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_notifyIcon is not null)
        {
            return;
        }

        _menuController = CreateMenuController();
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
        _owner.VerifyAccess();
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

            try
            {
                _notifyIcon.Icon = nextIcon;
            }
            catch
            {
                nextIcon.Dispose();
                throw;
            }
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
    public void Dispose() => _cleanup.Dispose();

    private void DisposeCore()
    {
        _disposed = true;

        _menuController?.Dispose();
        _menuController = null;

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
        _menuController ??= CreateMenuController();
        return _menuController.EnsureMenu();
    }

    private TrayContextMenuController CreateMenuController() => new(
        onOpen: () => FlyoutRequested?.Invoke(this, EventArgs.Empty),
        onRefresh: () => RefreshRequested?.Invoke(this, EventArgs.Empty),
        onSettings: () => SettingsRequested?.Invoke(this, EventArgs.Empty),
        onExit: () => ExitRequested?.Invoke(this, EventArgs.Empty));

    private void OnNotifyIconMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Button == Forms.MouseButtons.Left)
        {
            _menuController?.CloseIfOpen();
            FlyoutRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            _menuController ??= CreateMenuController();
            _menuController.ShowAtCursor(GetAnchorBounds());
        }
    }
}
