using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using SvitloBar.Core.Models;
using SvitloBar.Hosts.Win32;
using SvitloBar.Resources;

namespace SvitloBar.Hosts;

internal enum WidgetSyncResult
{
    Success,
    Deferred,
    Failed
}

/// <summary>
/// Experimental Stage 2 Windows 11 taskbar integration host powered by a pure native Win32 child layered window
/// (<c>WS_CHILD | WS_CLIPSIBLINGS</c>, <c>WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW</c>) attached directly
/// to <c>Shell_TrayWnd</c> and painted on-demand via <c>UpdateLayeredWindow</c>.
/// Driven by narrowly process-scoped <c>SetWinEventHook</c> hooks and shell broadcasts (no 500ms polling loop),
/// with hover-to-open flyout support, sibling taskbar widget collision avoidance, light/dark taskbar theme sync,
/// and automatic <c>explorer.exe</c> restart recovery.
/// </summary>
public sealed class TaskbarWidgetHost : IHoverStatusHost
{
    private const double GapFromNeighborsDips = 5.0;
    private static readonly TimeSpan ShellEventDebounce = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan HoverOpenDelay = TimeSpan.FromMilliseconds(170);
    private static readonly TimeSpan RightShiftRecheckDelay = TimeSpan.FromMilliseconds(950);
    private static readonly TimeSpan HiddenNeighborGracePeriod = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan LateWidgetDiscoveryInterval = TimeSpan.FromSeconds(15);

    private readonly Dispatcher _dispatcher;
    private readonly int _taskbarCreatedMessage;
    private readonly TaskbarInterop.WinEventProc _winEventCallback; // Rooted while hooks are active.
    private readonly TaskbarPlacementStabilizer _placementStabilizer = new();
    private readonly Dictionary<IntPtr, (PixelRect LastRect, DateTime HiddenSinceUtc)> _trackedRightNeighbors = [];
    private readonly List<IntPtr> _winEventHooks = [];
    private readonly HashSet<uint> _hookedProcessIds = [];

    private NativeTaskbarWidgetWindow? _widgetWindow;
    private HwndSource? _broadcastSource;
    private TrayContextMenuController? _menuController;
    private DispatcherTimer? _resyncDebounceTimer;
    private DispatcherTimer? _hoverOpenTimer;
    private DispatcherTimer? _rightShiftRecheckTimer;
    private DispatcherTimer? _lateWidgetDiscoveryTimer;

    private HostStatusPresentation? _lastPresentation;
    private IntPtr _trackedTaskbarHwnd;
    private IntPtr _trackedTrayNotifyHwnd;
    private IntPtr _trackedRebarHwnd;
    private uint _trackedExplorerPid;
    private PixelRect _lastScreenBoundsPx;
    private double _lastDpiScale = 1.0;
    private bool _suppressHoverUntilLeave;
    private bool _isContextMenuOpen;
    private bool _isSyncing;
    private bool _redrawRequested;
    private bool _disposed;
    private readonly DispatcherCleanup _cleanup;
    private bool _hoverEnabled;
    private (string Text, double Scale, int Width)? _measurement;
    private readonly Func<IntPtr, TaskbarShellSnapshot?> _captureShell;
    internal event EventHandler<WidgetSyncResult>? SyncCompleted;
    internal bool IsReady { get; private set; }
    internal IntPtr BroadcastHandle => _broadcastSource?.Handle ?? IntPtr.Zero;

    internal void QueuePresentation(HostStatusPresentation presentation) => _lastPresentation = presentation;

    internal bool HoverEnabled
    {
        get => _hoverEnabled;
        set
        {
            _hoverEnabled = value;
            if (!value)
            {
                _hoverOpenTimer?.Stop();
            }
        }
    }

    internal void RequestResync()
    {
        // The compositor can lose a layered surface on resume even when its bounds are unchanged.
        _redrawRequested = true;
        ScheduleDebouncedResync();
    }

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
    /// Initializes a new <see cref="TaskbarWidgetHost"/> bound to the current WPF UI dispatcher.
    /// </summary>
    public TaskbarWidgetHost()
        : this(Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher)
    {
    }

