using System.Globalization;
using System.IO;
using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Services;
using SvitloBar.Resources;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Services;

public sealed class AppCoordinatorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppDataPaths _paths;
    private readonly AppLanguage _initialLanguage = UiStrings.CurrentLanguage;

    public AppCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SvitloBarCoordTests_{Guid.NewGuid():N}");
        _paths = new AppDataPaths(_tempDir);
    }

    public void Dispose()
    {
        // First-run detection changes the process-wide language on non-Ukrainian runners.
        UiStrings.ApplyLanguage(_initialLanguage);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Start_FirstRunEnablesAutostartAndImmediatelyRendersCachedSchedule()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var cacheStore = new FeedCacheStore(_paths);
        var settingsStore = new SettingsStore(_paths);

        var lvivSchedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["1.1"] = new()
            {
                ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(
                    1,
                    (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), 2))
            }
        };

        string cachedJson = TestFeedBuilder.BuildFeedJson(
            dec11,
            dec11.AddDays(1),
            TestFeedBuilder.BuildRegionObject("lvivska-oblast", "Львівська область", "Lviv Region", false, lvivSchedule));

        cacheStore.Save(cachedJson, FakeClock.FromKyivLocal(2026, 12, 11, 18, 0), "\"etag-1\"");

        var clock = new FakeClock(FakeClock.FromKyivLocal(2026, 12, 11, 19, 40));
        var autostart = new FakeAutostartService();
        var host = new FakeStatusHost();
        var feedClient = new FakeFeedClient((_, _) =>
            Task.FromResult(FeedFetchResult.NotModified("\"etag-1\"", clock.UtcNow)));

        AppCoordinator? coordinator = null;
        var polling = new FeedPollingService(
            feedClient,
            cacheStore,
            new ScheduleDiffDetector(),
            () => (IReadOnlyList<LocationProfile>?)coordinator?.CurrentSettings.Profiles ?? Array.Empty<LocationProfile>(),
            clock: clock);

        coordinator = new AppCoordinator(
            settingsStore,
            polling,
            new ScheduleCalculator(clock),
            autostart,
            host,
            uiDispatcher: static a => a(),
            firstRunCulture: CultureInfo.GetCultureInfo("uk-UA"));

        await using (coordinator)
        {
            coordinator.Start(startBackgroundLoops: false);

            // First-run defers Registry autostart and settings persistence until onboarding completes.
            Assert.True(coordinator.NeedsFirstRunSetup);
            Assert.Equal(0, autostart.SetCalls);
            Assert.False(settingsStore.Load().FirstRunCompleted);

            // Host initialized and immediately received cached Outage presentation (19:40 in 19:00–21:00 -> 1h 20m).
            Assert.True(host.Initialized);
            Assert.NotNull(host.LastPresentation);
            Assert.Equal(PowerStatus.Outage, host.LastPresentation.Status);
            Assert.Equal("1 год 20 хв", host.LastPresentation.ShortCountdownText);
            Assert.Contains("Львівська область", host.LastPresentation.TooltipText);

            // Completing first-run setup persists settings, clears onboarding flag, and enables autostart.
            coordinator.ApplySettings(coordinator.CurrentSettings);
            Assert.False(coordinator.NeedsFirstRunSetup);
            Assert.True(autostart.Enabled);
            Assert.Equal(1, autostart.SetCalls);
            Assert.True(settingsStore.Load().FirstRunCompleted);

            // Advancing clock offline and ticking updates countdown without network.
            clock.UtcNow = FakeClock.FromKyivLocal(2026, 12, 11, 20, 15);
            coordinator.RefreshEvaluationAndHost();
            Assert.Equal("45 хв", host.LastPresentation.ShortCountdownText);
        }
    }

    [Fact]
    public async Task Start_SubsequentRunRespectsDisabledAutostartAndForwardsHostEvents()
    {
        var settingsStore = new SettingsStore(_paths);
        var saved = AppSettings.CreateDefault();
        saved.FirstRunCompleted = true;
        saved.AutostartEnabled = false;
        settingsStore.Save(saved);

        var autostart = new FakeAutostartService { Enabled = false };
        var host = new FakeStatusHost();
        var cacheStore = new FeedCacheStore(_paths);
        var feedClient = new FakeFeedClient((_, _) =>
            Task.FromResult(FeedFetchResult.Failed(DateTimeOffset.UtcNow, "offline")));

        var polling = new FeedPollingService(
            feedClient,
            cacheStore,
            new ScheduleDiffDetector(),
            () => saved.Profiles);

        await using var coordinator = new AppCoordinator(
            settingsStore,
            polling,
            new ScheduleCalculator(),
            autostart,
            host,
            uiDispatcher: static a => a());

        bool flyoutTriggered = false;
        bool settingsTriggered = false;
        bool exitTriggered = false;
        coordinator.FlyoutToggleRequested += (_, _) => flyoutTriggered = true;
        coordinator.SettingsOpenRequested += (_, _) => settingsTriggered = true;
        coordinator.ExitRequested += (_, _) => exitTriggered = true;

        coordinator.Start(startBackgroundLoops: false);

        // Must NOT re-enable autostart on subsequent run.
        Assert.False(autostart.Enabled);
        Assert.Equal(0, autostart.SetCalls);

        // Host events propagate cleanly.
        host.RaiseFlyout();
        host.RaiseSettings();
        host.RaiseExit();
        Assert.True(flyoutTriggered);
        Assert.True(settingsTriggered);
        Assert.True(exitTriggered);

        // ApplySettings syncs autostart and persists settings.
        var updated = settingsStore.Load();
        updated.AutostartEnabled = true;
        updated.OutageWarningMinutes = 30;
        coordinator.ApplySettings(updated);

        Assert.True(autostart.Enabled);
        Assert.Equal(30, settingsStore.Load().OutageWarningMinutes);
    }

    private AppCoordinator CreateCoordinator(FakeStatusHost host, FakeAutostartService autostart,
        Action<Action>? dispatch = null)
    {
        var client = new FakeFeedClient((_, _) =>
            Task.FromResult(FeedFetchResult.Failed(DateTimeOffset.UtcNow, "offline")));
        var polling = new FeedPollingService(client, new FeedCacheStore(_paths), new ScheduleDiffDetector(), () => []);
        return new AppCoordinator(new SettingsStore(_paths), polling, new ScheduleCalculator(), autostart, host, dispatch);
    }

    [Fact]
    public async Task QueuedTickAndFeedRefresh_CannotOverwriteMoreRecentSettings()
    {
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        var host = new FakeStatusHost();
        using var coordinator = CreateCoordinator(host, new FakeAutostartService(), queue.Enqueue);
        int publications = 0;
        coordinator.StateChanged += (_, _) => publications++;
        coordinator.Start(startBackgroundLoops: false);
        await Task.WhenAll(Task.Run(coordinator.RefreshEvaluationAndHost), coordinator.RefreshNowAsync());

        var updated = AppSettings.CreateDefault();
        updated.Profiles[0] = updated.Profiles[0] with { RegionId = "kyiv", Label = "New primary" };
        coordinator.ApplySettings(updated);
        Assert.True(queue.Count >= 4);
        // Deliver the newest render first to force a stale dispatcher callback.
        foreach (var action in queue.Reverse())
        {
            action();
        }

        Assert.Equal(1, publications);
        Assert.Equal("kyiv", Assert.Single(coordinator.CurrentSnapshots).Profile.RegionId);
        Assert.Equal("kyiv", coordinator.PrimarySnapshot!.Profile.RegionId);
        Assert.Contains("New primary", host.LastPresentation!.LocationTitle);
        Assert.True(host.LastPresentation.IsOffline);
    }

    [Fact]
    public async Task ClockChange_ReevaluatesImmediatelyAndRefreshesFeed()
    {
        using var coordinator = CreateCoordinator(new FakeStatusHost(), new FakeAutostartService());
        coordinator.Start(startBackgroundLoops: false);
        var offline = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int changes = 0;
        coordinator.StateChanged += (_, _) =>
        {
            Interlocked.Increment(ref changes);
            if (coordinator.IsOffline)
            {
                offline.TrySetResult();
            }
        };

        coordinator.OnClockOrPowerChanged();
        await offline.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ReadingPrimaryAndSavingSettings_DoNotReplacePublishedProfiles()
    {
        var settings = AppSettings.CreateDefault();
        var profiles = settings.Profiles;
        Assert.Same(profiles[0], settings.GetPrimaryProfile());
        Assert.True(new SettingsStore(_paths).TrySave(settings));
        Assert.Same(profiles, settings.Profiles);
    }

    [Fact]
    public void FailedRender_IsRetriedWithoutChangingPresentation()
    {
        var host = new FakeStatusHost { FailNext = true };
        using var coordinator = CreateCoordinator(host, new FakeAutostartService());
        coordinator.Start(startBackgroundLoops: false);
        Assert.Null(host.LastPresentation);
        coordinator.RefreshEvaluationAndHost();
        Assert.NotNull(host.LastPresentation);
    }

    [Fact]
    public void DeferredPresentation_IsRetriedUntilItActuallyRenders()
    {
        var host = new FakeStatusHost { DeferRender = true };
        using var coordinator = CreateCoordinator(host, new FakeAutostartService());
        coordinator.Start(startBackgroundLoops: false);
        coordinator.RefreshEvaluationAndHost();
        Assert.Null(host.LastPresentation);
        Assert.Equal(2, host.Attempts);

        host.DeferRender = false;
        coordinator.RefreshEvaluationAndHost();
        coordinator.RefreshEvaluationAndHost();
        Assert.NotNull(host.LastPresentation);
        Assert.Equal(3, host.Attempts);
    }

    [Fact]
    public void SettingsAndStateCallbacks_RunOutsideEvaluationLock()
    {
        Directory.CreateDirectory(_paths.SettingsFilePath);
        using var coordinator = CreateCoordinator(new FakeStatusHost(), new FakeAutostartService());
        coordinator.Start(startBackgroundLoops: false);
        var gate = typeof(AppCoordinator).GetField("_evaluationGate",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(coordinator)!;
        var callbacks = new List<(string Name, bool Locked)>();
        void Record(string name) => callbacks.Add((name, Monitor.IsEntered(gate)));
        void OnLanguageChanged(object? sender, EventArgs e) => Record("language");
        coordinator.SettingsWriteFailed += (_, _) => Record("write");
        coordinator.StateChanged += (_, _) => Record("state");
        UiStrings.LanguageChanged += OnLanguageChanged;
        try
        {
            var settings = AppSettings.CreateDefault();
            settings.Language = AppLanguage.English;
            coordinator.ApplySettings(settings);
            coordinator.UpdateUiPreferences(!settings.FlyoutPinned, false);

            Assert.Contains(("language", false), callbacks);
            Assert.Contains(("state", false), callbacks);
            Assert.Equal(2, callbacks.Count(c => c.Name == "write"));
            Assert.All(callbacks, callback => Assert.False(callback.Locked, callback.Name));
        }
        finally
        {
            UiStrings.LanguageChanged -= OnLanguageChanged;
            UiStrings.ApplyLanguage(AppLanguage.Ukrainian);
        }
    }

    [Fact]
    public async Task DispatcherShutdown_CleansUpBeforeLateWorkerDisposalAndDrainsRefresh()
    {
        var host = new FakeStatusHost();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new FakeFeedClient(async (_, token) =>
        {
            started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                throw new InvalidOperationException("Expected cancellation.");
            }
            finally
            {
                stopped.TrySetResult();
            }
        });
        var polling = new FeedPollingService(client, new FeedCacheStore(_paths), new ScheduleDiffDetector(), () => []);
        var coordinator = new AppCoordinator(new SettingsStore(_paths), polling, new ScheduleCalculator(),
            new FakeAutostartService(), host);
        var shutdown = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
                coordinator.Start();
                _ = started.Task.ContinueWith(_ => dispatcher.BeginInvokeShutdown(
                    System.Windows.Threading.DispatcherPriority.Normal), TaskScheduler.Default);
                System.Windows.Threading.Dispatcher.Run();
                shutdown.TrySetResult(Environment.CurrentManagedThreadId);
            }
            catch (Exception ex)
            {
                shutdown.TrySetException(ex);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        int owner = await shutdown.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(owner, host.DisposedOn);
        await coordinator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        coordinator.Dispose();
        Assert.True(stopped.Task.IsCompletedSuccessfully);
        Assert.Equal(1, host.DisposeCount);
    }

    [Fact]
    public void CorruptSettings_DoNotReenableAutostartOrReplaceOriginalFile()
    {
        _paths.EnsureDirectoryExists();
        File.WriteAllText(_paths.SettingsFilePath, "{broken");
        var autostart = new FakeAutostartService();
        using var coordinator = CreateCoordinator(new FakeStatusHost(), autostart);
        coordinator.Start(startBackgroundLoops: false);
        Assert.Equal(0, autostart.SetCalls);
        Assert.False(coordinator.CurrentSettings.AutostartEnabled);
        Assert.Equal("{broken", File.ReadAllText(_paths.SettingsFilePath));
    }

    [Fact]
    public void SettingsWriteFailure_KeepsTrayAndSessionPreferencesUsable()
    {
        Directory.CreateDirectory(_paths.SettingsFilePath);
        var host = new FakeStatusHost();
        using var coordinator = CreateCoordinator(host, new FakeAutostartService());
        int failures = 0;
        coordinator.SettingsWriteFailed += (_, _) => failures++;
        coordinator.Start(startBackgroundLoops: false);
        coordinator.ApplySettings(AppSettings.CreateDefault());
        coordinator.UpdateUiPreferences(true, false);
        Assert.NotNull(host.LastPresentation);
        Assert.True(coordinator.CurrentSettings.FlyoutPinned);
        Assert.True(failures >= 2);
    }

    [Fact]
    public async Task AsyncShutdown_FromWorker_DisposesHostOnOwningDispatcher()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            try
            {
                var host = new FakeStatusHost();
                var coordinator = CreateCoordinator(host, new FakeAutostartService());
                coordinator.Start();
                int owner = Environment.CurrentManagedThreadId;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await coordinator.DisposeAsync();
                        Assert.Equal(owner, host.DisposedOn);
                        finished.TrySetResult();
                    }
                    catch (Exception ex)
                    {
                        finished.TrySetException(ex);
                    }
                    finally
                    {
                        dispatcher.BeginInvokeShutdown(System.Windows.Threading.DispatcherPriority.Normal);
                    }
                });
                System.Windows.Threading.Dispatcher.Run();
            }
            catch (Exception ex)
            {
                finished.TrySetException(ex);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class FakeAutostartService : IAutostartService
    {
        public bool Enabled { get; set; }
        public int SetCalls { get; private set; }

        public bool IsEnabled() => Enabled;

        public void SetEnabled(bool enabled)
        {
            Enabled = enabled;
            SetCalls++;
        }
    }

    private sealed class FakeStatusHost : IStatusHost
    {
        public event EventHandler? FlyoutRequested;
        public event EventHandler? RefreshRequested;
        public event EventHandler? SettingsRequested;
        public event EventHandler? ExitRequested;

        public bool Initialized { get; private set; }
        public HostStatusPresentation? LastPresentation { get; private set; }

        public void Initialize() => Initialized = true;

        public int DisposedOn { get; private set; }
        public bool FailNext { get; set; }
        public bool DeferRender { get; set; }
        public int Attempts { get; private set; }

        public bool TryUpdateStatus(HostStatusPresentation presentation)
        {
            Attempts++;
            if (DeferRender)
            {
                return false;
            }

            UpdateStatus(presentation);
            return true;
        }

        public void UpdateStatus(HostStatusPresentation presentation)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new InvalidOperationException("Simulated host failure.");
            }

            LastPresentation = presentation;
        }

        public Rect GetAnchorBounds() => new(0, 0, 32, 32);

        public void RaiseFlyout() => FlyoutRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseRefresh() => RefreshRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

        public int DisposeCount { get; private set; }
        public void Dispose()
        {
            DisposeCount++;
            DisposedOn = Environment.CurrentManagedThreadId;
        }
    }

    private sealed class FakeFeedClient(
        Func<string?, CancellationToken, Task<FeedFetchResult>> handler) : IFeedClient
    {
        public Task<FeedFetchResult> FetchAsync(string? currentETag = null, CancellationToken cancellationToken = default) =>
            handler(currentETag, cancellationToken);
    }
}
