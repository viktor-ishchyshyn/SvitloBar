using System.Windows;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Core.Storage;
using SvitloBar.Hosts;
using SvitloBar.Resources;

namespace SvitloBar.Services;

/// <summary>
/// Central application coordinator connecting settings, offline feed cache, 10-minute background polling,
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

    private readonly CancellationTokenSource _shutdownCts = new();
    private Task? _localTickTask;
    private HostStatusPresentation? _lastDispatchedPresentation;
    private bool _started;
    private bool _disposed;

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
    public AppSettings CurrentSettings { get; private set; } = AppSettings.CreateDefault();

    /// <summary>
    /// Current schedule feed loaded from offline cache or latest network fetch.
    /// </summary>
    public ScheduleFeed? CurrentFeed => _pollingService.CurrentFeed;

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
    public bool IsOffline => _pollingService.IsOffline;

    /// <summary>
    /// UTC timestamp of the most recent valid feed fetch or cache verification, if available.
    /// </summary>
    public DateTimeOffset? LastUpdatedUtc => _pollingService.CurrentFeed?.FetchedAtUtc ?? _pollingService.LastCheckedUtc;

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
        OutageAlertScheduler? alertScheduler = null)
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
        CurrentSettings = _settingsStore.Load();
        UiStrings.ApplyLanguage(CurrentSettings.Language);
        if (!CurrentSettings.FirstRunCompleted)
        {
            CurrentSettings.AutostartEnabled = true;
            CurrentSettings.FirstRunCompleted = true;
            TryApplyAutostart(enabled: true);
            _settingsStore.Save(CurrentSettings);
        }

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

        // 5. Start local countdown timer and 10-minute background feed polling.
        _localTickTask = Task.Run(() => RunLocalTickLoopAsync(_shutdownCts.Token));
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

        updatedSettings.Normalize();
        updatedSettings.FirstRunCompleted = true;

        TryApplyAutostart(updatedSettings.AutostartEnabled);
        _settingsStore.Save(updatedSettings);
        CurrentSettings = updatedSettings;
        UiStrings.ApplyLanguage(updatedSettings.Language);

        DispatchToUiSafely(() =>
        {
            _lastDispatchedPresentation = null;
            if (_statusHost is StatusHostManager hostManager)
            {
                hostManager.SwitchMode(updatedSettings.HostMode);
            }
        });

        RefreshEvaluationAndHost();
    }

    /// <summary>
    /// Persists lightweight flyout UI state preferences (Pin and secondary cards expansion)
    /// without altering autostart registration or re-running full schedule evaluation.
    /// </summary>
    /// <param name="flyoutPinned">Whether the flyout stays open across focus loss.</param>
    /// <param name="secondaryCardsExpanded">Whether secondary compact cards are expanded.</param>
    public void UpdateUiPreferences(bool flyoutPinned, bool secondaryCardsExpanded)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (CurrentSettings.FlyoutPinned == flyoutPinned &&
            CurrentSettings.SecondaryCardsExpanded == secondaryCardsExpanded)
        {
            return;
        }

        CurrentSettings.FlyoutPinned = flyoutPinned;
        CurrentSettings.SecondaryCardsExpanded = secondaryCardsExpanded;
        _settingsStore.Save(CurrentSettings);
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

        var settings = CurrentSettings;
        var feed = _pollingService.CurrentFeed;
        var primaryProfile = settings.GetPrimaryProfile();

        var snapshots = new List<LocationStatusSnapshot>(settings.Profiles.Count);
        LocationStatusSnapshot? primarySnapshot = null;

        foreach (var profile in settings.Profiles)
        {
            var snapshot = _calculator.Evaluate(feed, profile);
            snapshots.Add(snapshot);

            if (profile.Id == primaryProfile.Id)
            {
                primarySnapshot = snapshot;
            }
        }

        primarySnapshot ??= snapshots.FirstOrDefault();

        CurrentSnapshots = snapshots;
        PrimarySnapshot = primarySnapshot;

        try
        {
            _alertScheduler?.EvaluateSnapshots(snapshots, settings);
        }
        catch
        {
            // Never let alert evaluation interrupt status rendering or polling.
        }

        HostStatusPresentation? presentation = primarySnapshot is not null
            ? StatusPresentationBuilder.Build(
                primarySnapshot,
                _pollingService.IsOffline,
                feed?.FetchedAtUtc ?? _pollingService.LastCheckedUtc)
            : null;

        DispatchToUiSafely(() =>
        {
            if (presentation is not null && !Equals(_lastDispatchedPresentation, presentation))
            {
                _lastDispatchedPresentation = presentation;
                _statusHost.UpdateStatus(presentation);
            }

            StateChanged?.Invoke(this, EventArgs.Empty);
        });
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
        try
        {
            RefreshEvaluationAndHost();
        }
        catch
        {
            // Keep polling notifications resilient if UI is shutting down.
        }

        if (outcome.Changes.Count > 0)
        {
            try
            {
                _alertScheduler?.HandleScheduleChanges(outcome.Changes, CurrentSettings);
            }
            catch
            {
                // Keep polling notifications resilient if Toast/sound subsystem fails.
            }

            DispatchToUiSafely(() => ScheduleChangesDetected?.Invoke(this, outcome.Changes));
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
                    action();
                }
            });
        }
        catch
        {
            // Ignore dispatch errors if the UI dispatcher is shutting down.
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
        catch
        {
            // Do not crash app startup if Registry access is restricted by group policy.
        }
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

        UnhookEvents();

        if (_localTickTask is not null)
        {
            try
            {
                await _localTickTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        await _pollingService.DisposeAsync().ConfigureAwait(false);
        _statusHost.Dispose();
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

        UnhookEvents();

        _pollingService.Dispose();
        _statusHost.Dispose();
        _shutdownCts.Dispose();
    }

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
