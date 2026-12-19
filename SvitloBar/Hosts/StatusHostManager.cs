using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using SvitloBar.Core.Models;

namespace SvitloBar.Hosts;

/// <summary>
/// Manages the active <see cref="IStatusHost"/> implementation (<see cref="TrayIconHost"/> or
/// <see cref="TaskbarWidgetHost"/>), supporting live switching without restarting the application,
/// clean disposal of the previous host, and automatic fallback to <see cref="TrayIconHost"/> if
/// Win32 taskbar initialization fails.
/// </summary>
public sealed class StatusHostManager : IHoverStatusHost
{
    private readonly Func<StatusHostMode, IStatusHost> _hostFactory;

    private IStatusHost? _activeHost;
    private TaskbarWidgetHost? _pendingWidget;
    private HostStatusPresentation? _lastPresentation;
    private StatusHostMode _activeMode = StatusHostMode.TrayIcon;
    private bool _usedFallback;
    private bool _disposed;
    private readonly DispatcherCleanup _cleanup;
    private readonly Dispatcher _owner = Dispatcher.CurrentDispatcher;
    private bool _hoverEnabled;
    private int _widgetFailures;
    private const int FailureLimit = 3;

    public void SetHoverEnabled(bool enabled)
    {
        _owner.VerifyAccess();
        _hoverEnabled = enabled;
        if (_pendingWidget is not null)
        {
            _pendingWidget.HoverEnabled = enabled;
        }

        if (_activeHost is TaskbarWidgetHost widget)
        {
            widget.HoverEnabled = enabled;
        }
    }

    internal void RequestWidgetResync()
    {
        if (_disposed)
        {
            return;
        }

        // A failed widget no longer has a shell listener. Retry on resume while retaining the tray.
        if (_usedFallback && _pendingWidget is null)
        {
            SwitchMode(StatusHostMode.TaskbarWidget);
            return;
        }

        (_pendingWidget ?? _activeHost as TaskbarWidgetHost)?.RequestResync();
    }

    /// <summary>Currently active taskbar host mode (may differ from requested mode if fallback occurred).</summary>
    public StatusHostMode ActiveMode => _activeMode;

    /// <summary>Currently active underlying host instance, or <c>null</c> before initialization or after disposal.</summary>
    public IStatusHost? ActiveHost => _activeHost;

    /// <summary>Indicates whether the last switch to <see cref="StatusHostMode.TaskbarWidget"/> fell back to <see cref="TrayIconHost"/>.</summary>
    public bool UsedFallback => _usedFallback;

    /// <inheritdoc />
    public event EventHandler? FlyoutRequested;

    /// <inheritdoc />
    public event EventHandler? FlyoutHoverEntered;

    /// <inheritdoc />
    public event EventHandler? FlyoutHoverOpenRequested;

    /// <inheritdoc />
    public event EventHandler? FlyoutHoverLeaveRequested;

    /// <inheritdoc />
    public event EventHandler? FlyoutDismissRequested;

    /// <inheritdoc />
    public event EventHandler? RefreshRequested;

    /// <inheritdoc />
    public event EventHandler? SettingsRequested;

    /// <inheritdoc />
    public event EventHandler? ExitRequested;

    /// <summary>
    /// Initializes a new <see cref="StatusHostManager"/> using the default Stage 1 / Stage 2 host implementations.
    /// </summary>
    public StatusHostManager()
        : this(CreateDefaultHost)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="StatusHostManager"/> with a custom host factory (for unit testing).
    /// </summary>
    public StatusHostManager(Func<StatusHostMode, IStatusHost> hostFactory)
    {
        ArgumentNullException.ThrowIfNull(hostFactory);
        _hostFactory = hostFactory;
        _cleanup = new DispatcherCleanup(_owner, DisposeCore);
    }

