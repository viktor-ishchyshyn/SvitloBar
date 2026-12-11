using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;

namespace SvitloBar.Services;

/// <summary>
/// Manages periodic 10-minute background polling, coalesced manual refreshes, atomic cache persistence,
/// offline fallback, and watched-profile diff detection.
/// </summary>
public sealed class FeedPollingService : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Default background refresh interval (10 minutes per <c>SPEC.md</c>).
    /// </summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMinutes(10);

    private readonly IFeedClient _feedClient;
    private readonly FeedCacheStore _cacheStore;
    private readonly ScheduleDiffDetector _diffDetector;
    private readonly Func<IReadOnlyList<LocationProfile>> _watchedProfilesProvider;
    private readonly TimeSpan _pollInterval;
    private readonly IClock _clock;

    private readonly object _syncRoot = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private Task? _pollingLoopTask;
    private Task<FeedRefreshOutcome>? _inFlightRefresh;
    private bool _disposed;

    /// <summary>
    /// Raised after every completed refresh attempt (updated, not modified, or offline failure).
    /// </summary>
    public event EventHandler<FeedRefreshOutcome>? FeedUpdated;

    /// <summary>
    /// Latest valid parsed schedule feed (either from cache or network).
    /// </summary>
    public ScheduleFeed? CurrentFeed { get; private set; }

    /// <summary>
    /// Latest HTTP ETag associated with <see cref="CurrentFeed"/>.
    /// </summary>
    public string? CurrentETag { get; private set; }

    /// <summary>
    /// Indicates whether the most recent refresh failed and cached offline data is currently in use.
    /// </summary>
    public bool IsOffline { get; private set; }

    /// <summary>
    /// UTC timestamp of the most recent refresh attempt.
    /// </summary>
    public DateTimeOffset? LastCheckedUtc { get; private set; }

    /// <summary>
    /// Diagnostic error message from the last failed refresh, if any.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Initializes a new <see cref="FeedPollingService"/>.
    /// </summary>
    public FeedPollingService(
        IFeedClient feedClient,
        FeedCacheStore cacheStore,
        ScheduleDiffDetector diffDetector,
        Func<IReadOnlyList<LocationProfile>> watchedProfilesProvider,
        TimeSpan? pollInterval = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(feedClient);
        ArgumentNullException.ThrowIfNull(cacheStore);
        ArgumentNullException.ThrowIfNull(diffDetector);
        ArgumentNullException.ThrowIfNull(watchedProfilesProvider);

        var interval = pollInterval ?? DefaultPollInterval;
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pollInterval), interval, "Poll interval must be positive.");
        }

        _feedClient = feedClient;
        _cacheStore = cacheStore;
        _diffDetector = diffDetector;
        _watchedProfilesProvider = watchedProfilesProvider;
        _pollInterval = interval;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>
    /// Synchronously loads any previously persisted valid feed from disk so startup UI is populated immediately.
    /// </summary>
    /// <returns>Loaded <see cref="ScheduleFeed"/>, or <c>null</c> if no valid cache exists.</returns>
    public ScheduleFeed? InitializeFromCache()
    {
        var cached = _cacheStore.TryLoad();
        if (cached is null)
        {
            return null;
        }

        lock (_syncRoot)
        {
            CurrentFeed = cached.Feed;
            CurrentETag = cached.Metadata.ETag;
            LastCheckedUtc = cached.Metadata.FetchedAtUtc;
        }

        return cached.Feed;
    }

    /// <summary>
    /// Starts the background polling loop (performing an immediate refresh followed by periodic ticks).
    /// </summary>
    /// <param name="runImmediateRefresh">Whether to issue a refresh immediately upon starting.</param>
    public void Start(bool runImmediateRefresh = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_syncRoot)
        {
            if (_pollingLoopTask is not null)
            {
                return;
            }

            _pollingLoopTask = Task.Run(() => RunPollingLoopAsync(runImmediateRefresh, _shutdownCts.Token));
        }
    }

    /// <summary>
    /// Triggers a refresh immediately, coalescing concurrent calls onto a single in-flight HTTP request.
    /// </summary>
    /// <param name="cancellationToken">Optional caller cancellation token.</param>
    /// <returns>The <see cref="FeedRefreshOutcome"/> of the completed refresh.</returns>
    public Task<FeedRefreshOutcome> RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        TaskCompletionSource<FeedRefreshOutcome>? ownedTcs = null;
        Task<FeedRefreshOutcome> sharedTask;

        lock (_syncRoot)
        {
            if (_inFlightRefresh is null)
            {
                ownedTcs = new TaskCompletionSource<FeedRefreshOutcome>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _inFlightRefresh = ownedTcs.Task;
            }

            sharedTask = _inFlightRefresh;
        }

        if (ownedTcs is not null)
        {
            _ = RunOwnedRefreshAsync(ownedTcs, _shutdownCts.Token);
        }

        return cancellationToken.CanBeCanceled
            ? sharedTask.WaitAsync(cancellationToken)
            : sharedTask;
    }

    private async Task RunOwnedRefreshAsync(
        TaskCompletionSource<FeedRefreshOutcome> tcs,
        CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await ExecuteRefreshCoreAsync(cancellationToken).ConfigureAwait(false);
            ClearInFlightRefresh(tcs.Task);
            tcs.TrySetResult(outcome);
        }
        catch (OperationCanceledException ex)
        {
            ClearInFlightRefresh(tcs.Task);
            tcs.TrySetCanceled(ex.CancellationToken);
        }
        catch (Exception ex)
        {
            ClearInFlightRefresh(tcs.Task);
            tcs.TrySetException(ex);
        }
    }

    private void ClearInFlightRefresh(Task<FeedRefreshOutcome> completedTask)
    {
        lock (_syncRoot)
        {
            if (ReferenceEquals(_inFlightRefresh, completedTask))
            {
                _inFlightRefresh = null;
            }
        }
    }

    private async Task RunPollingLoopAsync(bool runImmediateRefresh, CancellationToken cancellationToken)
    {
        try
        {
            if (runImmediateRefresh)
            {
                await RefreshNowAsync(cancellationToken).ConfigureAwait(false);
            }

            using var timer = new PeriodicTimer(_pollInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await RefreshNowAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown path.
        }
    }

    private async Task<FeedRefreshOutcome> ExecuteRefreshCoreAsync(CancellationToken cancellationToken)
    {
        ScheduleFeed? previousFeed;
        string? currentETag;

        lock (_syncRoot)
        {
            previousFeed = CurrentFeed;
            currentETag = CurrentETag;
        }

        FeedFetchResult fetchResult;
        try
        {
            fetchResult = await _feedClient
                .FetchAsync(currentETag, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            fetchResult = FeedFetchResult.Failed(_clock.UtcNow, ex.Message);
        }

        FeedRefreshOutcome outcome;

        switch (fetchResult.Status)
        {
            case FeedFetchStatus.Updated when !string.IsNullOrWhiteSpace(fetchResult.RawJson):
                outcome = await HandleUpdatedPayloadAsync(previousFeed, fetchResult, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case FeedFetchStatus.NotModified:
                outcome = HandleNotModified(previousFeed, fetchResult);
                break;

            default:
                outcome = HandleFailure(
                    previousFeed,
                    fetchResult.CheckedAtUtc,
                    fetchResult.ErrorMessage ?? "Failed to fetch schedule feed.");
                break;
        }

        try
        {
            FeedUpdated?.Invoke(this, outcome);
        }
        catch
        {
            // Prevent subscriber failures from faulting the refresh task or halting the polling loop.
        }

        return outcome;
    }

    private async Task<FeedRefreshOutcome> HandleUpdatedPayloadAsync(
        ScheduleFeed? previousFeed,
        FeedFetchResult fetchResult,
        CancellationToken cancellationToken)
    {
        try
        {
            ScheduleFeed parsedFeed = await _cacheStore
                .SaveAsync(fetchResult.RawJson!, fetchResult.CheckedAtUtc, fetchResult.ETag, cancellationToken)
                .ConfigureAwait(false);

            IReadOnlyList<ScheduleChangeEvent> changes = previousFeed is not null
                ? _diffDetector.DetectChanges(previousFeed, parsedFeed, _watchedProfilesProvider())
                : Array.Empty<ScheduleChangeEvent>();

            lock (_syncRoot)
            {
                CurrentFeed = parsedFeed;
                CurrentETag = fetchResult.ETag;
                IsOffline = false;
                LastCheckedUtc = fetchResult.CheckedAtUtc;
                LastError = null;
            }

            return new FeedRefreshOutcome(
                FeedFetchStatus.Updated,
                parsedFeed,
                changes,
                IsOffline: false,
                fetchResult.CheckedAtUtc,
                ErrorMessage: null);
        }
        catch (FormatException ex)
        {
            return HandleFailure(previousFeed, fetchResult.CheckedAtUtc, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HandleFailure(previousFeed, fetchResult.CheckedAtUtc, ex.Message);
        }
    }

    private FeedRefreshOutcome HandleNotModified(ScheduleFeed? previousFeed, FeedFetchResult fetchResult)
    {
        ScheduleFeed? updatedFeed = previousFeed is not null
            ? previousFeed with { FetchedAtUtc = fetchResult.CheckedAtUtc }
            : null;

        if (updatedFeed is not null)
        {
            try
            {
                _cacheStore.SaveMetadata(new FeedCacheMetadata(fetchResult.CheckedAtUtc, fetchResult.ETag));
            }
            catch
            {
                // Non-fatal metadata write issue; keep in-memory state consistent.
            }
        }

        lock (_syncRoot)
        {
            if (updatedFeed is not null)
            {
                CurrentFeed = updatedFeed;
            }

            CurrentETag = fetchResult.ETag ?? CurrentETag;
            IsOffline = false;
            LastCheckedUtc = fetchResult.CheckedAtUtc;
            LastError = null;
        }

        return new FeedRefreshOutcome(
            FeedFetchStatus.NotModified,
            updatedFeed,
            Array.Empty<ScheduleChangeEvent>(),
            IsOffline: false,
            fetchResult.CheckedAtUtc,
            ErrorMessage: null);
    }

    private FeedRefreshOutcome HandleFailure(
        ScheduleFeed? previousFeed,
        DateTimeOffset checkedAtUtc,
        string errorMessage)
    {
        var timestamp = checkedAtUtc == default ? _clock.UtcNow : checkedAtUtc;

        lock (_syncRoot)
        {
            IsOffline = true;
            LastCheckedUtc = timestamp;
            LastError = errorMessage;
        }

        return new FeedRefreshOutcome(
            FeedFetchStatus.Failed,
            previousFeed,
            Array.Empty<ScheduleChangeEvent>(),
            IsOffline: true,
            timestamp,
            errorMessage);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownCts.Cancel();

        Task? loopTask;
        lock (_syncRoot)
        {
            loopTask = _pollingLoopTask;
        }

        if (loopTask is not null)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _shutdownCts.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownCts.Cancel();
        _shutdownCts.Dispose();
    }
}
