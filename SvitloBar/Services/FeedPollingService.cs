using System.Diagnostics;
using System.IO;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;

namespace SvitloBar.Services;

/// <summary>
/// Manages periodic 5-minute background polling, coalesced manual refreshes, atomic cache persistence,
/// offline fallback, and watched-profile diff detection.
/// </summary>
public sealed class FeedPollingService : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Default background refresh interval (5 minutes).
    /// </summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMinutes(5);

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
    private Task? _shutdownTask;
    private string? _contentHash;

    internal (ScheduleFeed? Feed, bool Offline, DateTimeOffset? Checked) ReadState()
    {
        lock (_syncRoot)
        {
            return (CurrentFeed, IsOffline, LastCheckedUtc);
        }
    }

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
            _contentHash = cached.Metadata.ContentHash;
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
        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_shutdownTask is not null, this);
            if (_pollingLoopTask is not null)
            {
                return;
            }

            var token = _shutdownCts.Token;
            _pollingLoopTask = Task.Run(() => RunPollingLoopAsync(runImmediateRefresh, token));
        }
    }

    /// <summary>
    /// Triggers a refresh immediately, coalescing concurrent calls onto a single in-flight HTTP request.
    /// </summary>
    /// <param name="cancellationToken">Optional caller cancellation token.</param>
    /// <returns>The <see cref="FeedRefreshOutcome"/> of the completed refresh.</returns>
    public Task<FeedRefreshOutcome> RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Task<FeedRefreshOutcome> shared;
        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_shutdownTask is not null, this);
            if (_inFlightRefresh is null || _inFlightRefresh.IsCompleted)
            {
                var token = _shutdownCts.Token;
                _inFlightRefresh = Task.Run(() => ExecuteRefreshCoreAsync(token), token);
            }

            shared = _inFlightRefresh;
        }

        // A single caller may stop waiting without cancelling other callers' refresh.
        return cancellationToken.CanBeCanceled ? shared.WaitAsync(cancellationToken) : shared;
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
        catch (ObjectDisposedException) when (_shutdownTask is not null)
        {
            // Shutdown won the race with a scheduled refresh.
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

        cancellationToken.ThrowIfCancellationRequested();
        FeedRefreshOutcome outcome;

        switch (fetchResult.Status)
        {
            case FeedFetchStatus.Updated when !string.IsNullOrWhiteSpace(fetchResult.RawJson):
                outcome = await HandleUpdatedPayloadAsync(previousFeed, fetchResult, cancellationToken)
                    .ConfigureAwait(false);
                break;

            case FeedFetchStatus.NotModified when previousFeed is not null && currentETag is not null:
                outcome = HandleNotModified(previousFeed, fetchResult);
                break;

            default:
                outcome = HandleFailure(
                    previousFeed,
                    fetchResult.CheckedAtUtc,
                    fetchResult.ErrorMessage ?? "Failed to fetch schedule feed.");
                break;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            FeedUpdated?.Invoke(this, outcome);
        }
        catch (Exception ex)
        {
            Trace.TraceError("Feed subscriber failed: {0}", ex);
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
            string json = fetchResult.RawJson!;
            var parsedFeed = _cacheStore.Validate(json, fetchResult.CheckedAtUtc);
            var metadata = new FeedCacheMetadata(fetchResult.CheckedAtUtc, fetchResult.ETag, FeedCacheStore.ComputeHash(json));
            bool persisted = false;
            try
            {
                await _cacheStore.PersistValidatedAsync(json, metadata, cancellationToken).ConfigureAwait(false);
                persisted = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Keep the network data live. Retry a full download on the next poll.
                Trace.TraceWarning("Feed cache write failed: {0}", ex.Message);
            }

            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ScheduleChangeEvent> changes = previousFeed is not null
                ? _diffDetector.DetectChanges(previousFeed, parsedFeed, _watchedProfilesProvider())
                : Array.Empty<ScheduleChangeEvent>();

            lock (_syncRoot)
            {
                CurrentFeed = parsedFeed;
                CurrentETag = persisted ? fetchResult.ETag : null;
                _contentHash = metadata.ContentHash;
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

    private FeedRefreshOutcome HandleNotModified(ScheduleFeed previousFeed, FeedFetchResult fetchResult)
    {
        var updatedFeed = previousFeed with { FetchedAtUtc = fetchResult.CheckedAtUtc };
        var etag = fetchResult.ETag ?? CurrentETag;
        try
        {
            _cacheStore.SaveMetadata(new FeedCacheMetadata(fetchResult.CheckedAtUtc, etag, _contentHash));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceWarning("Feed metadata write failed: {0}", ex.Message);
        }

        lock (_syncRoot)
        {
            CurrentFeed = updatedFeed;
            CurrentETag = etag;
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
    public ValueTask DisposeAsync()
    {
        lock (_syncRoot)
        {
            // Close admission before cancelling. Drain the actual worker, including a
            // manual refresh that can outlive a cancelled WaitAsync in the loop.
            _shutdownTask ??= Task.Run(DrainAsync);
            return new ValueTask(_shutdownTask);
        }
    }

    private async Task DrainAsync()
    {
        try
        {
            await Task.WhenAll(_shutdownCts.CancelAsync(), _pollingLoopTask ?? Task.CompletedTask,
                _inFlightRefresh ?? Task.CompletedTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
        {
            // Expected on shutdown.
        }
        finally
        {
            _shutdownCts.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();
}
