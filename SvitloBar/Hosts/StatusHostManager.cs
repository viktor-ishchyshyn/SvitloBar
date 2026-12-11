using System.Windows;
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
    private HostStatusPresentation? _lastPresentation;
    private StatusHostMode _activeMode = StatusHostMode.TrayIcon;
    private bool _usedFallback;
    private bool _disposed;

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

        if (!Enum.IsDefined(requestedMode))
        {
            requestedMode = StatusHostMode.TrayIcon;
        }

        if (_activeHost is not null && _activeMode == requestedMode && !_usedFallback)
        {
            return _activeMode;
        }

        IStatusHost? nextHost = null;
        StatusHostMode resolvedMode = requestedMode;
        bool fallback = false;

        try
        {
            nextHost = _hostFactory(requestedMode);
            nextHost.Initialize();
        }
        catch when (requestedMode != StatusHostMode.TrayIcon)
        {
            SafeDispose(nextHost);
            nextHost = null;
            fallback = true;
            resolvedMode = StatusHostMode.TrayIcon;

            // If we are already running TrayIconHost, keep it alive instead of needlessly recreating it.
            if (_activeHost is not null && _activeMode == StatusHostMode.TrayIcon)
            {
                _usedFallback = true;
                return _activeMode;
            }

            nextHost = _hostFactory(StatusHostMode.TrayIcon);
            nextHost.Initialize();
        }

        IStatusHost? previousHost = _activeHost;
        UnhookHostEvents(previousHost);

        _activeHost = nextHost;
        _activeMode = resolvedMode;
        _usedFallback = fallback;
        HookHostEvents(_activeHost);

        if (_lastPresentation is not null)
        {
            _activeHost.UpdateStatus(_lastPresentation);
        }

        SafeDispose(previousHost);
        return _activeMode;
    }

    /// <inheritdoc />
    public void UpdateStatus(HostStatusPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ObjectDisposedException.ThrowIf(_disposed, this);

        _lastPresentation = presentation;

        if (_activeHost is null)
        {
            Initialize();
        }

        _activeHost?.UpdateStatus(presentation);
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
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
        catch
        {
            // Never let disposal failure of an old or failed host disrupt host switching.
        }
    }
}
