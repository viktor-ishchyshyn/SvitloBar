using System.IO;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Storage;
using SvitloBar.Services;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Services;

public sealed class FeedPollingServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FeedCacheStore _cacheStore;
    private readonly LocationProfile _lviv11 = new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Label = "Home",
        RegionId = "lvivska-oblast",
        GroupId = "1.1",
        IsPrimary = true
    };

    public FeedPollingServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SvitloBarPollingTests_{Guid.NewGuid():N}");
        _cacheStore = new FeedCacheStore(new AppDataPaths(_tempDir));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static string CreateLvivFeedJson(DateOnly date, bool hasEveningOutage)
    {
        var overrides = hasEveningOutage
            ? new[] { (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), (object?)2) }
            : Array.Empty<(int, int, object?)>();

        var schedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["1.1"] = new()
            {
                [date.ToString("yyyy-MM-dd")] = TestFeedBuilder.BuildSlotsMap(1, overrides)
            }
        };

        return TestFeedBuilder.BuildFeedJson(
            date,
            date.AddDays(1),
            TestFeedBuilder.BuildRegionObject("lvivska-oblast", "Львівська область", "Lviv Region", false, schedule));
    }

    [Fact]
    public void DefaultPollInterval_IsFiveMinutes()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), FeedPollingService.DefaultPollInterval);
    }

    [Fact]
    public async Task RefreshNowAsync_UpdatedNotModifiedAndOfflineFallback_HandlesFullLifecycle()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var t0 = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddMinutes(10);
        var t2 = t0.AddMinutes(20);
        var t3 = t0.AddMinutes(30);

        string jsonV1 = CreateLvivFeedJson(dec11, hasEveningOutage: false);
        string jsonV2 = CreateLvivFeedJson(dec11, hasEveningOutage: true);

        // Seed cache before service initializes.
        _cacheStore.Save(jsonV1, t0, "\"v1\"");

        int step = 0;
        var stubClient = new DelegateFeedClient((etag, _) =>
        {
            step++;
            return step switch
            {
                1 => Task.FromResult(
                    etag == "\"v1\""
                        ? FeedFetchResult.NotModified("\"v1\"", t1)
                        : FeedFetchResult.Failed(t1, "Unexpected ETag")),
                2 => Task.FromResult(FeedFetchResult.Updated(jsonV2, "\"v2\"", t2)),
                _ => Task.FromResult(FeedFetchResult.Failed(t3, "Network unreachable"))
            };
        });

        await using var service = new FeedPollingService(
            stubClient,
            _cacheStore,
            new ScheduleDiffDetector(),
            () => [_lviv11]);

        // 1. Synchronous startup cache load.
        var initialFeed = service.InitializeFromCache();
        Assert.NotNull(initialFeed);
        Assert.Equal("\"v1\"", service.CurrentETag);

        // 2. HTTP 304 Not Modified updates timestamp and remains online with zero changes.
        var outcome304 = await service.RefreshNowAsync();
        Assert.Equal(FeedFetchStatus.NotModified, outcome304.FetchStatus);
        Assert.False(outcome304.IsOffline);
        Assert.Empty(outcome304.Changes);
        Assert.Equal(t1, service.CurrentFeed!.FetchedAtUtc);

        // 3. HTTP 200 Updated persists new feed and emits watched-profile schedule diff.
        var outcome200 = await service.RefreshNowAsync();
        Assert.Equal(FeedFetchStatus.Updated, outcome200.FetchStatus);
        Assert.False(outcome200.IsOffline);
        Assert.Equal("\"v2\"", service.CurrentETag);
        var change = Assert.Single(outcome200.Changes);
        Assert.Equal(ScheduleChangeKind.TodayScheduleChanged, change.ChangeKind);

        // 4. Network failure preserves cached v2 feed and marks offline cleanly.
        var outcomeFail = await service.RefreshNowAsync();
        Assert.Equal(FeedFetchStatus.Failed, outcomeFail.FetchStatus);
        Assert.True(outcomeFail.IsOffline);
        Assert.True(service.IsOffline);
        Assert.NotNull(service.CurrentFeed);
        Assert.Equal(t2, service.CurrentFeed!.FetchedAtUtc);
    }

    [Fact]
    public async Task RefreshNowAsync_ConcurrentCalls_CoalesceIntoSingleHttpRequest()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int callCount = 0;

        var stubClient = new DelegateFeedClient(async (_, _) =>
        {
            Interlocked.Increment(ref callCount);
            await gate.Task;
            return FeedFetchResult.Updated(
                CreateLvivFeedJson(dec11, hasEveningOutage: false),
                "\"etag-shared\"",
                new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
        });

        await using var service = new FeedPollingService(
            stubClient,
            _cacheStore,
            new ScheduleDiffDetector(),
            () => [_lviv11]);

        var tasks = Enumerable.Range(0, 5)
            .Select(_ => service.RefreshNowAsync())
            .ToArray();

        gate.SetResult();
        var outcomes = await Task.WhenAll(tasks);

        Assert.Equal(1, callCount);
        Assert.All(outcomes, o => Assert.Equal(FeedFetchStatus.Updated, o.FetchStatus));
    }

    [Fact]
    public async Task Start_BackgroundPollingLoop_TriggersInitialAndPeriodicTicks()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        int fetchCount = 0;
        var reachedMultipleTicks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var stubClient = new DelegateFeedClient((_, _) =>
        {
            if (Interlocked.Increment(ref fetchCount) >= 2)
            {
                reachedMultipleTicks.TrySetResult();
            }

            return Task.FromResult(FeedFetchResult.Updated(
                CreateLvivFeedJson(dec11, hasEveningOutage: false),
                "\"etag-1\"",
                DateTimeOffset.UtcNow));
        });

        await using var service = new FeedPollingService(
            stubClient,
            _cacheStore,
            new ScheduleDiffDetector(),
            () => [_lviv11],
            pollInterval: TimeSpan.FromMilliseconds(30));

        service.Start(runImmediateRefresh: true);

        var completed = await Task.WhenAny(reachedMultipleTicks.Task, Task.Delay(TimeSpan.FromSeconds(3)));
        Assert.Same(reachedMultipleTicks.Task, completed);
        Assert.True(fetchCount >= 2);
    }

    [Fact]
    public async Task UnwritableCache_PublishesOnlineFeedAndRetriesWithoutValidator()
    {
        var paths = new AppDataPaths(_tempDir);
        Directory.CreateDirectory(paths.FeedCacheFilePath);
        string json = CreateLvivFeedJson(new DateOnly(2026, 12, 11), true);
        var client = new DelegateFeedClient((_, _) =>
            Task.FromResult(FeedFetchResult.Updated(json, "new", DateTimeOffset.UtcNow)));
        await using var service = new FeedPollingService(client, _cacheStore, new ScheduleDiffDetector(), () => [_lviv11]);
        var outcome = await service.RefreshNowAsync();
        Assert.False(outcome.IsOffline);
        Assert.Equal(FeedFetchStatus.Updated, outcome.FetchStatus);
        Assert.NotNull(service.CurrentFeed);
        Assert.Null(service.CurrentETag);
    }

    [Fact]
    public async Task DisposeAsync_CancelsAndWaitsForManualRefreshEvenWithoutPollingLoop()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new DelegateFeedClient(async (_, token) =>
        {
            using var registration = token.Register(() => cancelled.TrySetResult());
            started.SetResult();
            await drain.Task.WaitAsync(TimeSpan.FromSeconds(5));
            token.ThrowIfCancellationRequested();
            return FeedFetchResult.Failed(DateTimeOffset.UtcNow, "unexpected");
        });

        await using var service = new FeedPollingService(client, _cacheStore, new ScheduleDiffDetector(), () => []);
        var refresh = service.RefreshNowAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var shutdown = service.DisposeAsync().AsTask();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(shutdown.IsCompleted);
        drain.SetResult();
        await shutdown.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.RefreshNowAsync());
    }

    private sealed class DelegateFeedClient(
        Func<string?, CancellationToken, Task<FeedFetchResult>> handler) : IFeedClient
    {
        public Task<FeedFetchResult> FetchAsync(string? currentETag = null, CancellationToken cancellationToken = default) =>
            handler(currentETag, cancellationToken);
    }
}
