using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;

namespace SvitloBar.Services;

/// <summary>
/// Evaluates location snapshots and schedule diffs to dispatch deduplicated Windows Toast notifications
/// and optional alert sounds respecting independent user notification toggles.
/// </summary>
public sealed class OutageAlertScheduler
{
    private const int MaxIntervalsInSummary = 4;

    private readonly INotificationService _notificationService;
    private readonly ISoundService _soundService;
    private readonly object _syncRoot = new();
    private readonly record struct WarningKey(Guid ProfileId, string Region, string Group, DateTime OutageStartKyiv);
    private readonly HashSet<WarningKey> _notifiedOutages = [];
    private readonly HashSet<WarningKey> _pendingOutages = [];

    /// <summary>
    /// Initializes a new <see cref="OutageAlertScheduler"/>.
    /// </summary>
    /// <param name="notificationService">Toast notification delivery service.</param>
    /// <param name="soundService">Alert sound playback service.</param>
    public OutageAlertScheduler(
        INotificationService notificationService,
        ISoundService soundService)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(soundService);

        _notificationService = notificationService;
        _soundService = soundService;
    }

    /// <summary>
    /// Checks all evaluated location snapshots against the configured lead time (15 or 30 minutes)
    /// and dispatches a deduplicated upcoming outage alert when due.
    /// </summary>
    /// <param name="snapshots">Current evaluated location snapshots.</param>
    /// <param name="settings">Active user notification preferences.</param>
    /// <returns>The number of upcoming outage notifications dispatched.</returns>
    public int EvaluateSnapshots(IReadOnlyList<LocationStatusSnapshot> snapshots, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.OutageWarningEnabled || snapshots.Count == 0)
        {
            return 0;
        }

        int warningMinutes = settings.OutageWarningMinutes is >= AppSettings.MinOutageWarningMinutes
            and <= AppSettings.MaxOutageWarningMinutes
            ? settings.OutageWarningMinutes
            : AppSettings.DefaultOutageWarningMinutes;
        TimeSpan leadThreshold = TimeSpan.FromMinutes(warningMinutes);

        var notificationsToSend = new List<(WarningKey Key, string Title, string Body)>();

        lock (_syncRoot)
        {
            DateTime latestEvaluatedKyiv = snapshots.Max(s => s.EvaluatedAtKyiv);
            DateTime pruneCutoff = latestEvaluatedKyiv.AddHours(-2);
            _notifiedOutages.RemoveWhere(entry => entry.OutageStartKyiv < pruneCutoff);

            foreach (var snapshot in snapshots)
            {
                if (settings.NotifyOnlyPrimaryLocation && !snapshot.Profile.IsPrimary)
                {
                    continue;
                }

                if (snapshot.IsEmergency || snapshot.IsStale)
                {
                    continue;
                }

                if (snapshot.NextOutageInterval is not { } nextOutage ||
                    snapshot.TimeUntilNextOutage is not { } timeUntil)
                {
                    continue;
                }

                if (timeUntil <= TimeSpan.Zero || timeUntil > leadThreshold)
                {
                    continue;
                }

                var profile = snapshot.Profile;
                var dedupKey = new WarningKey(profile.Id, profile.RegionId, profile.GroupId, nextOutage.StartKyiv);
                if (_notifiedOutages.Contains(dedupKey) || _pendingOutages.Contains(dedupKey))
                {
                    continue;
                }

                string locationTitle = StatusPresentationBuilder.FormatLocationTitle(snapshot.Profile, snapshot.Region);
                string title = UiStrings.Format(nameof(UiStrings.NotificationUpcomingOutageTitle), locationTitle);
                string body = UiStrings.Format(
                    nameof(UiStrings.NotificationUpcomingOutageBody),
                    nextOutage.FormatTimeRange(),
                    StatusPresentationBuilder.FormatDuration(timeUntil));

                _pendingOutages.Add(dedupKey);
                notificationsToSend.Add((dedupKey, title, body));
            }
        }

        int delivered = 0;
        foreach (var (key, title, body) in notificationsToSend)
        {
            bool accepted = TrySend(title, body);
            lock (_syncRoot)
            {
                _pendingOutages.Remove(key);
                if (accepted)
                {
                    _notifiedOutages.Add(key);
                    delivered++;
                }
            }
        }

        if (delivered > 0 && settings.SoundAlertsEnabled)
        {
            _soundService.PlayAlert(settings.CustomSoundPath);
        }

        return delivered;
    }

    private bool TrySend(string title, string body)
    {
        try
        {
            return _notificationService.ShowNotification(title, body, silent: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning("Toast submission failed: {0}", ex);
            return false;
        }
    }

    /// <summary>
    /// Dispatches schedule-change notifications strictly for profiles configured in <paramref name="settings"/>.
    /// </summary>
    /// <param name="changes">Detected schedule diff events.</param>
    /// <param name="settings">Active user settings and watched profile list.</param>
    /// <returns>The number of schedule-change notifications dispatched.</returns>
    public int HandleScheduleChanges(IReadOnlyList<ScheduleChangeEvent> changes, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.ScheduleChangeAlertsEnabled || changes.Count == 0 || settings.Profiles.Count == 0)
        {
            return 0;
        }

        IReadOnlyList<LocationProfile> scopedProfiles = settings.NotifyOnlyPrimaryLocation
            ? settings.Profiles.Where(p => p.IsPrimary).ToArray()
            : settings.Profiles;

        if (scopedProfiles.Count == 0 && settings.NotifyOnlyPrimaryLocation)
        {
            scopedProfiles = [settings.Profiles[0]];
        }

        var watchedRegionGroups = new HashSet<(string RegionId, string GroupId)>(
            scopedProfiles.Select(p => (p.RegionId.Trim(), p.GroupId.Trim())),
            RegionGroupKeyComparer.Instance);

        var notificationsToSend = new List<(string Title, string Body)>();

        foreach (var change in changes)
        {
            if (change.ChangeKind == ScheduleChangeKind.None)
            {
                continue;
            }

            bool isWatchedProfile =
                watchedRegionGroups.Contains((change.Profile.RegionId.Trim(), change.Profile.GroupId.Trim()));

            if (!isWatchedProfile)
            {
                continue;
            }

            string locationTitle = FormatChangeLocationTitle(change);
            string title = UiStrings.Format(nameof(UiStrings.NotificationScheduleChangedTitle), locationTitle);
            string body = FormatScheduleChangeBody(change);

            notificationsToSend.Add((title, body));
        }

        int delivered = notificationsToSend.Count(item => TrySend(item.Title, item.Body));
        if (delivered > 0 && settings.SoundAlertsEnabled)
        {
            _soundService.PlayAlert(settings.CustomSoundPath);
        }

        return delivered;
    }

    /// <summary>
    /// Sends a test Toast notification and optionally plays the configured alert sound.
    /// </summary>
    public void SendTestNotification(bool soundEnabled, string? customSoundPath)
    {
        _notificationService.ShowNotification(
            UiStrings.NotificationTestTitle,
            UiStrings.NotificationTestBody,
            silent: true);

        if (soundEnabled)
        {
            _soundService.PlayAlert(customSoundPath);
        }
    }

    /// <summary>
    /// Formats a localized Ukrainian summary describing the changes contained in <paramref name="change"/>.
    /// </summary>
    internal static string FormatScheduleChangeBody(ScheduleChangeEvent change)
    {
        var parts = new List<string>(3);

        if (change.ChangeKind.HasFlag(ScheduleChangeKind.EmergencyStarted))
        {
            parts.Add(UiStrings.NotificationEmergencyStarted);
        }
        else if (change.ChangeKind.HasFlag(ScheduleChangeKind.EmergencyEnded))
        {
            parts.Add(UiStrings.NotificationEmergencyEnded);
        }

        if (change.ChangeKind.HasFlag(ScheduleChangeKind.TodayScheduleChanged))
        {
            parts.Add(UiStrings.NotificationScheduleTodayChanged);
        }

        if (change.ChangeKind.HasFlag(ScheduleChangeKind.TomorrowSchedulePublished))
        {
            if (change.NewTomorrowOutageIntervals.Count > 0)
            {
                parts.Add(UiStrings.Format(
                    nameof(UiStrings.NotificationTomorrowOutagesFormat),
                    FormatIntervalList(change.NewTomorrowOutageIntervals)));
            }
            else
            {
                parts.Add(change.TomorrowHasUnknownSlots
                    ? UiStrings.NotificationScheduleTomorrowChanged
                    : UiStrings.NotificationTomorrowNoOutages);
            }
        }
        else if (change.ChangeKind.HasFlag(ScheduleChangeKind.TomorrowScheduleChanged))
        {
            parts.Add(UiStrings.NotificationScheduleTomorrowChanged);
        }

        if (change.AddedOutageIntervals.Count > 0)
        {
            parts.Add(UiStrings.Format(
                nameof(UiStrings.NotificationIntervalsAddedFormat),
                FormatIntervalList(change.AddedOutageIntervals)));
        }

        if (change.RemovedOutageIntervals.Count > 0)
        {
            parts.Add(UiStrings.Format(
                nameof(UiStrings.NotificationIntervalsRemovedFormat),
                FormatIntervalList(change.RemovedOutageIntervals)));
        }

        return parts.Count > 0
            ? string.Join(" · ", parts)
            : UiStrings.NotificationScheduleTodayChanged;
    }

    private static string FormatChangeLocationTitle(ScheduleChangeEvent change)
    {
        string regionName = UiStrings.IsEnglish
            ? (!string.IsNullOrWhiteSpace(change.RegionNameEn)
                ? change.RegionNameEn
                : !string.IsNullOrWhiteSpace(change.RegionNameUa)
                    ? change.RegionNameUa
                    : change.Profile.RegionId)
            : (!string.IsNullOrWhiteSpace(change.RegionNameUa)
                ? change.RegionNameUa
                : !string.IsNullOrWhiteSpace(change.RegionNameEn)
                    ? change.RegionNameEn
                    : change.Profile.RegionId);

        return string.IsNullOrWhiteSpace(change.Profile.Label)
            ? $"{regionName} ({change.Profile.GroupId})"
            : $"{change.Profile.Label} — {regionName} ({change.Profile.GroupId})";
    }

    private static string FormatIntervalList(IReadOnlyList<ScheduleInterval> intervals)
    {
        var formatted = intervals
            .Take(MaxIntervalsInSummary)
            .Select(i => i.FormatTimeRange())
            .ToList();

        if (intervals.Count > MaxIntervalsInSummary)
        {
            formatted.Add($"+{intervals.Count - MaxIntervalsInSummary}");
        }

        return string.Join(", ", formatted);
    }

    private sealed class RegionGroupKeyComparer : IEqualityComparer<(string RegionId, string GroupId)>
    {
        public static RegionGroupKeyComparer Instance { get; } = new();

        public bool Equals((string RegionId, string GroupId) x, (string RegionId, string GroupId) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.RegionId, y.RegionId) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.GroupId, y.GroupId);

        public int GetHashCode((string RegionId, string GroupId) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RegionId),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.GroupId));
    }
}
