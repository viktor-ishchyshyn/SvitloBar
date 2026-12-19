using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Hosts.Win32;
using SvitloBar.Resources;
using SvitloBar.Services;

namespace SvitloBar.Tests.Hosts;

public sealed class TaskbarWidgetAndHostManagerTests
{
    [Theory]
    [InlineData(1920, 1080, 48, 300, 120, 40, 6)]   // 100% DPI
    [InlineData(2400, 1350, 60, 375, 150, 50, 8)]   // 125% DPI
    [InlineData(2880, 1620, 72, 450, 180, 60, 9)]   // 150% DPI
    public void TaskbarPlacementCalculator_PlacesWidgetLeftOfTrayAndVerticallyCenteredAcrossDpis(
        int screenWidth,
        int screenHeight,
        int taskbarHeight,
        int trayWidth,
        int widgetWidth,
        int widgetHeight,
        int gapPx)
    {
        var taskbarRect = new PixelRect(0, screenHeight - taskbarHeight, screenWidth, screenHeight);
        var trayRect = new PixelRect(screenWidth - trayWidth, screenHeight - taskbarHeight, screenWidth, screenHeight);

        PixelRect? result = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect,
            trayRect,
            widgetWidth,
            widgetHeight,
            gapFromTrayPx: gapPx);

        Assert.NotNull(result);
        var bounds = result.Value;

        // Widget sits strictly to the left of TrayNotifyWnd with the requested gap, never overlapping tray icons.
        Assert.Equal(trayRect.Left - gapPx, bounds.Right);
        Assert.Equal(widgetWidth, bounds.Width);
        Assert.Equal(widgetHeight, bounds.Height);
        Assert.Equal(taskbarRect.Top + ((taskbarHeight - widgetHeight) / 2), bounds.Top);
        Assert.True(bounds.Left >= taskbarRect.Left);

