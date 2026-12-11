using System.IO;
using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Services;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Services;

public sealed class AppCoordinatorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppDataPaths _paths;

    public AppCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SvitloBarCoordTests_{Guid.NewGuid():N}");
        _paths = new AppDataPaths(_tempDir);
    }

    public void Dispose()
    {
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
            uiDispatcher: static a => a());

        await using (coordinator)
        {
            coordinator.Start(startBackgroundLoops: false);

            // First-run autostart bootstrap applied and persisted.
            Assert.True(autostart.Enabled);
            Assert.Equal(1, autostart.SetCalls);
            Assert.True(settingsStore.Load().FirstRunCompleted);

            // Host initialized and immediately received cached Outage presentation (19:40 in 19:00–21:00 -> 1h 20m).
            Assert.True(host.Initialized);
            Assert.NotNull(host.LastPresentation);
            Assert.Equal(PowerStatus.Outage, host.LastPresentation.Status);
            Assert.Equal("1 год 20 хв", host.LastPresentation.ShortCountdownText);
            Assert.Contains("Львівська область", host.LastPresentation.TooltipText);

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

        public void UpdateStatus(HostStatusPresentation presentation) => LastPresentation = presentation;

        public Rect GetAnchorBounds() => new(0, 0, 32, 32);

        public void RaiseFlyout() => FlyoutRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseRefresh() => RefreshRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);
        public void RaiseExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
        }
    }

    private sealed class FakeFeedClient(
        Func<string?, CancellationToken, Task<FeedFetchResult>> handler) : IFeedClient
    {
        public Task<FeedFetchResult> FetchAsync(string? currentETag = null, CancellationToken cancellationToken = default) =>
            handler(currentETag, cancellationToken);
    }
}
