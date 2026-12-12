using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Resources;

namespace SvitloBar.Services;

/// <summary>
/// Central application coordinator connecting settings, offline feed cache, 5-minute background polling,
/// local 30-second countdown ticks, Registry autostart first-run setup, and the active <see cref="IStatusHost"/>.
/// </summary>
public sealed class AppCoordinator : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// Default interval for recomputing local countdowns and midnight rollovers without network requests.
    /// </summary>
    public static readonly TimeSpan DefaultLocalTickInterval = TimeSpan.FromSeconds(30);

    private readonly SettingsStore _settingsStore;
    private readonly FeedPollingService _pollingService;
    private readonly ScheduleCalculator _calculator;
    private readonly IAutostartService _autostartService;
    private readonly IStatusHost _statusHost;
    private readonly OutageAlertScheduler? _alertScheduler;
    private readonly Action<Action> _uiDispatcher;
    private readonly TimeSpan _localTickInterval;
    private readonly CultureInfo? _firstRunCulture;

    private readonly CancellationTokenSource _shutdownCts = new();
    private Task? _localTickTask;
    private HostStatusPresentation? _lastDispatchedPresentation;
    private bool _started;
    private volatile bool _disposed;
    private readonly object _evaluationGate = new();
    private long _stateVersion;
    private DispatcherCleanup? _uiCleanup;
    private readonly TaskCompletionSource _shutdownCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile AppSettings _settings = AppSettings.CreateDefault();

    public event EventHandler? SettingsWriteFailed;

    /// <summary>
    /// Raised whenever settings, feed data, or evaluated snapshots change.
    /// </summary>
    public event EventHandler? StateChanged;

    /// <summary>
    /// Raised when watched location profiles experience schedule or emergency changes.
    /// </summary>
    public event EventHandler<IReadOnlyList<ScheduleChangeEvent>>? ScheduleChangesDetected;

    /// <summary>
    /// Raised when the active host requests opening or toggling the flyout window.
    /// </summary>
    public event EventHandler? FlyoutToggleRequested;

    /// <summary>
    /// Raised when the pointer enters a hover-capable taskbar widget (cancels any pending hover close).
    /// </summary>
    public event EventHandler? FlyoutHoverEntered;

    /// <summary>
    /// Raised when a hover-capable taskbar widget requests opening the flyout after hover delay.
    /// </summary>
    public event EventHandler? FlyoutHoverOpenRequested;

    /// <summary>
    /// Raised when the pointer leaves a hover-capable taskbar widget.
    /// </summary>
    public event EventHandler? FlyoutHoverLeaveRequested;

    /// <summary>
    /// Raised when the host requests immediately hiding the flyout (e.g. before right-click menu).
    /// </summary>
    public event EventHandler? FlyoutDismissRequested;

    /// <summary>
    /// Raised when the active host requests opening the Settings window.
    /// </summary>
    public event EventHandler? SettingsOpenRequested;

    /// <summary>
    /// Raised when the user requests terminating the application from the host menu.
    /// </summary>
    public event EventHandler? ExitRequested;

    /// <summary>
    /// Current normalized user settings.
    /// </summary>
    public AppSettings CurrentSettings => _settings;

    /// <summary>
    /// Indicates whether initial onboarding setup is still required (new install with no prior settings file).
    /// </summary>
    public bool NeedsFirstRunSetup { get; private set; }

    /// <summary>
    /// Current schedule feed loaded from offline cache or latest network fetch.
    /// </summary>
    public ScheduleFeed? CurrentFeed { get; private set; }

    /// <summary>
    /// Latest evaluated snapshots for all configured user profiles.
    /// </summary>
    public IReadOnlyList<LocationStatusSnapshot> CurrentSnapshots { get; private set; } =
        Array.Empty<LocationStatusSnapshot>();

    /// <summary>
    /// Latest evaluated snapshot for the primary location profile.
    /// </summary>
    public LocationStatusSnapshot? PrimarySnapshot { get; private set; }

    /// <summary>
    /// Indicates whether the latest network refresh failed and offline cached data is displayed.
    /// </summary>
    public bool IsOffline { get; private set; }

    /// <summary>
    /// UTC timestamp of the most recent valid feed fetch or cache verification, if available.
    /// </summary>
    public DateTimeOffset? LastUpdatedUtc { get; private set; }

    /// <summary>
    /// Initializes a new <see cref="AppCoordinator"/>.
    /// </summary>
    public AppCoordinator(
        SettingsStore settingsStore,
        FeedPollingService pollingService,
        ScheduleCalculator calculator,
        IAutostartService autostartService,
        IStatusHost statusHost,
        Action<Action>? uiDispatcher = null,
        TimeSpan? localTickInterval = null,
        OutageAlertScheduler? alertScheduler = null,
        CultureInfo? firstRunCulture = null)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(pollingService);
        ArgumentNullException.ThrowIfNull(calculator);
        ArgumentNullException.ThrowIfNull(autostartService);
        ArgumentNullException.ThrowIfNull(statusHost);

        var tickInterval = localTickInterval ?? DefaultLocalTickInterval;
        if (tickInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(localTickInterval), tickInterval, "Local tick interval must be positive.");
        }

        _settingsStore = settingsStore;
        _pollingService = pollingService;
        _calculator = calculator;
        _autostartService = autostartService;
        _statusHost = statusHost;
        _alertScheduler = alertScheduler;
        _uiDispatcher = uiDispatcher ?? (static action => action());
        _localTickInterval = tickInterval;
        _firstRunCulture = firstRunCulture;
    }

    /// <summary>
    /// Initializes settings, first-run autostart, offline cache, taskbar host, local countdown timer,
    /// and background polling.
    /// </summary>
    /// <param name="startBackgroundLoops">Set <c>false</c> only in targeted unit tests that manually drive refreshes.</param>
    public void Start(bool startBackgroundLoops = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_started)
        {
            return;
        }

        _started = true;

        // 1. Load settings, apply preferred UI language, and perform first-run autostart registration.
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA &&
            Dispatcher.FromThread(Thread.CurrentThread) is { } owner)
        {
            _uiCleanup = new DispatcherCleanup(owner, BeginShutdown);
        }

        _settings = _settingsStore.Load(out bool recovered);
        if (recovered)
        {
            try
            {
                _settings.AutostartEnabled = _autostartService.IsEnabled();
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("Cannot read autostart during recovery: {0}", ex.Message);
                _settings.AutostartEnabled = false;
            }
        }
        NeedsFirstRunSetup = !CurrentSettings.FirstRunCompleted;
        if (NeedsFirstRunSetup)
        {
            // Detect initial display language from Windows UI culture; defer Registry autostart and persistence
            // until the user confirms or dismisses the first-run onboarding window.
            CurrentSettings.Language = UiStrings.DetectSystemLanguage(_firstRunCulture);
        }

        UiStrings.ApplyLanguage(CurrentSettings.Language);

        // 2. Load offline cached feed immediately for zero-delay startup UI.
        _pollingService.InitializeFromCache();
        _pollingService.FeedUpdated += OnFeedUpdated;

        // 3. Initialize host (matching persisted HostMode when managed by StatusHostManager) and bind host events.
        _statusHost.FlyoutRequested += OnHostFlyoutRequested;
        _statusHost.RefreshRequested += OnHostRefreshRequested;
        _statusHost.SettingsRequested += OnHostSettingsRequested;
        _statusHost.ExitRequested += OnHostExitRequested;
        if (_statusHost is IHoverStatusHost hoverHost)
        {
            hoverHost.FlyoutHoverEntered += OnHostFlyoutHoverEntered;
            hoverHost.FlyoutHoverOpenRequested += OnHostFlyoutHoverOpenRequested;
            hoverHost.FlyoutHoverLeaveRequested += OnHostFlyoutHoverLeaveRequested;
            hoverHost.FlyoutDismissRequested += OnHostFlyoutDismissRequested;
        }
        if (_statusHost is StatusHostManager hostManager)
        {
            hostManager.SetHoverEnabled(CurrentSettings.WidgetHoverOpensFlyout);
            hostManager.SwitchMode(CurrentSettings.HostMode);
        }
        else
        {
            _statusHost.Initialize();
        }

        // 4. Compute and render initial state immediately from offline cache (or Unknown if first run).
        RefreshEvaluationAndHost();

        if (!startBackgroundLoops)
        {
            return;
        }

        // 5. Start local countdown timer and 5-minute background feed polling.
        var token = _shutdownCts.Token;
        _localTickTask = Task.Run(() => RunLocalTickLoopAsync(token));
        _pollingService.Start(runImmediateRefresh: true);
    }

    /// <summary>
    /// Triggers an immediate manual schedule refresh.
    /// </summary>
    public Task<FeedRefreshOutcome> RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _pollingService.RefreshNowAsync(cancellationToken);
    }

    /// <summary>
    /// Returns screen anchor bounds (in WPF DIPs) of the currently active status host for flyout positioning.
    /// </summary>
    public Rect GetHostAnchorBounds() => _statusHost.GetAnchorBounds();

    /// <summary>
    /// Returns <c>true</c> if the pointer currently lies over a hover-capable active status host.
    /// </summary>
    public bool IsCursorOverHost() =>
        _statusHost is IHoverStatusHost hoverHost && hoverHost.IsCursorOverHost();

    /// <summary>
    /// Persists updated settings, synchronizes Registry autostart, live-switches the active host if
    /// <see cref="AppSettings.HostMode"/> changed, and refreshes evaluated snapshots and host UI.
    /// </summary>
    /// <param name="updatedSettings">Updated user settings.</param>
    public void ApplySettings(AppSettings updatedSettings)
    {
        ArgumentNullException.ThrowIfNull(updatedSettings);
        ObjectDisposedException.ThrowIf(_disposed, this);

        updatedSettings = updatedSettings.NormalizedCopy();
        updatedSettings.FirstRunCompleted = true;
        bool saved;
        lock (_evaluationGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Interlocked.Increment(ref _stateVersion);
            _settings = updatedSettings;
            NeedsFirstRunSetup = false;
            TryApplyAutostart(updatedSettings.AutostartEnabled);
            saved = _settingsStore.TrySave(updatedSettings);
        }

        DispatchToUiSafely(() =>
        {
            if (!ReferenceEquals(updatedSettings, CurrentSettings))
            {
                return;
            }

            UiStrings.ApplyLanguage(updatedSettings.Language);
            if (!_disposed && ReferenceEquals(updatedSettings, CurrentSettings) &&
                _statusHost is StatusHostManager hostManager)
            {
                hostManager.SetHoverEnabled(updatedSettings.WidgetHoverOpensFlyout);
                hostManager.SwitchMode(updatedSettings.HostMode);
            }
        });

        RefreshEvaluationAndHost();
        if (!saved)
        {
            NotifySettingsWriteFailed();
        }
    }

    private void NotifySettingsWriteFailed() =>
        DispatchToUiSafely(() => SettingsWriteFailed?.Invoke(this, EventArgs.Empty));

    /// <summary>
    /// Persists lightweight flyout UI state preferences (Pin and secondary cards expansion)
    /// without altering autostart registration or re-running full schedule evaluation.
    /// </summary>
    /// <param name="flyoutPinned">Whether the flyout stays open across focus loss.</param>
    /// <param name="secondaryCardsExpanded">Whether secondary compact cards are expanded.</param>
    public void UpdateUiPreferences(bool flyoutPinned, bool secondaryCardsExpanded)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool saved;
        lock (_evaluationGate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var settings = CurrentSettings;
            if (settings.FlyoutPinned == flyoutPinned && settings.SecondaryCardsExpanded == secondaryCardsExpanded)
            {
                return;
            }

            settings.FlyoutPinned = flyoutPinned;
            settings.SecondaryCardsExpanded = secondaryCardsExpanded;
            saved = _settingsStore.TrySave(settings);
        }

        if (!saved)
        {
            NotifySettingsWriteFailed();
        }
    }

    /// <summary>
    /// Re-evaluates all location snapshots against the current clock and updates the active <see cref="IStatusHost"/>.
    /// </summary>
    public void RefreshEvaluationAndHost()
    {
        if (_disposed)
        {
            return;
        }

        long version = Interlocked.Increment(ref _stateVersion);
        DispatchToUiSafely(() =>
        {
            lock (_evaluationGate)
            {
                if (_disposed || version != Interlocked.Read(ref _stateVersion))
                {
                    return;
                }

                EvaluateAndPublish(version);
            }

            if (!_disposed && version == Interlocked.Read(ref _stateVersion))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void EvaluateAndPublish(long version)
    {
        var settings = CurrentSettings;
        var (feed, offline, checkedAt) = _pollingService.ReadState();
        var snapshots = settings.Profiles.Select(profile => _calculator.Evaluate(feed, profile)).ToArray();
        var primary = snapshots.FirstOrDefault(snapshot => snapshot.Profile.IsPrimary) ?? snapshots.FirstOrDefault();

        if (_disposed || version != Interlocked.Read(ref _stateVersion))
        {
            return;
        }

        CurrentFeed = feed;
        IsOffline = offline;
        LastUpdatedUtc = feed?.FetchedAtUtc ?? checkedAt;
        CurrentSnapshots = snapshots;
        PrimarySnapshot = primary;
        try
        {
            _alertScheduler?.EvaluateSnapshots(snapshots, settings);
        }
        catch (Exception ex)
        {
            Trace.TraceError("Alert evaluation failed: {0}", ex);
        }

        if (primary is not null)
        {
            var presentation = StatusPresentationBuilder.Build(primary, offline, LastUpdatedUtc);
            if (!Equals(_lastDispatchedPresentation, presentation))
            {
                try
                {
                    // A deferred host may still replay this request on TaskbarCreated.
                    // Invalidate the cache even if the next tick reverts to the previous status.
                    _lastDispatchedPresentation = null;
                    if (_statusHost.TryUpdateStatus(presentation))
                    {
                        _lastDispatchedPresentation = presentation;
                    }
                }
                catch (Exception ex)
                {
                    // Retry on the next tick.
                    Trace.TraceWarning("Status update failed: {0}", ex);
                }
            }
        }
    }

    internal void OnClockOrPowerChanged()
    {
        if (_disposed)
        {
            return;
        }

        RefreshEvaluationAndHost();
        if (_statusHost is StatusHostManager manager)
        {
            manager.RequestWidgetResync();
        }

        _ = TriggerManualRefreshSafelyAsync();
    }

    private async Task RunLocalTickLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(_localTickInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    RefreshEvaluationAndHost();
                }
                catch
                {
                    // Keep the local countdown timer resilient across transient host/UI errors.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
    }

    private void OnFeedUpdated(object? sender, FeedRefreshOutcome outcome)
    {
        RefreshEvaluationAndHost();
        if (outcome.Changes.Count > 0)
        {
            DispatchToUiSafely(() =>
            {
                _alertScheduler?.HandleScheduleChanges(outcome.Changes, CurrentSettings);
                ScheduleChangesDetected?.Invoke(this, outcome.Changes);
            });
        }
    }

    private void DispatchToUiSafely(Action action)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _uiDispatcher(() =>
            {
                if (!_disposed)
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError("Dispatched status action failed: {0}", ex);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("UI dispatch failed: {0}", ex);
        }
    }

    private void OnHostFlyoutRequested(object? sender, EventArgs e)
    {
        FlyoutToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostFlyoutHoverEntered(object? sender, EventArgs e)
    {
        FlyoutHoverEntered?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostFlyoutHoverOpenRequested(object? sender, EventArgs e)
    {
        FlyoutHoverOpenRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostFlyoutHoverLeaveRequested(object? sender, EventArgs e)
    {
        FlyoutHoverLeaveRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostFlyoutDismissRequested(object? sender, EventArgs e)
    {
        FlyoutDismissRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostRefreshRequested(object? sender, EventArgs e)
    {
        _ = TriggerManualRefreshSafelyAsync();
    }

    private void OnHostSettingsRequested(object? sender, EventArgs e)
    {
        SettingsOpenRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnHostExitRequested(object? sender, EventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task TriggerManualRefreshSafelyAsync()
    {
        try
        {
            await RefreshNowAsync(_shutdownCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during shutdown.
        }
        catch
        {
            // FeedPollingService already captures network/parse errors into FeedRefreshOutcome.
        }
    }

    private void TryApplyAutostart(bool enabled)
    {
        try
        {
            _autostartService.SetEnabled(enabled);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Autostart update failed: {0}", ex.Message);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (_uiCleanup is { } cleanup)
        {
            cleanup.Dispose();
        }
        else
        {
            BeginShutdown();
        }

        return new ValueTask(_shutdownCompletion.Task);
    }

    private void BeginShutdown()
    {
        lock (_evaluationGate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _ = FinishShutdownAsync();
    }

    private async Task FinishShutdownAsync()
    {
        try
        {
            try
            {
                UnhookEvents();
                _statusHost.Dispose();
            }
            finally
            {
                await StopWorkersAsync().ConfigureAwait(false);
            }

            _shutdownCompletion.TrySetResult();
        }
        catch (Exception ex)
        {
            _shutdownCompletion.TrySetException(ex);
        }
    }

    private async Task StopWorkersAsync()
    {
        try
        {
            _shutdownCts.Cancel();
            await _pollingService.DisposeAsync().ConfigureAwait(false);
            if (_localTickTask is not null)
            {
                await _localTickTask.ConfigureAwait(false);
            }
        }
        finally
        {
            _shutdownCts.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private void UnhookEvents()
    {
        _pollingService.FeedUpdated -= OnFeedUpdated;
        _statusHost.FlyoutRequested -= OnHostFlyoutRequested;
        _statusHost.RefreshRequested -= OnHostRefreshRequested;
        _statusHost.SettingsRequested -= OnHostSettingsRequested;
        _statusHost.ExitRequested -= OnHostExitRequested;
        if (_statusHost is IHoverStatusHost hoverHost)
        {
            hoverHost.FlyoutHoverEntered -= OnHostFlyoutHoverEntered;
            hoverHost.FlyoutHoverOpenRequested -= OnHostFlyoutHoverOpenRequested;
            hoverHost.FlyoutHoverLeaveRequested -= OnHostFlyoutHoverLeaveRequested;
            hoverHost.FlyoutDismissRequested -= OnHostFlyoutDismissRequested;
        }
    }
}
