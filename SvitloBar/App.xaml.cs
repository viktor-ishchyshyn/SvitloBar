using Microsoft.Win32;
using System.Diagnostics;
using System.Windows.Threading;
using System.Net.Http;
using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Hosts.Win32;
using SvitloBar.Resources;
using SvitloBar.Services;
using SvitloBar.UI;
using SvitloBar.UI.Theming;
using SvitloBar.UI.ViewModels;

namespace SvitloBar;

/// <summary>
/// Application entry point with single-instance protection, explicit background shutdown,
/// lazy flyout state synchronization, idle memory trimming, and composition root wiring Core,
/// Services (Toast &amp; sound alerts), Stage 1/2 hosts (<see cref="StatusHostManager"/>),
/// the Windows 11 Acrylic Flyout, and the Settings window.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\SvitloBar_SingleInstance_Mutex";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private HttpClient? _httpClient;
    private NotificationService? _notificationService;
    private SoundService? _soundService;
    private OutageAlertScheduler? _alertScheduler;
    private AppCoordinator? _coordinator;
    private MemoryTrimmer? _memoryTrimmer;
    private DispatcherTimer? _warmupTimer;
    private GlobalHotkeyService? _hotkey;
    private UpdateViewModel? _updates;
    private VerifiedUpdate? _pendingUpdate;
    private FlyoutViewModel? _flyoutViewModel;
    private FlyoutWindow? _flyoutWindow;
    private SettingsViewModel? _settingsViewModel;
    private SettingsWindow? _settingsWindow;
    private FirstRunViewModel? _firstRunViewModel;
    private FirstRunWindow? _firstRunWindow;
    private bool _showFlyoutAfterFirstRun;
    private bool _flyoutStateDirty = true;

    /// <summary>
    /// Exposes the active application coordinator for UI windows.
    /// </summary>
    internal AppCoordinator? Coordinator => _coordinator;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out _ownsMutex);

        if (!_ownsMutex)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            Shutdown(0);
            return;
        }

        base.OnStartup(e);

        _memoryTrimmer = new MemoryTrimmer(Dispatcher, IsUiIdle);

        var paths = new AppDataPaths();
        var settingsStore = new SettingsStore(paths);
        var parser = new ScheduleFeedParser();
        var cacheStore = new FeedCacheStore(paths, parser);
        var diffDetector = new ScheduleDiffDetector();
        var calculator = new ScheduleCalculator(SystemClock.Instance);

        _httpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        var feedClient = new FeedClient(_httpClient);
        var pollingService = new FeedPollingService(
            feedClient,
            cacheStore,
            diffDetector,
            watchedProfilesProvider: () =>
                (IReadOnlyList<LocationProfile>?)_coordinator?.CurrentSettings.Profiles ?? Array.Empty<LocationProfile>());

        var autostartService = new AutostartService();
        var hostManager = new StatusHostManager();

        _notificationService = new NotificationService(paths);
        _notificationService.Initialize();
        _notificationService.NotificationActivated += OnNotificationActivated;

        _soundService = new SoundService(paths, uiDispatcher: InvokeOnUiThread);
        _alertScheduler = new OutageAlertScheduler(_notificationService, _soundService);

        _coordinator = new AppCoordinator(
            settingsStore,
            pollingService,
            calculator,
            autostartService,
            hostManager,
            uiDispatcher: InvokeOnUiThread,
            alertScheduler: _alertScheduler);

        _updates = new UpdateViewModel(new GitHubReleaseClient(), ConfirmUpdate);
        _flyoutViewModel = new FlyoutViewModel(
            refreshAction: () => _coordinator is { } coordinator ? coordinator.RefreshNowAsync() : Task.CompletedTask,
            persistUiPreferences: (pinned, expanded) => _coordinator?.UpdateUiPreferences(pinned, expanded))
        {
            Updates = _updates,
            OpenUpdatesCommand = new RelayCommand(() =>
            {
                OpenOrActivateSettingsWindow();
                _settingsWindow?.ShowUpdates();
            })
        };

        _flyoutViewModel.SettingsRequested += OnSettingsOpenRequested;

        _coordinator.StateChanged += (_, _) => OnCoordinatorStateChanged();
        _coordinator.FlyoutToggleRequested += (_, _) => InvokeOnUiThread(ToggleFlyoutWindow);
        _coordinator.FlyoutHoverEntered += (_, _) => InvokeOnUiThread(NotifyFlyoutHostHoverEnter);
        _coordinator.FlyoutHoverOpenRequested += (_, _) => InvokeOnUiThread(ShowFlyoutFromHover);
        _coordinator.FlyoutHoverLeaveRequested += (_, _) => InvokeOnUiThread(NotifyFlyoutHostHoverLeave);
        _coordinator.FlyoutDismissRequested += (_, _) => InvokeOnUiThread(DismissFlyoutImmediately);
        _coordinator.SettingsOpenRequested += OnSettingsOpenRequested;
        _coordinator.ExitRequested += (_, _) => InvokeOnUiThread(() => Shutdown(0));

        _coordinator.SettingsWriteFailed += OnSettingsWriteFailed;
        _coordinator.Start();
        _hotkey = new GlobalHotkeyService(ToggleFlyoutWindow);
        _hotkey.TryApply(_coordinator.CurrentSettings.Shortcut);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;

        ThemeManager.ThemeChanged += OnThemeChanged;
        ThemeManager.Initialize(_coordinator.CurrentSettings.ThemeMode);
        UiStrings.LanguageChanged += OnLanguageChanged;

        if (_coordinator.NeedsFirstRunSetup)
        {
            OpenFirstRunWindow();
        }
        else
        {
            ScheduleFlyoutWarmup();
            _updates.SetAutomaticChecks(_coordinator.CurrentSettings.AutomaticUpdateChecks);
        }
    }

    private bool ConfirmUpdate(VerifiedUpdate package, Version version)
    {
        if (_settingsWindow is not { IsVisible: true } owner || _settingsViewModel is null)
        {
            return false;
        }

        if (_settingsViewModel.HasUnsavedChanges)
        {
            MessageBox.Show(owner, UiStrings.Get("UpdateUnsaved"), UiStrings.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (MessageBox.Show(owner, UiStrings.Format("UpdateConfirm", version), UiStrings.AppName,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return false;
        }

        _pendingUpdate = package;
        Shutdown(0);
        return true;
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        if (_coordinator is not null)
        {
            _coordinator.SettingsWriteFailed -= OnSettingsWriteFailed;
        }

        UiStrings.LanguageChanged -= OnLanguageChanged;
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.Shutdown();

        _updates?.Dispose();
        _updates = null;
        _hotkey?.Dispose();
        _hotkey = null;
        CancelFlyoutWarmup();
        _memoryTrimmer?.Dispose();
        _memoryTrimmer = null;

        if (_firstRunWindow is not null)
        {
            _firstRunWindow.Closed -= OnFirstRunWindowClosed;
            _firstRunWindow.ForceClose();
            _firstRunWindow = null;
            _firstRunViewModel = null;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.ForceClose();
            _settingsWindow = null;
            _settingsViewModel = null;
        }

        if (_flyoutWindow is not null)
        {
            _flyoutWindow.FlyoutHidden -= OnFlyoutHidden;
            _flyoutWindow.ForceClose();
            _flyoutWindow = null;
        }

        if (_flyoutViewModel is not null)
        {
            _flyoutViewModel.SettingsRequested -= OnSettingsOpenRequested;
            _flyoutViewModel = null;
        }

        if (_notificationService is not null)
        {
            _notificationService.NotificationActivated -= OnNotificationActivated;
            _notificationService = null;
        }

        _coordinator?.Dispose();
        _coordinator = null;

        _soundService?.Dispose();
        _soundService = null;
        _alertScheduler = null;

        _httpClient?.Dispose();
        _httpClient = null;

        if (_singleInstanceMutex is not null)
        {
            if (_ownsMutex)
            {
                _singleInstanceMutex.ReleaseMutex();
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        if (_pendingUpdate is { } update)
        {
            using (update)
            {
                try
                {
                    update.Start();
                }
                catch (Exception ex)
                {
                    Trace.TraceError("Unable to launch update: {0}", ex.Message);
                    MessageBox.Show(UiStrings.Get("UpdateLaunchFailed"), UiStrings.AppName,
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        base.OnExit(e);
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            OnTimeChanged(sender, e);
        }
    }

    private void OnTimeChanged(object? sender, EventArgs e) =>
        InvokeOnUiThread(() => _coordinator?.OnClockOrPowerChanged());

    private void OnSettingsWriteFailed(object? sender, EventArgs e) =>
        MessageBox.Show(UiStrings.SettingsWriteFailed, UiStrings.AppName,
            MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OnCoordinatorStateChanged()
    {
        if (_coordinator is null || _flyoutViewModel is null)
        {
            return;
        }

        InvokeOnUiThread(() =>
        {
            if (_coordinator is null || _flyoutViewModel is null)
            {
                return;
            }

            _firstRunViewModel?.UpdateFromFeedState(_coordinator.CurrentFeed, _coordinator.IsOffline);
            _settingsViewModel?.RefreshFeedIfChanged(_coordinator.CurrentFeed);

            // Avoid rebuilding 96+ WPF timeline visuals inside a hidden flyout every 30 seconds;
            // defer state sync until the flyout is actually visible or about to open.
            if (_flyoutWindow is { IsVisible: true })
            {
                ApplyFlyoutStateNow();
            }
            else
            {
                _flyoutStateDirty = true;
            }
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        InvokeOnUiThread(() =>
        {
            _flyoutStateDirty = true;
            if (_flyoutWindow is { IsVisible: true })
            {
                ApplyFlyoutStateNow();
            }
        });
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        InvokeOnUiThread(() =>
        {
            _flyoutStateDirty = true;
            if (_flyoutWindow is { IsVisible: true })
            {
                ApplyFlyoutStateNow();
            }
        });
    }

    private void EnsureFlyoutStateSynced()
    {
        if (_flyoutStateDirty)
        {
            ApplyFlyoutStateNow();
        }
    }

    private void ApplyFlyoutStateNow()
    {
        if (_coordinator is null || _flyoutViewModel is null)
        {
            return;
        }

        _flyoutViewModel.UpdateState(
            _coordinator.CurrentSnapshots,
            _coordinator.CurrentSettings,
            _coordinator.IsOffline,
            _coordinator.LastUpdatedUtc);
        _flyoutStateDirty = false;
    }

    private void ScheduleFlyoutWarmup()
    {
        if (_flyoutWindow is not null || _warmupTimer is not null || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _warmupTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(6)
        };
        _warmupTimer.Tick += OnFlyoutWarmup;
        _warmupTimer.Start();
    }

    private void CancelFlyoutWarmup()
    {
        if (_warmupTimer is null)
        {
            return;
        }

        _warmupTimer.Stop();
        _warmupTimer.Tick -= OnFlyoutWarmup;
        _warmupTimer = null;
    }

    private void OnFlyoutWarmup(object? sender, EventArgs e)
    {
        CancelFlyoutWarmup();
        if (_flyoutWindow is not null || _flyoutViewModel is null || !IsUiIdle() || Dispatcher.HasShutdownStarted)
        {
            return;
        }

        try
        {
            EnsureFlyoutStateSynced();
            EnsureFlyoutWindow().PrepareHidden();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Flyout preparation failed: {0}", ex);
            if (_flyoutWindow is { IsVisible: false } window)
            {
                _flyoutWindow = null;
                window.FlyoutHidden -= OnFlyoutHidden;
                window.ForceClose();
            }
        }

        ScheduleIdleMemoryTrimIfUiHidden();
    }

    private FlyoutWindow EnsureFlyoutWindow()
    {
        CancelFlyoutWarmup();
        if (_flyoutWindow is null)
        {
            _flyoutWindow = new FlyoutWindow(_flyoutViewModel!);
            _flyoutWindow.FlyoutHidden += OnFlyoutHidden;
        }

        return _flyoutWindow;
    }

    private void ToggleFlyoutWindow()
    {
        if (_flyoutViewModel is null)
        {
            return;
        }

        _memoryTrimmer?.CancelScheduledTrim();
        EnsureFlyoutStateSynced();

        FlyoutWindow flyout = EnsureFlyoutWindow();
        Func<bool>? isCursorOverHost = _coordinator is not null ? _coordinator.IsCursorOverHost : null;
        flyout.ToggleVisibility(_coordinator?.GetHostAnchorBounds(), isCursorOverHost);
    }

    private void NotifyFlyoutHostHoverEnter()
    {
        _flyoutWindow?.NotifyHostHoverEnter();
    }

    private void ShowFlyoutFromHover()
    {
        if (_flyoutViewModel is null || _coordinator is null)
        {
            return;
        }

        _memoryTrimmer?.CancelScheduledTrim();
        EnsureFlyoutStateSynced();

        FlyoutWindow flyout = EnsureFlyoutWindow();
        flyout.ShowFromHover(_coordinator.GetHostAnchorBounds(), _coordinator.IsCursorOverHost);
    }

    private void NotifyFlyoutHostHoverLeave()
    {
        _flyoutWindow?.NotifyHostHoverLeave();
    }

    private void DismissFlyoutImmediately()
    {
        _flyoutWindow?.HideFlyout();
    }

    private void OnFlyoutHidden(object? sender, EventArgs e)
    {
        ScheduleIdleMemoryTrimIfUiHidden();
    }

    private void OnNotificationActivated(object? sender, EventArgs e)
    {
        InvokeOnUiThread(() =>
        {
            if (_flyoutViewModel is null)
            {
                return;
            }

            _memoryTrimmer?.CancelScheduledTrim();
            EnsureFlyoutStateSynced();

            FlyoutWindow flyout = EnsureFlyoutWindow();
            flyout.ShowFlyout(_coordinator?.GetHostAnchorBounds());
        });
    }

    private void OnSettingsOpenRequested(object? sender, EventArgs e)
    {
        InvokeOnUiThread(OpenOrActivateSettingsWindow);
    }

    private void OpenOrActivateSettingsWindow()
    {
        if (_coordinator is null)
        {
            return;
        }

        _memoryTrimmer?.CancelScheduledTrim();

        if (_settingsWindow is not null && _settingsWindow.IsLoaded)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Show();
            _settingsWindow.Activate();
            _settingsWindow.Focus();
            return;
        }

        _settingsViewModel = new SettingsViewModel(
            currentSettings: _coordinator.CurrentSettings,
            currentFeed: _coordinator.CurrentFeed,
            saveSettingsAction: updated =>
            {
                _coordinator?.ApplySettings(updated);
                _updates?.SetAutomaticChecks(updated.AutomaticUpdateChecks);
            },
            testNotificationAction: (soundEnabled, customSoundPath) =>
                _alertScheduler?.SendTestNotification(soundEnabled, customSoundPath),
            browseSoundFileAction: () => SettingsWindow.BrowseForSoundFile(_settingsWindow),
            previewThemeAction: mode => ThemeManager.ApplyTheme(mode),
            previewLanguageAction: lang => UiStrings.ApplyLanguage(lang),
            tryApplyShortcut: shortcut => _hotkey?.TryApply(shortcut) == true,
            shortcutUnavailable: _coordinator.CurrentSettings.Shortcut.Enabled && _hotkey?.IsRegistered != true)
        {
            Updates = _updates
        };

        _settingsWindow = new SettingsWindow(_settingsViewModel);
        _settingsWindow.Closed += OnSettingsWindowClosed;

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (_firstRunWindow is not null)
        {
            _firstRunWindow.Closed -= OnFirstRunWindowClosed;
            _firstRunWindow.ForceClose();
            _firstRunWindow = null;
            _firstRunViewModel = null;
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
        }

        _updates?.CancelDownload();
        _settingsViewModel = null;
        if (_coordinator is not null)
        {
            ThemeManager.ApplyTheme(_coordinator.CurrentSettings.ThemeMode);
            if (UiStrings.CurrentLanguage != _coordinator.CurrentSettings.Language)
            {
                UiStrings.ApplyLanguage(_coordinator.CurrentSettings.Language);
            }
        }
        ScheduleIdleMemoryTrimIfUiHidden();
        ScheduleFlyoutWarmup();
    }

    private void OpenFirstRunWindow()
    {
        if (_coordinator is null)
        {
            return;
        }

        _memoryTrimmer?.CancelScheduledTrim();
        _showFlyoutAfterFirstRun = false;

        _firstRunViewModel = new FirstRunViewModel(
            initialSettings: _coordinator.CurrentSettings,
            initialFeed: _coordinator.CurrentFeed,
            initialIsOffline: _coordinator.IsOffline,
            isWindows11: DwmWindowHelper.IsWindows11,
            completeSetupAction: OnFirstRunCompleted,
            refreshFeedAction: () => _coordinator is { } coordinator ? coordinator.RefreshNowAsync() : Task.CompletedTask,
            previewThemeAction: mode => ThemeManager.ApplyTheme(mode),
            previewLanguageAction: lang => UiStrings.ApplyLanguage(lang));

        _firstRunWindow = new FirstRunWindow(_firstRunViewModel);
        _firstRunWindow.Closed += OnFirstRunWindowClosed;
        _firstRunWindow.Show();
        _firstRunWindow.Activate();
    }

    private void OnFirstRunCompleted(AppSettings settings, bool completedByUser)
    {
        _showFlyoutAfterFirstRun = completedByUser;
        _coordinator?.ApplySettings(settings);
        _hotkey?.TryApply(settings.Shortcut);
        _updates?.SetAutomaticChecks(settings.AutomaticUpdateChecks);
        ThemeManager.ApplyTheme(settings.ThemeMode);
        if (UiStrings.CurrentLanguage != settings.Language)
        {
            UiStrings.ApplyLanguage(settings.Language);
        }
    }

    private void OnFirstRunWindowClosed(object? sender, EventArgs e)
    {
        if (_firstRunWindow is not null)
        {
            _firstRunWindow.Closed -= OnFirstRunWindowClosed;
            _firstRunWindow = null;
        }

        _firstRunViewModel = null;

        if (_showFlyoutAfterFirstRun)
        {
            _showFlyoutAfterFirstRun = false;
            _ = Dispatcher.InvokeAsync(ShowFlyoutAnchored, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        else
        {
            ScheduleFlyoutWarmup();
        }
    }

    private void ShowFlyoutAnchored()
    {
        if (_flyoutViewModel is null || _coordinator is null)
        {
            return;
        }

        _memoryTrimmer?.CancelScheduledTrim();
        EnsureFlyoutStateSynced();

        FlyoutWindow flyout = EnsureFlyoutWindow();
        flyout.ShowFlyout(_coordinator.GetHostAnchorBounds(), _coordinator.IsCursorOverHost);
    }

    private bool IsUiIdle() =>
        (_firstRunWindow is null || !_firstRunWindow.IsVisible) &&
        (_flyoutWindow is null || !_flyoutWindow.IsVisible) &&
        (_settingsWindow is null || !_settingsWindow.IsVisible);

    private void ScheduleIdleMemoryTrimIfUiHidden()
    {
        if (IsUiIdle())
        {
            _memoryTrimmer?.ScheduleIdleTrim();
        }
    }

    private void InvokeOnUiThread(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _ = Dispatcher.InvokeAsync(action);
        }
    }
}