        // Client coordinates relative to Shell_TrayWnd map top to vertical center inside taskbar height.
        PixelRect clientBounds = TaskbarPlacementCalculator.ToClientRect(bounds, taskbarRect);
        Assert.Equal(bounds.Left - taskbarRect.Left, clientBounds.Left);
        Assert.Equal((taskbarHeight - widgetHeight) / 2, clientBounds.Top);
        Assert.Equal(widgetWidth, clientBounds.Width);
        Assert.Equal(widgetHeight, clientBounds.Height);
    }

    [Fact]
    public void TaskbarPlacementCalculator_ShiftsLeftOfSingleAndMultipleThirdPartyWidgetsAndAdaptsToWidthChanges()
    {
        var taskbarRect = new PixelRect(0, 1032, 1920, 1080);
        var trayRect = new PixelRect(1620, 1032, 1920, 1080);
        const int widgetWidth = 110;
        const int widgetHeight = 40;
        const int gap = 6;

        // 1. Left-side widget (e.g., Weather widget) is ignored -> SvitloBar stays right next to TrayNotifyWnd.
        var leftWeatherWidget = new PixelRect(12, 1036, 170, 1076);
        var withLeftOnly = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect, trayRect, widgetWidth, widgetHeight, gap, occupiedWidgetRects: [leftWeatherWidget]);
        Assert.NotNull(withLeftOnly);
        Assert.Equal(1620 - gap, withLeftOnly.Value.Right);

        // 2. Single third-party widget (e.g., headphone battery icon) at [1530..1612] -> SvitloBar shifts to its left.
        var headsetIdle = new PixelRect(1530, 1036, 1612, 1076);
        var withOneNeighbor = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect, trayRect, widgetWidth, widgetHeight, gap, occupiedWidgetRects: [headsetIdle]);
        Assert.NotNull(withOneNeighbor);
        Assert.Equal(headsetIdle.Left - gap, withOneNeighbor.Value.Right);
        Assert.Equal(1530 - gap - widgetWidth, withOneNeighbor.Value.Left);

        // 3. Neighbor widget dynamically widens when "100%" text appears ([1485..1612]) -> SvitloBar shifts further left cleanly.
        var headsetExpanded = new PixelRect(1485, 1036, 1612, 1076);
        var withExpandedNeighbor = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect, trayRect, widgetWidth, widgetHeight, gap, occupiedWidgetRects: [headsetExpanded]);
        Assert.NotNull(withExpandedNeighbor);
        Assert.Equal(headsetExpanded.Left - gap, withExpandedNeighbor.Value.Right);
        Assert.True(withExpandedNeighbor.Value.Right < headsetExpanded.Left);

        // 4. Multiple third-party widgets stacked left of TrayNotifyWnd -> SvitloBar clears the leftmost one without overlap.
        var secondExternalWidget = new PixelRect(1390, 1036, 1475, 1076);
        var withTwoNeighbors = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect,
            trayRect,
            widgetWidth,
            widgetHeight,
            gap,
            occupiedWidgetRects: [leftWeatherWidget, secondExternalWidget, headsetExpanded]);
        Assert.NotNull(withTwoNeighbors);
        Assert.Equal(secondExternalWidget.Left - gap, withTwoNeighbors.Value.Right);
        Assert.Equal(1390 - gap - widgetWidth, withTwoNeighbors.Value.Left);

        // Verify client coordinates relative to Shell_TrayWnd (even on a non-zero origin monitor taskbar).
        var secondaryMonitorTaskbar = new PixelRect(1920, 1032, 3840, 1080);
        var screenBoundsOnSecondMonitor = new PixelRect(3200, 1036, 3310, 1076);
        var clientOnSecond = TaskbarPlacementCalculator.ToClientRect(screenBoundsOnSecondMonitor, secondaryMonitorTaskbar);
        Assert.Equal(new PixelRect(1280, 4, 1390, 44), clientOnSecond);
    }

    [Fact]
    public void TaskbarPlacementCalculator_HandlesAutoHideFullscreenAndThemeParsing()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);

        // Normal visible taskbar.
        var expandedTaskbar = new PixelRect(0, 1032, 1920, 1080);
        Assert.True(TaskbarPlacementCalculator.IsTaskbarVisibleOnMonitor(expandedTaskbar, monitor, isAutoHide: false));
        Assert.True(TaskbarPlacementCalculator.IsTaskbarVisibleOnMonitor(expandedTaskbar, monitor, isAutoHide: true));

        // Auto-hidden taskbar collapsed to a 2px strip at the bottom edge -> treated as hidden.
        var collapsedTaskbar = new PixelRect(0, 1078, 1920, 1126);
        Assert.False(TaskbarPlacementCalculator.IsTaskbarVisibleOnMonitor(collapsedTaskbar, monitor, isAutoHide: true));

        // Fullscreen game/video covers entire monitor; normal maximized window leaves taskbar exposed.
        Assert.True(TaskbarPlacementCalculator.IsRectCoveringMonitor(new PixelRect(0, 0, 1920, 1080), monitor));
        Assert.False(TaskbarPlacementCalculator.IsRectCoveringMonitor(new PixelRect(0, 0, 1920, 1032), monitor));

        // Registry SystemUsesLightTheme parsing.
        Assert.Equal(TaskbarThemeMode.Light, TaskbarPlacementCalculator.ParseSystemUsesLightTheme(1));
        Assert.Equal(TaskbarThemeMode.Dark, TaskbarPlacementCalculator.ParseSystemUsesLightTheme(0));
        Assert.Equal(TaskbarThemeMode.Dark, TaskbarPlacementCalculator.ParseSystemUsesLightTheme(null));
        Assert.Equal(TaskbarThemeMode.Dark, TaskbarPlacementCalculator.ParseSystemUsesLightTheme("invalid"));

        // Recommended pill height scaling.
        Assert.Equal(40.0, TaskbarPlacementCalculator.CalculateRecommendedPillHeightDips(48.0));
        Assert.Equal(32.0, TaskbarPlacementCalculator.CalculateRecommendedPillHeightDips(40.0));
    }

    [Fact]
    public void TaskbarWidgetFormatter_FormatsCompactLabelsForAllStates()
    {
        static HostStatusPresentation Make(
            PowerStatus status,
            string countdown = "",
            bool isOffline = false,
            bool isStale = false) =>
            new(status, "Львів (1.1)", "Status", countdown, "Tooltip", isOffline, isStale, DateTimeOffset.UtcNow);

        Assert.Equal("1 год 20 хв", TaskbarWidgetFormatter.FormatCompactText(Make(PowerStatus.PowerOn, "1 год 20 хв")));
        Assert.Equal(UiStrings.WidgetStatusNoOutages, TaskbarWidgetFormatter.FormatCompactText(Make(PowerStatus.PowerOn)));
        Assert.Equal(UiStrings.CompactEmergencyShort, TaskbarWidgetFormatter.FormatCompactText(Make(PowerStatus.Emergency, "30 хв")));
        Assert.Equal(UiStrings.WidgetStatusOffline, TaskbarWidgetFormatter.FormatCompactText(Make(PowerStatus.Unknown, isOffline: true)));
        Assert.Equal(UiStrings.WidgetStatusNoData, TaskbarWidgetFormatter.FormatCompactText(Make(PowerStatus.Unknown)));
    }

    [Fact]
    public void StatusHostManager_SwitchesModesLiveDisposesPreviousAndFallsBackSafelyOnWidgetFailure()
    {
        var createdHosts = new List<(StatusHostMode Mode, StubStatusHost Host)>();
        bool failWidgetInit = false;

        using var manager = new StatusHostManager(mode =>
        {
            var host = new StubStatusHost(mode, throwOnInit: mode == StatusHostMode.TaskbarWidget && failWidgetInit);
            createdHosts.Add((mode, host));
            return host;
        });

        int flyoutEvents = 0;
        int hoverEnterEvents = 0;
        int hoverOpenEvents = 0;
        int hoverLeaveEvents = 0;
        int dismissEvents = 0;
        manager.FlyoutRequested += (_, _) => flyoutEvents++;
        manager.FlyoutHoverEntered += (_, _) => hoverEnterEvents++;
        manager.FlyoutHoverOpenRequested += (_, _) => hoverOpenEvents++;
        manager.FlyoutHoverLeaveRequested += (_, _) => hoverLeaveEvents++;
        manager.FlyoutDismissRequested += (_, _) => dismissEvents++;

        var presentation = new HostStatusPresentation(
            PowerStatus.PowerOn,
            "Львів (1.1)",
            UiStrings.StatusPowerOn,
            "1 год 20 хв",
            "Tooltip",
            IsOffline: false,
            IsStale: false,
            LastUpdatedUtc: DateTimeOffset.UtcNow);

        // 1. Start in TrayIcon mode and push status.
        manager.Initialize();
        manager.UpdateStatus(presentation);
        Assert.Equal(StatusHostMode.TrayIcon, manager.ActiveMode);
        Assert.False(manager.UsedFallback);
        var initialTray = createdHosts[0].Host;
        Assert.True(initialTray.Initialized);
        Assert.Equal(presentation, initialTray.LastPresentation);

        // 2. Live switch to TaskbarWidget -> disposes TrayIcon, replays presentation, forwards events only from widget.
        var modeAfterSwitch = manager.SwitchMode(StatusHostMode.TaskbarWidget);
        Assert.Equal(StatusHostMode.TaskbarWidget, modeAfterSwitch);
        Assert.False(manager.UsedFallback);
        Assert.True(initialTray.Disposed);

        var activeWidget = createdHosts[1].Host;
        Assert.True(activeWidget.Initialized);
        Assert.Equal(presentation, activeWidget.LastPresentation);

        // Old disposed host events are detached; active widget click & hover events propagate.
        initialTray.RaiseFlyout();
        Assert.Equal(0, flyoutEvents);
        activeWidget.RaiseFlyout();
        Assert.Equal(1, flyoutEvents);

        activeWidget.CursorInside = true;
        Assert.True(manager.IsCursorOverHost());
        activeWidget.RaiseHoverEntered();
        activeWidget.RaiseHoverOpen();
        activeWidget.RaiseHoverLeave();
        activeWidget.RaiseDismiss();
        Assert.Equal(1, hoverEnterEvents);
        Assert.Equal(1, hoverOpenEvents);
        Assert.Equal(1, hoverLeaveEvents);
        Assert.Equal(1, dismissEvents);

        // 3. Switch back to TrayIcon -> disposes widget cleanly and detaches hover events.
        manager.SwitchMode(StatusHostMode.TrayIcon);
        Assert.True(activeWidget.Disposed);
        activeWidget.RaiseHoverEntered();
        activeWidget.RaiseHoverOpen();
        activeWidget.RaiseDismiss();
        Assert.Equal(1, hoverEnterEvents);
        Assert.Equal(1, hoverOpenEvents);
        Assert.Equal(1, dismissEvents);
        Assert.False(manager.IsCursorOverHost());
        var secondTray = createdHosts[2].Host;
        Assert.False(secondTray.Disposed);

        // 4. Simulated Win32 taskbar failure when switching to Widget -> disposes failed widget, keeps TrayIcon fallback.
        failWidgetInit = true;
        var fallbackResult = manager.SwitchMode(StatusHostMode.TaskbarWidget);
        Assert.Equal(StatusHostMode.TrayIcon, fallbackResult);
        Assert.True(manager.UsedFallback);
        Assert.False(secondTray.Disposed);
        Assert.True(createdHosts[3].Host.Disposed);
    }

    [Fact]
    public async Task AppCoordinator_ApplySettings_LiveSwitchesHostModeWithoutRestart()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SvitloBarHostSwitch_{Guid.NewGuid():N}");
        try
        {
            var paths = new AppDataPaths(tempDir);
            var settingsStore = new SettingsStore(paths);
            var cacheStore = new FeedCacheStore(paths);
            var polling = new FeedPollingService(
                new NoOpFeedClient(),
                cacheStore,
                new ScheduleDiffDetector(),
                () => Array.Empty<LocationProfile>());

            var createdModes = new List<StatusHostMode>();
            var manager = new StatusHostManager(mode =>
            {
                createdModes.Add(mode);
                return new StubStatusHost(mode, throwOnInit: false);
            });

            await using var coordinator = new AppCoordinator(
                settingsStore,
                polling,
                new ScheduleCalculator(),
                new NoOpAutostartService(),
                manager,
                uiDispatcher: static a => a());

            coordinator.Start(startBackgroundLoops: false);
            Assert.Equal(StatusHostMode.TrayIcon, manager.ActiveMode);
            Assert.Equal([StatusHostMode.TrayIcon], createdModes);

            // Switch to TaskbarWidget via ApplySettings -> takes effect immediately.
            var updated = settingsStore.Load();
            updated.HostMode = StatusHostMode.TaskbarWidget;
            coordinator.ApplySettings(updated);

            Assert.Equal(StatusHostMode.TaskbarWidget, manager.ActiveMode);
            Assert.Equal([StatusHostMode.TrayIcon, StatusHostMode.TaskbarWidget], createdModes);
            Assert.Equal(StatusHostMode.TaskbarWidget, settingsStore.Load().HostMode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void FailedFirstRender_KeepsOldHostAndDisposesCandidate()
    {
        var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
        var widget = new StubStatusHost(StatusHostMode.TaskbarWidget, false) { FailRender = true };
        using var manager = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon ? tray : widget);
        manager.Initialize();
        manager.UpdateStatus(new(PowerStatus.Unknown, "Home", "", "", "Home", false, false, null));

        manager.SwitchMode(StatusHostMode.TaskbarWidget);
        Assert.Same(tray, manager.ActiveHost);
        Assert.False(tray.Disposed);
        Assert.True(widget.Disposed);
        int clicks = 0;
        manager.FlyoutRequested += (_, _) => clicks++;
        tray.RaiseFlyout();
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Resume_RetriesFailedWidgetAndNeverOverridesAnExplicitTrayChoice()
    {
        var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
        var recovered = new StubStatusHost(StatusHostMode.TaskbarWidget, false);
        int attempts = 0;
        using var manager = new StatusHostManager(mode =>
            mode == StatusHostMode.TrayIcon ? tray :
            ++attempts == 1 ? throw new InvalidOperationException() : recovered);
        manager.SwitchMode(StatusHostMode.TaskbarWidget);
        var status = new HostStatusPresentation(PowerStatus.PowerOn, "Home", "", "", "Home", false, false, null);
        manager.UpdateStatus(status);
        Assert.True(manager.UsedFallback);
        manager.RequestWidgetResync();
        Assert.Same(recovered, manager.ActiveHost);
        Assert.Equal(status, recovered.LastPresentation);
        Assert.True(tray.Disposed);

        using var explicitTray = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon
            ? new StubStatusHost(mode, false) : throw new InvalidOperationException());
        explicitTray.SwitchMode(StatusHostMode.TaskbarWidget);
        explicitTray.SwitchMode(StatusHostMode.TrayIcon);
        explicitTray.RequestWidgetResync();
        Assert.False(explicitTray.UsedFallback);
        Assert.Equal(StatusHostMode.TrayIcon, explicitTray.ActiveMode);
    }

    [Fact]
    public void PersistentRenderFailure_ResetsOnSuccessAndFallsBackWithLatestPresentation()
    {
        var widget = new StubStatusHost(StatusHostMode.TaskbarWidget, false);
        var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
        using var manager = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon ? tray : widget);
        manager.SwitchMode(StatusHostMode.TaskbarWidget);
        var status = new HostStatusPresentation(PowerStatus.Outage, "Home", "", "", "Home", false, false, null);
        widget.FailRender = true;
        Assert.Throws<InvalidOperationException>(() => manager.UpdateStatus(status));
        widget.FailRender = false;
        manager.UpdateStatus(status);
        widget.FailRender = true;
        Assert.Throws<InvalidOperationException>(() => manager.UpdateStatus(status));
        Assert.Throws<InvalidOperationException>(() => manager.UpdateStatus(status));
        Assert.Same(widget, manager.ActiveHost);
        var latest = status with { Status = PowerStatus.PowerOn };
        manager.UpdateStatus(latest);
        Assert.True(widget.Disposed);
        Assert.True(manager.UsedFallback);
        Assert.Same(tray, manager.ActiveHost);
        Assert.Equal(latest, tray.LastPresentation);
    }

    [Fact]
    public void DeferredRender_DoesNotResetOrIncreaseFailureCount()
    {
        var widget = new StubStatusHost(StatusHostMode.TaskbarWidget, false);
        var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
        using var manager = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon ? tray : widget);
        manager.SwitchMode(StatusHostMode.TaskbarWidget);
        var status = new HostStatusPresentation(PowerStatus.Outage, "Home", "", "", "Home", false, false, null);
        widget.FailRender = true;
        Assert.Throws<InvalidOperationException>(() => manager.UpdateStatus(status));
        widget.DeferRender = true;
        for (int i = 0; i < 10; i++)
        {
            Assert.False(manager.TryUpdateStatus(status));
        }

        Assert.Same(widget, manager.ActiveHost);
        widget.DeferRender = false;
        Assert.Throws<InvalidOperationException>(() => manager.UpdateStatus(status));
        Assert.Same(widget, manager.ActiveHost);
        Assert.True(manager.TryUpdateStatus(status));
        Assert.Same(tray, manager.ActiveHost);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private static WidgetSyncResult NotifyTaskbarCreated(TaskbarWidgetHost widget)
    {
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timeout.Tick += (_, _) => frame.Continue = false;
        WidgetSyncResult? outcome = null;
        void OnSync(object? sender, WidgetSyncResult result)
        {
            outcome = result;
            frame.Continue = false;
        }

        widget.SyncCompleted += OnSync;
        try
        {
            int message = TaskbarInterop.RegisterTaskbarCreatedMessage();
            Assert.NotEqual(0, message);
            Assert.NotEqual(IntPtr.Zero, widget.BroadcastHandle);
            timeout.Start();
            SendMessage(widget.BroadcastHandle, message, IntPtr.Zero, IntPtr.Zero);
            Dispatcher.PushFrame(frame);
            Assert.NotNull(outcome);
            return outcome.Value;
        }
        finally
        {
            timeout.Stop();
            widget.SyncCompleted -= OnSync;
        }
    }

    [Fact]
    public async Task TaskbarCreated_RecoversAtSignInAndAfterRepeatedShellLoss()
    {
        await RunOnDispatcherAsync(dispatcher =>
        {
            TaskbarShellSnapshot? shell = null;
            using var widget = new TaskbarWidgetHost(dispatcher, _ => shell);
            var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
            using var manager = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon ? tray : widget);
            manager.SwitchMode(StatusHostMode.TaskbarWidget);
            Assert.Same(tray, manager.ActiveHost);
            var listener = widget.BroadcastHandle;
            var status = new HostStatusPresentation(PowerStatus.Outage, "Home", "", "", "Home", false, false, null);
            manager.UpdateStatus(status);
            Assert.Equal(status, tray.LastPresentation);

            // Use hidden local HWNDs as the two successive taskbars. Never message the real shell.
            using var first = CreateTestTaskbar();
            shell = new TaskbarShellSnapshot(first.Handle, 0, 0, 0, new PixelRect(0, 0, 1000, 48),
                default, default, 1, TaskbarThemeMode.Dark, []);
            Assert.Equal(WidgetSyncResult.Success, NotifyTaskbarCreated(widget));
            Assert.Same(widget, manager.ActiveHost);
            Assert.True(tray.Disposed);
            Assert.False(manager.UsedFallback);

            first.Dispose();
            shell = null;
            for (int i = 0; i < 10; i++)
            {
                Assert.False(manager.TryUpdateStatus(status));
            }

            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(WidgetSyncResult.Deferred, NotifyTaskbarCreated(widget));
            }

            Assert.Same(widget, manager.ActiveHost);
            Assert.Equal(listener, widget.BroadcastHandle);
            using var second = CreateTestTaskbar();
            shell = new TaskbarShellSnapshot(second.Handle, 0, 0, 0, new PixelRect(0, 0, 1000, 48),
                default, default, 1, TaskbarThemeMode.Dark, []);
            Assert.Equal(WidgetSyncResult.Success, NotifyTaskbarCreated(widget));
            Assert.True(manager.TryUpdateStatus(status));
            Assert.Same(widget, manager.ActiveHost);
        });
    }

    private static HwndSource CreateTestTaskbar() => new(new HwndSourceParameters("TestTaskbar")
    {
        WindowStyle = unchecked((int)0x80000000),
        Width = 1000,
        Height = 48
    });

    [Fact]
    public async Task ReentrantWidgetUpdates_AreDeferredWithoutReplacingTheHost()
    {
        await RunOnDispatcherAsync(dispatcher =>
        {
            using var parent = CreateTestTaskbar();
            var shell = new TaskbarShellSnapshot(parent.Handle, 0, 0, 0, new PixelRect(0, 0, 1000, 48),
                default, default, 1, TaskbarThemeMode.Dark, []);
            Action? duringSync = null;
            using var widget = new TaskbarWidgetHost(dispatcher, _ =>
            {
                duringSync?.Invoke();
                return shell;
            });
            using var manager = new StatusHostManager(mode => mode == StatusHostMode.TaskbarWidget
                ? widget : new StubStatusHost(mode, false));
            manager.SwitchMode(StatusHostMode.TaskbarWidget);
            var status = new HostStatusPresentation(PowerStatus.Outage, "Home", "", "", "Home", false, false, null);
            var results = new List<bool>();
            duringSync = () =>
            {
                duringSync = null;
                for (int i = 0; i < 4; i++)
                {
                    results.Add(manager.TryUpdateStatus(status));
                }
            };

            Assert.True(manager.TryUpdateStatus(status));
            Assert.Equal(4, results.Count);
            Assert.All(results, result => Assert.False(result));
            Assert.Same(widget, manager.ActiveHost);
        });
    }

    [Fact]
    public async Task ChoosingTrayWhileWaitingForExplorer_CancelsAutomaticActivation()
    {
        await RunOnDispatcherAsync(dispatcher =>
        {
            using var widget = new TaskbarWidgetHost(dispatcher, _ => null);
            var tray = new StubStatusHost(StatusHostMode.TrayIcon, false);
            using var manager = new StatusHostManager(mode => mode == StatusHostMode.TrayIcon ? tray : widget);
            manager.Initialize();
            manager.SwitchMode(StatusHostMode.TaskbarWidget);
            Assert.NotEqual(IntPtr.Zero, widget.BroadcastHandle);
            manager.SwitchMode(StatusHostMode.TrayIcon);
            Assert.Equal(IntPtr.Zero, widget.BroadcastHandle);
            Assert.Same(tray, manager.ActiveHost);
            Assert.False(tray.Disposed);
            Assert.False(manager.UsedFallback);
        });
    }

    private static async Task RunOnDispatcherAsync(Action<Dispatcher> test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            try
            {
                try
                {
                    test(dispatcher);
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }

                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private sealed class StubStatusHost(StatusHostMode mode, bool throwOnInit) : IHoverStatusHost
    {
        public StatusHostMode Mode { get; } = mode;
        public bool Initialized { get; private set; }
        public bool Disposed { get; private set; }
        public bool CursorInside { get; set; }
        public HostStatusPresentation? LastPresentation { get; private set; }

        public event EventHandler? FlyoutRequested;
        public event EventHandler? FlyoutHoverEntered;
        public event EventHandler? FlyoutHoverOpenRequested;
        public event EventHandler? FlyoutHoverLeaveRequested;
        public event EventHandler? FlyoutDismissRequested;
        public event EventHandler? RefreshRequested;
        public event EventHandler? SettingsRequested;
        public event EventHandler? ExitRequested;

        public void Initialize()
        {
            if (throwOnInit)
            {
                throw new InvalidOperationException("Simulated taskbar unavailable.");
            }

            Initialized = true;
        }

        public bool FailRender { get; set; }
        public bool DeferRender { get; set; }

        public bool TryUpdateStatus(HostStatusPresentation presentation)
        {
            if (DeferRender)
            {
                return false;
            }

            UpdateStatus(presentation);
            return true;
        }

        public void UpdateStatus(HostStatusPresentation presentation)
        {
            if (FailRender)
            {
                throw new InvalidOperationException("Simulated render failure.");
            }

            LastPresentation = presentation;
        }

        public Rect GetAnchorBounds() => Mode == StatusHostMode.TaskbarWidget
            ? new Rect(1500, 1036, 110, 40)
            : new Rect(1888, 1032, 32, 0);

        public bool IsCursorOverHost() => Mode == StatusHostMode.TaskbarWidget && CursorInside;

        public void RaiseFlyout() => FlyoutRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseHoverEntered() => FlyoutHoverEntered?.Invoke(this, EventArgs.Empty);
        public void RaiseHoverOpen() => FlyoutHoverOpenRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseHoverLeave() => FlyoutHoverLeaveRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseDismiss() => FlyoutDismissRequested?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
            Disposed = true;
            _ = RefreshRequested;
            _ = SettingsRequested;
            _ = ExitRequested;
        }
    }

    private sealed class NoOpFeedClient : IFeedClient
    {
        public Task<FeedFetchResult> FetchAsync(string? currentETag = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(FeedFetchResult.Failed(DateTimeOffset.UtcNow, "offline"));
    }

    private sealed class NoOpAutostartService : IAutostartService
    {
        public bool IsEnabled() => false;
        public void SetEnabled(bool enabled) { }
    }

    [Theory]
    [InlineData(PowerStatus.PowerOn, false, TaskbarThemeMode.Dark, false, 1.0)]
    [InlineData(PowerStatus.Outage, true, TaskbarThemeMode.Dark, true, 1.25)]
    [InlineData(PowerStatus.Possible, false, TaskbarThemeMode.Light, true, 1.5)]
    [InlineData(PowerStatus.Emergency, true, TaskbarThemeMode.Light, false, 1.0)]
    [InlineData(PowerStatus.Unknown, true, TaskbarThemeMode.Dark, false, 1.0)]
    public void TaskbarWidgetRenderer_ProducesPremultipliedArgbBitmapsAcrossStatesThemesAndDpis(
        PowerStatus status,
        bool isOffline,
        TaskbarThemeMode theme,
        bool isHovered,
        double dpiScale)
    {
        const string label = "1 год 20 хв";
        int widthPx = TaskbarWidgetRenderer.MeasureWidthPx(label, dpiScale);
        int heightPx = (int)Math.Ceiling(40.0 * dpiScale);

        Assert.InRange(widthPx, (int)Math.Floor(56.0 * dpiScale), (int)Math.Ceiling(220.0 * dpiScale));

        using Bitmap bitmap = TaskbarWidgetRenderer.RenderWidgetBitmap(
            status,
            label,
            isOffline,
            theme,
            isHovered,
            isPressed: false,
            widthPx,
            heightPx,
            dpiScale);

        Assert.Equal(PixelFormat.Format32bppPArgb, bitmap.PixelFormat);
        Assert.Equal(widthPx, bitmap.Width);
        Assert.Equal(heightPx, bitmap.Height);

        // Verify visible non-transparent content was actually painted (icon + text).
        int visiblePixels = 0;
        for (int y = 0; y < bitmap.Height; y += 2)
        {
            for (int x = 0; x < bitmap.Width; x += 2)
            {
                if (bitmap.GetPixel(x, y).A > 0)
                {
                    visiblePixels++;
                }
            }
        }

        Assert.True(visiblePixels > 20, $"Expected painted widget pixels, got {visiblePixels}.");

        // When idle (not hovered), outer rounded corner remains transparent (A == 0), while interior padding
        // has alpha >= 1 so Win32 UpdateLayeredWindow hit-testing never falls through to Shell_TrayWnd.
        if (!isHovered)
        {
            Assert.Equal(0, bitmap.GetPixel(0, 0).A);
            Assert.True(bitmap.GetPixel(bitmap.Width / 2, 2).A >= 1, "Expected hit-testable alpha inside idle pill bounds.");
        }
    }

    [Fact]
    public void TaskbarPlacementCalculator_DoesNotLeapfrogNonOverlappingWidgetOnItsLeft()
    {
        var taskbarRect = new PixelRect(0, 1032, 1920, 1080);
        var trayRect = new PixelRect(1620, 1032, 1920, 1080);
        const int widgetWidth = 110;
        const int widgetHeight = 40;
        const int gap = 6;

        // SvitloBar's natural right-of-tray target is [1504..1614].
        // A neighbor widget (e.g., BatteryHub) sitting strictly to the LEFT at [1420..1500] (4px away, no overlap)
        // must NOT trigger leapfrogging over it.
        var nonOverlappingLeftNeighbor = new PixelRect(1420, 1036, 1500, 1076);
        PixelRect? result = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect,
            trayRect,
            widgetWidth,
            widgetHeight,
            gap,
            occupiedWidgetRects: [nonOverlappingLeftNeighbor]);

        Assert.NotNull(result);
        Assert.Equal(1620 - gap, result.Value.Right);
        Assert.Equal(1504, result.Value.Left);

        // Even a widget touching at exact boundary (Right == 1504) does not overlap and does not cause leapfrog.
        var touchingLeftNeighbor = new PixelRect(1424, 1036, 1504, 1076);
        PixelRect? touchingResult = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect,
            trayRect,
            widgetWidth,
            widgetHeight,
            gap,
            occupiedWidgetRects: [touchingLeftNeighbor]);

        Assert.NotNull(touchingResult);
        Assert.Equal(1620 - gap, touchingResult.Value.Right);
        Assert.Equal(1504, touchingResult.Value.Left);

        // A widget that ACTUALLY overlaps [1504..1614] by even 1px (Right == 1505) DOES shift SvitloBar left cleanly.
        var overlappingNeighbor = new PixelRect(1425, 1036, 1505, 1076);
        PixelRect? overlapResult = TaskbarPlacementCalculator.CalculateWidgetBounds(
            taskbarRect,
            trayRect,
            widgetWidth,
            widgetHeight,
            gap,
            occupiedWidgetRects: [overlappingNeighbor]);

        Assert.NotNull(overlapResult);
        Assert.Equal(overlappingNeighbor.Left - gap, overlapResult.Value.Right);
    }

    [Fact]
    public void TaskbarPlacementStabilizer_HoldsRightwardJumpDuringTransientNeighborDisappearanceAndCommitsLeftShiftsImmediately()
    {
        var taskbarRect = new PixelRect(0, 1032, 1920, 1080);
        var stabilizer = new TaskbarPlacementStabilizer(TimeSpan.FromMilliseconds(900));
        var t0 = new DateTime(2026, 12, 11, 18, 0, 0, DateTimeKind.Utc);

        // 1. Initial placement to the left of BatteryHub: [1414..1524].
        var leftOfNeighbor = new PixelRect(1414, 1036, 1524, 1076);
        var initial = stabilizer.Stabilize(leftOfNeighbor, taskbarRect, t0);
        Assert.Equal(leftOfNeighbor, initial.Bounds);
        Assert.False(initial.NeedsRecheckAfterDelay);

        // 2. BatteryHub widens -> leftward shift to [1370..1480] applies IMMEDIATELY (no delay).
        var shiftedLeft = new PixelRect(1370, 1036, 1480, 1076);
        var leftMove = stabilizer.Stabilize(shiftedLeft, taskbarRect, t0.AddMilliseconds(100));
        Assert.Equal(shiftedLeft, leftMove.Bounds);
        Assert.False(leftMove.NeedsRecheckAfterDelay);

        // 3. Quick Settings opens and BatteryHub transiently disappears -> proposed jumps right to [1504..1614].
        // Stabilizer MUST hold the current right edge (1480) and request a delayed recheck.
        var rightNextToTray = new PixelRect(1504, 1036, 1614, 1076);
        var held1 = stabilizer.Stabilize(rightNextToTray, taskbarRect, t0.AddMilliseconds(200), deferRightShiftWhileShellFlyoutOpen: true);
        Assert.Equal(shiftedLeft.Right, held1.Bounds.Right);
        Assert.True(held1.NeedsRecheckAfterDelay);

        // Still held even after 1500ms if Quick Settings shell flyout is still active.
        var heldWhileFlyoutOpen = stabilizer.Stabilize(rightNextToTray, taskbarRect, t0.AddMilliseconds(1700), deferRightShiftWhileShellFlyoutOpen: true);
        Assert.Equal(shiftedLeft.Right, heldWhileFlyoutOpen.Bounds.Right);
        Assert.True(heldWhileFlyoutOpen.NeedsRecheckAfterDelay);

        // 4. BatteryHub reappears before stabilization completes -> cancels rightward move cleanly, zero jump!
        var recovered = stabilizer.Stabilize(shiftedLeft, taskbarRect, t0.AddMilliseconds(1900));
        Assert.Equal(shiftedLeft, recovered.Bounds);
        Assert.False(recovered.NeedsRecheckAfterDelay);

        // 5. BatteryHub genuinely exits: held at t=2000ms and t=2500ms, then smoothly commits right at t=2950ms (>= 900ms).
        var pending1 = stabilizer.Stabilize(rightNextToTray, taskbarRect, t0.AddMilliseconds(2000));
        Assert.Equal(shiftedLeft.Right, pending1.Bounds.Right);
        Assert.True(pending1.NeedsRecheckAfterDelay);

        var pending2 = stabilizer.Stabilize(rightNextToTray, taskbarRect, t0.AddMilliseconds(2500));
        Assert.Equal(shiftedLeft.Right, pending2.Bounds.Right);
        Assert.True(pending2.NeedsRecheckAfterDelay);

        var committedRight = stabilizer.Stabilize(rightNextToTray, taskbarRect, t0.AddMilliseconds(2950));
        Assert.Equal(rightNextToTray, committedRight.Bounds);
        Assert.False(committedRight.NeedsRecheckAfterDelay);
    }

    [Theory]
    [InlineData("XamlExplorerHostIslandWindow", "ShellHost.exe", true)]
    [InlineData("Windows.UI.Core.CoreWindow", "ShellExperienceHost.exe", true)]
    [InlineData("SomeNewClass", "ShellHost.exe", true)]
    [InlineData("SomeNewClass", "StartMenuExperienceHost.exe", true)]
    [InlineData("SomeNewClass", "SearchHost.exe", true)]
    [InlineData("NotifyIconOverflowWindow", "explorer.exe", true)]
    [InlineData("Chrome_WidgetWin_1", "chrome.exe", false)]
    [InlineData("CabinetWClass", "explorer.exe", false)]
    public void TaskbarInterop_IsShellFlyoutWindow_DetectsWin11QuickSettingsAndStartFlyoutsAccurately(
        string className,
        string processName,
        bool expected)
    {
        Assert.Equal(expected, TaskbarInterop.IsShellFlyoutWindow(className, processName));
    }

    [Fact]
    public void TaskbarWidgetHost_BlocksHoverOpenWhileContextMenuIsOpen()
    {
        Exception? threadError = null;

        var staThread = new Thread(() =>
        {
            try
            {
                using var host = new TaskbarWidgetHost(System.Windows.Threading.Dispatcher.CurrentDispatcher);
                Assert.True(host.ShouldBlockHoverOpen);
                host.HoverEnabled = true;
                Assert.False(host.ShouldBlockHoverOpen);
                host.HoverEnabled = false;
                Assert.True(host.ShouldBlockHoverOpen);
                host.HoverEnabled = true;
                host.SetContextMenuOpenForTest(true);
                Assert.True(host.ShouldBlockHoverOpen);

                host.SetContextMenuOpenForTest(false);
                Assert.False(host.ShouldBlockHoverOpen);
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
            finally
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)), "STA TaskbarWidgetHost hover-block test timed out.");
        Assert.Null(threadError);
    }

    [Fact]
    public void TaskbarWidgetRenderer_MeasuresCompactWidthCleanlyAcrossDpisAndLongStrings()
    {
        int w100 = TaskbarWidgetRenderer.MeasureWidthPx("45 хв", 1.0);
        int w150 = TaskbarWidgetRenderer.MeasureWidthPx("45 хв", 1.5);
        Assert.True(w150 > w100);

        int clampedLong = TaskbarWidgetRenderer.MeasureWidthPx(new string('W', 100), 1.0);
        Assert.Equal(220, clampedLong);

        int clampedEmpty = TaskbarWidgetRenderer.MeasureWidthPx(string.Empty, 1.0);
        Assert.Equal(56, clampedEmpty);
    }
}