    internal TaskbarWidgetHost(Dispatcher dispatcher, Func<IntPtr, TaskbarShellSnapshot?>? captureShell = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
        _captureShell = captureShell ?? TaskbarInterop.TryCaptureShellSnapshot;
        _taskbarCreatedMessage = TaskbarInterop.RegisterTaskbarCreatedMessage();
        _winEventCallback = OnWinEventReceived;
        _cleanup = new DispatcherCleanup(_dispatcher, DisposeCore);
    }

    /// <inheritdoc />
    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _dispatcher.VerifyAccess();
        if (_widgetWindow is not null)
        {
            return;
        }

        try
        {
            _menuController = new TrayContextMenuController(
                onOpen: () => FlyoutRequested?.Invoke(this, EventArgs.Empty),
                onRefresh: () => RefreshRequested?.Invoke(this, EventArgs.Empty),
                onSettings: () => SettingsRequested?.Invoke(this, EventArgs.Empty),
                onExit: () => ExitRequested?.Invoke(this, EventArgs.Empty));
            _menuController.MenuOpened += OnContextMenuOpened;
            _menuController.MenuClosed += OnContextMenuClosed;

            CreateBroadcastListener();

            _widgetWindow = new NativeTaskbarWidgetWindow();
            _widgetWindow.HoverEntered += OnWidgetHoverEntered;
            _widgetWindow.HoverLeft += OnWidgetHoverLeft;
            _widgetWindow.LeftClicked += OnWidgetLeftClicked;
            _widgetWindow.RightClicked += OnWidgetRightClicked;

            // Keep the listener and discovery timer alive even if Explorer is still starting.
            if (TryResync() == WidgetSyncResult.Failed)
            {
                throw new InvalidOperationException("Initial native Win32 taskbar widget render failed.");
            }

            _resyncDebounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = ShellEventDebounce
            };
            _resyncDebounceTimer.Tick += OnResyncDebounceTick;

            _hoverOpenTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
            {
                Interval = HoverOpenDelay
            };
            _hoverOpenTimer.Tick += OnHoverOpenTimerTick;

