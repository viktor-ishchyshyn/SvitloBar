using System.Net.Http;
using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Services;

namespace SvitloBar;

/// <summary>
/// Application entry point with single-instance protection, explicit background shutdown,
/// and composition root wiring Core, Services, and Stage 1 TrayIconHost.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\SvitloBar_SingleInstance_Mutex";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private HttpClient? _httpClient;
    private AppCoordinator? _coordinator;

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

        _coordinator = new AppCoordinator(
            settingsStore,
            pollingService,
            calculator,
            autostartService,
            trayHost,
            uiDispatcher: action =>
            {
                if (Dispatcher.CheckAccess())
                {
                    action();
                }
                else
                {
                    _ = Dispatcher.InvokeAsync(action);
                }
            });

        _coordinator.ExitRequested += (_, _) => _ = Dispatcher.InvokeAsync(() => Shutdown(0));
        _coordinator.Start();
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        _coordinator = null;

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
}