    /// <inheritdoc />
    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_activeHost is null)
        {
            SwitchMode(_activeMode);
        }
    }

    /// <summary>
    /// Switches the active host to <paramref name="requestedMode"/> live without restarting the application.
    /// Disposes the previous host cleanly and falls back to <see cref="StatusHostMode.TrayIcon"/> if
    /// <see cref="StatusHostMode.TaskbarWidget"/> fails to initialize.
    /// </summary>
    /// <param name="requestedMode">Desired taskbar presentation mode.</param>
    /// <returns>The actual active <see cref="StatusHostMode"/> after switching (or fallback).</returns>
    public StatusHostMode SwitchMode(StatusHostMode requestedMode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _owner.VerifyAccess();
        if (!Enum.IsDefined(requestedMode))
        {
            requestedMode = StatusHostMode.TrayIcon;
        }

        if (_pendingWidget is not null)
        {
            if (requestedMode == StatusHostMode.TaskbarWidget)
            {
                _pendingWidget.RequestResync();
                return _activeMode;
            }

            CancelPendingWidget();
        }

        if (_activeHost is not null && _activeMode == requestedMode)
        {
            _usedFallback = false;
            return _activeMode;
        }

        try
        {
            Activate(requestedMode, fallback: false);
        }
        catch (Exception ex) when (requestedMode == StatusHostMode.TaskbarWidget)
        {
            Trace.TraceWarning("Widget activation failed: {0}", ex);
            FallbackToTray();
        }

        return _activeMode;
    }

    private void Activate(StatusHostMode mode, bool fallback)
    {
        var candidate = _hostFactory(mode);
        try
        {
            if (candidate is TaskbarWidgetHost widget)
            {
                widget.HoverEnabled = _hoverEnabled;
                if (_lastPresentation is not null)
                {
                    widget.QueuePresentation(_lastPresentation);
                }
            }

            candidate.Initialize();
            if (candidate is TaskbarWidgetHost { IsReady: false } waiting)
            {
                // Retain the usable tray until the first real render, including at sign-in.
                FallbackToTray();
                _pendingWidget = waiting;
                _widgetFailures = 0;
                waiting.SyncCompleted += OnWidgetSyncCompleted;
                return;
            }

            if (candidate is not TaskbarWidgetHost && _lastPresentation is not null)
            {
                candidate.UpdateStatus(_lastPresentation);
            }

            HookHostEvents(candidate);
        }
        catch
        {
            UnhookHostEvents(candidate);
            SafeDispose(candidate);
            throw;
        }

        CommitHost(candidate, mode, fallback);
    }

    private void CommitHost(IStatusHost candidate, StatusHostMode mode, bool fallback)
    {
        var previous = _activeHost;
        UnhookHostEvents(previous);
        _activeHost = candidate;
        _activeMode = mode;
        _usedFallback = fallback;
        _widgetFailures = 0;
        SafeDispose(previous);
    }

    private void FallbackToTray()
    {
        if (_activeHost is not null && _activeMode == StatusHostMode.TrayIcon)
        {
            _usedFallback = true;
            return;
        }

        Activate(StatusHostMode.TrayIcon, fallback: true);
    }

    private void CancelPendingWidget()
    {
        if (_pendingWidget is not { } pending)
        {
            return;
        }

        _pendingWidget = null;
        pending.SyncCompleted -= OnWidgetSyncCompleted;
        SafeDispose(pending);
    }

    private void OnWidgetSyncCompleted(object? sender, WidgetSyncResult result)
    {
        if (_disposed || result == WidgetSyncResult.Deferred)
        {
            return;
        }

        if (_pendingWidget is { } pending && ReferenceEquals(sender, pending))
        {
            if (result == WidgetSyncResult.Success)
            {
                _pendingWidget = null;
                pending.SyncCompleted -= OnWidgetSyncCompleted;
                HookHostEvents(pending);
                CommitHost(pending, StatusHostMode.TaskbarWidget, fallback: false);
            }
            else if (++_widgetFailures >= FailureLimit)
            {
                CancelPendingWidget();
            }

            return;
        }

        if (!ReferenceEquals(sender, _activeHost) || _activeMode != StatusHostMode.TaskbarWidget)
        {
            return;
        }

        _widgetFailures = result == WidgetSyncResult.Success ? 0 : _widgetFailures + 1;
        if (_widgetFailures >= FailureLimit)
        {
            try
            {
                FallbackToTray();
            }
            catch (Exception ex)
            {
                Trace.TraceError("Tray fallback failed, retaining current host: {0}", ex);
            }
        }
    }

    /// <inheritdoc />
    public void UpdateStatus(HostStatusPresentation presentation) => TryUpdateStatus(presentation);

    /// <inheritdoc />
    public bool TryUpdateStatus(HostStatusPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _owner.VerifyAccess();
        if (_activeHost is null)
        {
            Initialize();
        }

        // Retain the latest request for a deferred render or a subsequent tray fallback.
        _lastPresentation = presentation;
        _pendingWidget?.QueuePresentation(presentation);
        var host = _activeHost!;
        try
        {
            if (!host.TryUpdateStatus(presentation))
            {
                return false;
            }
        }
        catch when (_activeMode == StatusHostMode.TaskbarWidget)
        {
            OnWidgetSyncCompleted(host, WidgetSyncResult.Failed);
            if (ReferenceEquals(host, _activeHost))
            {
                throw;
            }

            // Activate has already replayed this presentation on the replacement tray.
            return true;
        }

        if (_activeMode == StatusHostMode.TaskbarWidget)
        {
            _widgetFailures = 0;
        }

        return true;
    }

    /// <inheritdoc />
    public Rect GetAnchorBounds()
    {
        if (_activeHost is not null)
        {
            return _activeHost.GetAnchorBounds();
        }

        var workArea = SystemParameters.WorkArea;
        return new Rect(Math.Max(workArea.Left, workArea.Right - 32), workArea.Bottom, 32, 0);
    }

    /// <inheritdoc />
    public bool IsCursorOverHost() =>
        _activeHost is IHoverStatusHost hoverHost && hoverHost.IsCursorOverHost();

    /// <inheritdoc />
    public void Dispose() => _cleanup.Dispose();

    private void DisposeCore()
    {
        _disposed = true;
        CancelPendingWidget();
        UnhookHostEvents(_activeHost);
        SafeDispose(_activeHost);
        _activeHost = null;
    }

    private static IStatusHost CreateDefaultHost(StatusHostMode mode) => mode switch
    {
        StatusHostMode.TaskbarWidget => new TaskbarWidgetHost(),
        _ => new TrayIconHost()
    };

    private void HookHostEvents(IStatusHost host)
    {
        if (host is TaskbarWidgetHost widget)
        {
            widget.SyncCompleted += OnWidgetSyncCompleted;
        }

        host.FlyoutRequested += OnHostFlyoutRequested;
        host.RefreshRequested += OnHostRefreshRequested;
        host.SettingsRequested += OnHostSettingsRequested;
        host.ExitRequested += OnHostExitRequested;

        if (host is IHoverStatusHost hoverHost)
        {
            hoverHost.FlyoutHoverEntered += OnHostFlyoutHoverEntered;
            hoverHost.FlyoutHoverOpenRequested += OnHostFlyoutHoverOpenRequested;
            hoverHost.FlyoutHoverLeaveRequested += OnHostFlyoutHoverLeaveRequested;
            hoverHost.FlyoutDismissRequested += OnHostFlyoutDismissRequested;
        }
    }

    private void UnhookHostEvents(IStatusHost? host)
    {
        if (host is null)
        {
            return;
        }

        if (host is TaskbarWidgetHost widget)
        {
            widget.SyncCompleted -= OnWidgetSyncCompleted;
        }

        host.FlyoutRequested -= OnHostFlyoutRequested;
        host.RefreshRequested -= OnHostRefreshRequested;
        host.SettingsRequested -= OnHostSettingsRequested;
        host.ExitRequested -= OnHostExitRequested;

        if (host is IHoverStatusHost hoverHost)
        {
            hoverHost.FlyoutHoverEntered -= OnHostFlyoutHoverEntered;
            hoverHost.FlyoutHoverOpenRequested -= OnHostFlyoutHoverOpenRequested;
            hoverHost.FlyoutHoverLeaveRequested -= OnHostFlyoutHoverLeaveRequested;
            hoverHost.FlyoutDismissRequested -= OnHostFlyoutDismissRequested;
        }
    }

    private void OnHostFlyoutRequested(object? sender, EventArgs e) =>
        FlyoutRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostFlyoutHoverEntered(object? sender, EventArgs e) =>
        FlyoutHoverEntered?.Invoke(this, EventArgs.Empty);

    private void OnHostFlyoutHoverOpenRequested(object? sender, EventArgs e) =>
        FlyoutHoverOpenRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostFlyoutHoverLeaveRequested(object? sender, EventArgs e) =>
        FlyoutHoverLeaveRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostFlyoutDismissRequested(object? sender, EventArgs e) =>
        FlyoutDismissRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostRefreshRequested(object? sender, EventArgs e) =>
        RefreshRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostSettingsRequested(object? sender, EventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void OnHostExitRequested(object? sender, EventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);

    private static void SafeDispose(IDisposable? disposable)
    {
        if (disposable is null)
        {
            return;
        }

        try
        {
            disposable.Dispose();
        }
        catch (Exception ex)
        {
            Trace.TraceError("Host cleanup failed: {0}", ex);
        }
    }
}