            _rightShiftRecheckTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = RightShiftRecheckDelay
            };
            _rightShiftRecheckTimer.Tick += OnRightShiftRecheckTick;

            // Very low-frequency idle fallback purely to discover newly launched third-party taskbar widgets
            // whose PID was not known at startup; triggers zero redraws when geometry is unchanged.
            _lateWidgetDiscoveryTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, _dispatcher)
            {
                Interval = LateWidgetDiscoveryInterval
            };
            _lateWidgetDiscoveryTimer.Tick += OnLateWidgetDiscoveryTick;
            _lateWidgetDiscoveryTimer.Start();

            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }
        catch
        {
            CleanupInternal();
            throw;
        }
    }

    /// <inheritdoc />
    public void UpdateStatus(HostStatusPresentation presentation) => TryUpdateStatus(presentation);

    /// <inheritdoc />
    public bool TryUpdateStatus(HostStatusPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ObjectDisposedException.ThrowIf(_disposed, this);
        _dispatcher.VerifyAccess();
        QueuePresentation(presentation);
        if (_widgetWindow is null)
        {
            Initialize();
            return IsReady;
        }

        return TryResync() switch
        {
            WidgetSyncResult.Success => true,
            WidgetSyncResult.Deferred => false,
            _ => throw new InvalidOperationException("Widget render failed.")
        };
    }

    private WidgetSyncResult TryResync()
    {
        if (_disposed || _widgetWindow is not { } widget)
        {
            return WidgetSyncResult.Deferred;
        }

        if (_isSyncing)
        {
            ScheduleDebouncedResync();
            return WidgetSyncResult.Deferred;
        }

        _isSyncing = true;
        try
        {
            var shell = _captureShell(widget.Handle);
            if (shell is null || shell.TaskbarRect.IsEmpty)
            {
                return WidgetSyncResult.Deferred;
            }

            try
            {
                if (AttachAndSyncWithShell(shell, widget))
                {
                    IsReady = true;
                    return WidgetSyncResult.Success;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceWarning("Widget synchronization failed: {0}", ex);
            }

            // Explorer can disappear between capturing the HWND and using it.
            var current = _captureShell(widget.Handle);
            return current is null || current.TaskbarHandle != shell.TaskbarHandle ||
                current.TaskbarProcessId != shell.TaskbarProcessId || current.TaskbarRect != shell.TaskbarRect ||
                TaskbarInterop.IsDesktopTemporarilyUnavailable()
                ? WidgetSyncResult.Deferred
                : WidgetSyncResult.Failed;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Cannot inspect the taskbar: {0}", ex);
            return WidgetSyncResult.Deferred;
        }
        finally
        {
            _isSyncing = false;
        }
    }

    /// <inheritdoc />
    public Rect GetAnchorBounds()
    {
        double dpiScale = _lastDpiScale > 0 ? _lastDpiScale : 1.0;

        if (_widgetWindow is not null && _widgetWindow.TryGetScreenRect(out PixelRect liveRect))
        {
            return new Rect(
                liveRect.Left / dpiScale,
                liveRect.Top / dpiScale,
                liveRect.Width / dpiScale,
                liveRect.Height / dpiScale);
        }

        if (!_lastScreenBoundsPx.IsEmpty)
        {
            return new Rect(
                _lastScreenBoundsPx.Left / dpiScale,
                _lastScreenBoundsPx.Top / dpiScale,
                _lastScreenBoundsPx.Width / dpiScale,
                _lastScreenBoundsPx.Height / dpiScale);
        }

        var workArea = SystemParameters.WorkArea;
        return new Rect(Math.Max(workArea.Left, workArea.Right - 120), workArea.Bottom, 120, 0);
    }

    /// <inheritdoc />
    public bool IsCursorOverHost() =>
        !_disposed && _widgetWindow is not null && _widgetWindow.IsCursorInside();

    /// <inheritdoc />
    public void Dispose() => _cleanup.Dispose();

    private void DisposeCore()
    {
        _disposed = true;
        CleanupInternal();
    }

    private void CleanupInternal()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

        UninstallAllWinEventHooks();

        if (_resyncDebounceTimer is not null)
        {
            _resyncDebounceTimer.Stop();
            _resyncDebounceTimer.Tick -= OnResyncDebounceTick;
            _resyncDebounceTimer = null;
        }

        if (_hoverOpenTimer is not null)
        {
            _hoverOpenTimer.Stop();
            _hoverOpenTimer.Tick -= OnHoverOpenTimerTick;
            _hoverOpenTimer = null;
        }

        if (_rightShiftRecheckTimer is not null)
        {
            _rightShiftRecheckTimer.Stop();
            _rightShiftRecheckTimer.Tick -= OnRightShiftRecheckTick;
            _rightShiftRecheckTimer = null;
        }

        if (_lateWidgetDiscoveryTimer is not null)
        {
            _lateWidgetDiscoveryTimer.Stop();
            _lateWidgetDiscoveryTimer.Tick -= OnLateWidgetDiscoveryTick;
            _lateWidgetDiscoveryTimer = null;
        }

        if (_menuController is not null)
        {
            _menuController.MenuOpened -= OnContextMenuOpened;
            _menuController.MenuClosed -= OnContextMenuClosed;
            _menuController.Dispose();
            _menuController = null;
        }

        _isContextMenuOpen = false;
        _trackedRightNeighbors.Clear();
        _placementStabilizer.Reset();

        if (_widgetWindow is not null)
        {
            _widgetWindow.HoverEntered -= OnWidgetHoverEntered;
            _widgetWindow.HoverLeft -= OnWidgetHoverLeft;
            _widgetWindow.LeftClicked -= OnWidgetLeftClicked;
            _widgetWindow.RightClicked -= OnWidgetRightClicked;
            _widgetWindow.Dispose();
            _widgetWindow = null;
        }

        if (_broadcastSource is not null)
        {
            _broadcastSource.RemoveHook(OnShellBroadcastMessage);
            _broadcastSource.Dispose();
            _broadcastSource = null;
        }
    }

    private void CreateBroadcastListener()
    {
        // Hidden top-level Win32 HWND (NOT HWND_MESSAGE, zero WPF visual tree) so shell broadcasts
        // like TaskbarCreated, WM_DISPLAYCHANGE, WM_DPICHANGED, and WM_SETTINGCHANGE are delivered reliably
        // even when explorer.exe restarts and destroys Shell_TrayWnd and its child windows.
        var parameters = new HwndSourceParameters("SvitloBar_ShellBroadcastListener")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP (hidden, no WS_VISIBLE)
            ExtendedWindowStyle = 0x00000080 | 0x08000000, // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
            ParentWindow = IntPtr.Zero
        };

        _broadcastSource = new HwndSource(parameters);
        _broadcastSource.AddHook(OnShellBroadcastMessage);
    }

    private IntPtr OnShellBroadcastMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed)
        {
            return IntPtr.Zero;
        }

        if ((_taskbarCreatedMessage != 0 && msg == _taskbarCreatedMessage) ||
            msg == TaskbarInterop.WmDisplayChange ||
            msg == TaskbarInterop.WmDpiChanged ||
            msg == TaskbarInterop.WmSettingChange)
        {
            RequestResync();
        }

        return IntPtr.Zero;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!_disposed && !_dispatcher.HasShutdownStarted)
        {
            _ = _dispatcher.BeginInvoke(RequestResync);
        }
    }

    private void OnWinEventReceived(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || idObject != TaskbarInterop.ObjIdWindow || hwnd == IntPtr.Zero)
        {
            return;
        }

        // Ignore events raised by our own child widget window.
        if (_widgetWindow is not null && hwnd == _widgetWindow.Handle)
        {
            return;
        }

        // Filter explorer.exe events strictly to Shell_TrayWnd, TrayNotifyWnd, or direct taskbar children
        // so unrelated File Explorer windows or desktop animations never wake our resync logic.
        IntPtr parent = TaskbarInterop.GetParentWindow(hwnd);
        bool isRelevant =
            hwnd == _trackedTaskbarHwnd ||
            hwnd == _trackedTrayNotifyHwnd ||
            (_trackedTaskbarHwnd != IntPtr.Zero && parent == _trackedTaskbarHwnd) ||
            (_trackedRebarHwnd != IntPtr.Zero && parent == _trackedRebarHwnd);

        if (!isRelevant)
        {
            return;
        }

        ScheduleDebouncedResync();
    }

    private void ScheduleDebouncedResync()
    {
        if (_disposed || _resyncDebounceTimer is null)
        {
            return;
        }

        _resyncDebounceTimer.Stop();
        _resyncDebounceTimer.Start();
    }

    private void OnResyncDebounceTick(object? sender, EventArgs e)
    {
        _resyncDebounceTimer?.Stop();

        ResyncAndNotify();
    }

    private void OnRightShiftRecheckTick(object? sender, EventArgs e)
    {
        _rightShiftRecheckTimer?.Stop();
        ResyncAndNotify();
    }

    private void OnLateWidgetDiscoveryTick(object? sender, EventArgs e) => ResyncAndNotify();

    private void ResyncAndNotify()
    {
        if (!_disposed)
        {
            var result = TryResync();
            SyncCompleted?.Invoke(this, result);
        }
    }

    internal bool ShouldBlockHoverOpen =>
        _disposed || !HoverEnabled || _suppressHoverUntilLeave || _isContextMenuOpen || _menuController is { IsOpen: true };

    internal void SetContextMenuOpenForTest(bool isOpen) => _isContextMenuOpen = isOpen;

    private void OnContextMenuOpened(object? sender, EventArgs e)
    {
        _isContextMenuOpen = true;
        _hoverOpenTimer?.Stop();
    }

    private void OnContextMenuClosed(object? sender, EventArgs e)
    {
        _isContextMenuOpen = false;
    }

    private void OnWidgetHoverEntered(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (!HoverEnabled || _isContextMenuOpen || _menuController is { IsOpen: true })
        {
            return;
        }

        // Immediately cancel any pending hover-close or fade-out on an already visible FlyoutWindow.
        FlyoutHoverEntered?.Invoke(this, EventArgs.Empty);

        if (ShouldBlockHoverOpen)
        {
            return;
        }

        if (_hoverOpenTimer is not null)
        {
            _hoverOpenTimer.Stop();
            _hoverOpenTimer.Start();
        }
    }

    private void OnWidgetHoverLeft(object? sender, EventArgs e)
    {
        _suppressHoverUntilLeave = false;
        _hoverOpenTimer?.Stop();

        if (!_disposed)
        {
            FlyoutHoverLeaveRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnHoverOpenTimerTick(object? sender, EventArgs e)
    {
        _hoverOpenTimer?.Stop();

        if (ShouldBlockHoverOpen)
        {
            return;
        }

        if (IsCursorOverHost())
        {
            FlyoutHoverOpenRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnWidgetLeftClicked(object? sender, EventArgs e)
    {
        _hoverOpenTimer?.Stop();
        _suppressHoverUntilLeave = true;

        // Dispatch asynchronously so NativeTaskbarWidgetWindow.WndProc finishes WM_LBUTTONUP cleanly
        // before WPF activates or toggles FlyoutWindow.
        _ = _dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_disposed)
            {
                return;
            }

            _menuController?.CloseIfOpen();
            FlyoutRequested?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnWidgetRightClicked(object? sender, EventArgs e)
    {
        _hoverOpenTimer?.Stop();
        _suppressHoverUntilLeave = true;
        _isContextMenuOpen = true;

        // Dispatch asynchronously so WM_RBUTTONUP returns to Win32 first, then immediately dismiss any open
        // FlyoutWindow before opening the Fluent Dark menu window so focus never collides.
        _ = _dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_disposed)
            {
                return;
            }

            FlyoutDismissRequested?.Invoke(this, EventArgs.Empty);
            if (_menuController is not null)
            {
                _menuController.ShowAtCursor(GetAnchorBounds());
            }
            else
            {
                _isContextMenuOpen = false;
            }
        });
    }

    private bool AttachAndSyncWithShell(TaskbarShellSnapshot shell, NativeTaskbarWidgetWindow widget)
    {
        double dpiScale = shell.DpiScale > 0 ? shell.DpiScale : 1.0;
        _lastDpiScale = dpiScale;

        (PowerStatus status, string compactText, bool isOffline) = GetRenderInputs();

        double taskbarHeightDips = shell.TaskbarRect.Height / dpiScale;
        double pillHeightDips = TaskbarPlacementCalculator.CalculateRecommendedPillHeightDips(taskbarHeightDips);
        int widgetHeightPx = Math.Max(16, (int)Math.Ceiling(pillHeightDips * dpiScale));
        if (_measurement is not { } measured || measured.Text != compactText || measured.Scale != dpiScale)
        {
            _measurement = (compactText, dpiScale, TaskbarWidgetRenderer.MeasureWidthPx(compactText, dpiScale));
        }

        int widgetWidthPx = _measurement.Value.Width;
        int gapPx = (int)Math.Round(GapFromNeighborsDips * dpiScale);

        DateTime utcNow = DateTime.UtcNow;
        bool isShellFlyoutOpen = TaskbarInterop.IsShellFlyoutActive();

        bool needsAttach = !widget.IsAttached || widget.ParentTaskbarHandle != shell.TaskbarHandle;
        if (needsAttach)
        {
            _hoverOpenTimer?.Stop();
            _suppressHoverUntilLeave = false;
            _trackedRightNeighbors.Clear();
            _placementStabilizer.Reset();
        }

        IReadOnlyList<PixelRect> effectiveObstacles = ResolveEffectiveObstacles(
            shell,
            utcNow,
            isShellFlyoutOpen,
            out bool hasHiddenAliveNeighbor);

        PixelRect? targetScreenBounds = TaskbarPlacementCalculator.CalculateWidgetBounds(
            shell.TaskbarRect,
            shell.TrayNotifyRect,
            widgetWidthPx,
            widgetHeightPx,
            gapFromTrayPx: gapPx,
            occupiedWidgetRects: effectiveObstacles);

        if (targetScreenBounds is null || targetScreenBounds.Value.IsEmpty)
        {
            return false;
        }

        StabilizedPlacementResult stabilized = _placementStabilizer.Stabilize(
            targetScreenBounds.Value,
            shell.TaskbarRect,
            utcNow,
            deferRightShiftWhileShellFlyoutOpen: isShellFlyoutOpen);

        if (stabilized.NeedsRecheckAfterDelay || hasHiddenAliveNeighbor)
        {
            if (_rightShiftRecheckTimer is { IsEnabled: false })
            {
                _rightShiftRecheckTimer.Start();
            }
        }
        else
        {
            _rightShiftRecheckTimer?.Stop();
        }

        PixelRect effectiveScreenBounds = stabilized.Bounds;
        UpdateTrackedRightNeighbors(shell, effectiveScreenBounds);
        PixelRect clientBounds = TaskbarPlacementCalculator.ToClientRect(effectiveScreenBounds, shell.TaskbarRect);

        if (needsAttach)
        {
            widget.AttachToTaskbar(shell.TaskbarHandle, clientBounds);
        }

        _trackedTaskbarHwnd = shell.TaskbarHandle;
        _trackedTrayNotifyHwnd = shell.TrayNotifyHandle;
        _trackedRebarHwnd = shell.RebarHandle;
        _lastScreenBoundsPx = effectiveScreenBounds;

        SyncScopedWinEventHooks(shell.TaskbarProcessId, shell.ExternalWidgetProcessIds);

        bool redraw = _redrawRequested;
        _redrawRequested = false;
        bool rendered = widget.RenderAndPosition(
            status,
            compactText,
            isOffline,
            shell.Theme,
            clientBounds,
            dpiScale,
            forceRedraw: needsAttach || redraw);
        _redrawRequested |= !rendered;
        return rendered;
    }

    private IReadOnlyList<PixelRect> ResolveEffectiveObstacles(
        TaskbarShellSnapshot shell,
        DateTime utcNow,
        bool isShellFlyoutOpen,
        out bool hasHiddenAliveNeighbor)
    {
        hasHiddenAliveNeighbor = false;

        var visibleByHandle = new Dictionary<IntPtr, PixelRect>(shell.ExternalWidgets.Count);
        var obstacles = new List<PixelRect>(shell.ExternalWidgets.Count + _trackedRightNeighbors.Count);

        foreach (ExternalTaskbarWidgetInfo widget in shell.ExternalWidgets)
        {
            visibleByHandle[widget.Handle] = widget.Rect;
            obstacles.Add(widget.Rect);
        }

        if (_trackedRightNeighbors.Count == 0)
        {
            return obstacles;
        }

        List<IntPtr>? expiredHandles = null;
        foreach (IntPtr handle in _trackedRightNeighbors.Keys.ToArray())
        {
            (PixelRect lastRect, DateTime hiddenSinceUtc) = _trackedRightNeighbors[handle];

            if (visibleByHandle.TryGetValue(handle, out PixelRect currentRect))
            {
                _trackedRightNeighbors[handle] = (currentRect, default);
                continue;
            }

            // Neighbor is not currently visible; check whether its HWND still exists as a taskbar child
            // (e.g., temporarily hidden while Quick Settings / Wi-Fi / Bluetooth is open).
            bool stillAlive = TaskbarInterop.IsTaskbarChildStillAlive(handle, shell.TaskbarHandle, shell.RebarHandle);
            if (!stillAlive)
            {
                (expiredHandles ??= []).Add(handle);
                continue;
            }

            DateTime effectiveHiddenSince = hiddenSinceUtc == default ? utcNow : hiddenSinceUtc;
            if (isShellFlyoutOpen)
            {
                effectiveHiddenSince = utcNow;
            }

            if (isShellFlyoutOpen || (utcNow - effectiveHiddenSince) < HiddenNeighborGracePeriod)
            {
                _trackedRightNeighbors[handle] = (lastRect, effectiveHiddenSince);
                obstacles.Add(lastRect);
                hasHiddenAliveNeighbor = true;
            }
            else
            {
                (expiredHandles ??= []).Add(handle);
            }
        }

        if (expiredHandles is not null)
        {
            foreach (IntPtr handle in expiredHandles)
            {
                _trackedRightNeighbors.Remove(handle);
            }
        }

        return obstacles;
    }

    private void UpdateTrackedRightNeighbors(TaskbarShellSnapshot shell, PixelRect ourBounds)
    {
        int trayBoundaryLeft = !shell.TrayNotifyRect.IsEmpty && shell.TrayNotifyRect.Left > shell.TaskbarRect.Left
            ? shell.TrayNotifyRect.Left
            : shell.TaskbarRect.Right;

        foreach (ExternalTaskbarWidgetInfo widget in shell.ExternalWidgets)
        {
            // Remember visible sibling widgets sitting between SvitloBar and TrayNotifyWnd so a brief
            // visibility blip during Quick Settings never lets SvitloBar steal their slot.
            if (widget.Rect.Left >= ourBounds.Right - 4 && widget.Rect.Left < trayBoundaryLeft)
            {
                _trackedRightNeighbors[widget.Handle] = (widget.Rect, default);
            }
        }
    }

    private (PowerStatus Status, string CompactText, bool IsOffline) GetRenderInputs()
    {
        if (_lastPresentation is null)
        {
            return (PowerStatus.Unknown, UiStrings.WidgetStatusNoData, false);
        }

        return (
            _lastPresentation.Status,
            TaskbarWidgetFormatter.FormatCompactText(_lastPresentation),
            _lastPresentation.IsOffline);
    }

    private void SyncScopedWinEventHooks(uint explorerPid, IReadOnlyList<uint> externalWidgetPids)
    {
        // Build desired set of PIDs: explorer.exe + detected sibling third-party taskbar widget processes only.
        var desiredPids = new HashSet<uint>();
        if (explorerPid != 0)
        {
            desiredPids.Add(explorerPid);
        }

        foreach (uint pid in externalWidgetPids)
        {
            if (pid != 0)
            {
                desiredPids.Add(pid);
            }
        }

        if (_trackedExplorerPid == explorerPid && _hookedProcessIds.SetEquals(desiredPids))
        {
            return;
        }

        UninstallAllWinEventHooks();
        _trackedExplorerPid = explorerPid;

        foreach (uint pid in desiredPids)
        {
            bool explorer = pid == explorerPid;
            bool location = TryInstallHook(pid, TaskbarInterop.EventObjectLocationChange, TaskbarInterop.EventObjectLocationChange);
            bool visibility = TryInstallHook(pid,
                explorer ? TaskbarInterop.EventObjectCreate : TaskbarInterop.EventObjectShow,
                explorer ? TaskbarInterop.EventObjectReorder : TaskbarInterop.EventObjectHide);
            if (location && visibility)
            {
                _hookedProcessIds.Add(pid);
            }
            // Missing hooks are retried by periodic discovery. Rendering can still succeed.
        }
    }

    private bool TryInstallHook(uint pid, uint first, uint last)
    {
        var hook = TaskbarInterop.InstallProcessWinEventHook(first, last, pid, _winEventCallback);
        if (hook == IntPtr.Zero)
        {
            System.Diagnostics.Trace.TraceWarning("Failed to install WinEvent hook for PID {0}", pid);
            return false;
        }

        _winEventHooks.Add(hook);
        return true;
    }

    private void UninstallAllWinEventHooks()
    {
        _dispatcher.VerifyAccess();
        foreach (IntPtr hook in _winEventHooks)
        {
            if (!TaskbarInterop.UninstallWinEventHook(hook))
            {
                System.Diagnostics.Trace.TraceWarning("Failed to remove WinEvent hook {0}", hook);
            }
        }

        _winEventHooks.Clear();
        _hookedProcessIds.Clear();
        _trackedExplorerPid = 0;
    }
}
