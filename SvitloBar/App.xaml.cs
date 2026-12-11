using System.Net.Http;
using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Services;
using SvitloBar.UI;
using SvitloBar.UI.ViewModels;

namespace SvitloBar;

/// <summary>
/// Application entry point with single-instance protection, explicit background shutdown,
/// and composition root wiring Core, Services (including Toast &amp; sound alerts), Stage 1 TrayIconHost,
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
    private FlyoutViewModel? _flyoutViewModel;
    private FlyoutWindow? _flyoutWindow;
    private SettingsViewModel? _settingsViewModel;
    private SettingsWindow? _settingsWindow;

    /// <summary>
    /// Exposes the active application coordinator for UI windows added in subsequent phases.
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
        var trayHost = new TrayIconHost();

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
            trayHost,
            uiDispatcher: InvokeOnUiThread,
            alertScheduler: _alertScheduler);

        _flyoutViewModel = new FlyoutViewModel(
            refreshAction: () => _coordinator is { } coordinator ? coordinator.RefreshNowAsync() : Task.CompletedTask,
            persistUiPreferences: (pinned, expanded) => _coordinator?.UpdateUiPreferences(pinned, expanded));

        _flyoutViewModel.SettingsRequested += OnSettingsOpenRequested;

        _coordinator.StateChanged += (_, _) => SyncFlyoutState();
        _coordinator.FlyoutToggleRequested += (_, _) => InvokeOnUiThread(ToggleFlyoutWindow);
        _coordinator.SettingsOpenRequested += OnSettingsOpenRequested;
        _coordinator.ExitRequested += (_, _) => InvokeOnUiThread(() => Shutdown(0));

        _coordinator.Start();
        SyncFlyoutState();
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.ForceClose();
            _settingsWindow = null;
            _settingsViewModel = null;
        }

        if (_flyoutWindow is not null)
        {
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

        base.OnExit(e);
    }

    private void SyncFlyoutState()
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

            _flyoutViewModel.UpdateState(
                _coordinator.CurrentSnapshots,
                _coordinator.CurrentSettings,
                _coordinator.IsOffline,
                _coordinator.LastUpdatedUtc);

            _settingsViewModel?.RefreshAvailableRegions(_coordinator.CurrentFeed);
        });
    }

    private void ToggleFlyoutWindow()
    {
        if (_flyoutViewModel is null)
        {
            return;
        }

        _flyoutWindow ??= new FlyoutWindow(_flyoutViewModel);
        _flyoutWindow.ToggleVisibility();
    }

    private void OnNotificationActivated(object? sender, EventArgs e)
    {
        InvokeOnUiThread(() =>
        {
            if (_flyoutViewModel is null)
            {
                return;
            }

            _flyoutWindow ??= new FlyoutWindow(_flyoutViewModel);
            _flyoutWindow.ShowFlyout();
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
            saveSettingsAction: updated => _coordinator?.ApplySettings(updated),
            testNotificationAction: (soundEnabled, customSoundPath) =>
                _alertScheduler?.SendTestNotification(soundEnabled, customSoundPath),
            browseSoundFileAction: () => SettingsWindow.BrowseForSoundFile(_settingsWindow));

        _settingsWindow = new SettingsWindow(_settingsViewModel);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _settingsViewModel = null;
        };

        _settingsWindow.Show();
        _settingsWindow.Activate();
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
