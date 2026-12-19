using System.Globalization;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;
using SvitloBar.Services;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// Presentation model for a location profile displayed in either <c>PrimaryLocationCard</c>
/// or a secondary <c>CompactLocationCard</c>.
/// </summary>
public sealed class LocationCardViewModel : ObservableObject
{
    /// <summary>Unique profile identifier.</summary>
    public Guid ProfileId { get; init; }

    /// <summary>Whether this profile is configured as the user's primary location.</summary>
    public bool IsPrimaryProfile { get; init; }

    /// <summary>Whether this secondary profile is currently being inspected in the primary detail slot.</summary>
    public bool IsInspected { get; init; }

    /// <summary>Main card heading (custom label if provided, otherwise region name).</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Secondary heading (region name when a custom label is set, otherwise empty).</summary>
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>Compact single-line location label for secondary cards.</summary>
    public string CompactTitle { get; init; } = string.Empty;

    /// <summary>Subgroup identifier (e.g. <c>1.1</c>).</summary>
    public string GroupId { get; init; } = string.Empty;

    /// <summary>Localized subgroup pill text (e.g. queue number).</summary>
    public string GroupBadgeText { get; init; } = string.Empty;

    /// <summary>Current effective power status.</summary>
    public PowerStatus Status => _status;
    private PowerStatus _status;

    /// <summary>Localized live status text.</summary>
    public string StatusText => _statusText;
    private string _statusText = string.Empty;

    /// <summary>Whether regional emergency outages are active.</summary>
    public bool IsEmergency => _isEmergency;
    private bool _isEmergency;

    /// <summary>Whether today's schedule data is stale or missing.</summary>
    public bool IsStale => _isStale;
    private bool _isStale;

    /// <summary>Whether cached offline data is currently shown.</summary>
    public bool IsOffline => _isOffline;
    private bool _isOffline;

    /// <summary>Formatted last-updated timestamp or offline indicator.</summary>
    public string LastUpdatedText => _lastUpdatedText;
    private string _lastUpdatedText = string.Empty;

    /// <summary>Prominent hero interval or status display (e.g. <c>19:00 – 21:00</c>).</summary>
    public string HeroIntervalText => _heroIntervalText;
    private string _heroIntervalText = string.Empty;

    /// <summary>Localized caption describing the upcoming transition.</summary>
    public string HeroNextEventCaption => _heroNextEventCaption;
    private string _heroNextEventCaption = string.Empty;

    /// <summary>Localized prominent countdown text.</summary>
    public string HeroCountdownText => _heroCountdownText;
    private string _heroCountdownText = string.Empty;

    /// <summary>Indicates whether the hero sub-row (next event caption or countdown) has content to display.</summary>
    public bool HasHeroSubline =>
        !string.IsNullOrWhiteSpace(HeroNextEventCaption) ||
        !string.IsNullOrWhiteSpace(HeroCountdownText);

    /// <summary>Compact next-event text for single-row secondary cards.</summary>
    public string CompactNextEventText => _compactNextEventText;
    private string _compactNextEventText = string.Empty;

    /// <summary>Compact countdown duration for single-row secondary cards.</summary>
    public string CompactCountdownText => _compactCountdownText;
    private string _compactCountdownText = string.Empty;

    /// <summary>24-hour timeline model for today, or <c>null</c> when unavailable.</summary>
    public TimelineBarViewModel? TodayTimeline => _todayTimeline;
    private TimelineBarViewModel? _todayTimeline;

    /// <summary>24-hour timeline model for tomorrow, or <c>null</c> when unpublished.</summary>
    public TimelineBarViewModel? TomorrowTimeline => _tomorrowTimeline;
    private TimelineBarViewModel? _tomorrowTimeline;

    /// <summary>Indicates whether today's timeline should be rendered.</summary>
    public bool HasTodayTimeline => TodayTimeline is not null;

    /// <summary>Indicates whether tomorrow's timeline is published and should be rendered.</summary>
    public bool HasTomorrowTimeline => TomorrowTimeline is not null;

    /// <summary>Indicates whether the stale warning notice should be displayed (suppressed during emergency mode).</summary>
    public bool ShowStaleNotice => IsStale && !IsEmergency;

    /// <summary>
    /// Builds a <see cref="LocationCardViewModel"/> from a calculated <see cref="LocationStatusSnapshot"/>.
    /// </summary>
    public static LocationCardViewModel FromSnapshot(
        LocationStatusSnapshot snapshot,
        bool isOffline,
        DateTimeOffset? lastUpdatedUtc,
        bool isInspected = false,
        LocationCardViewModel? existing = null,
        bool compact = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string regionName = snapshot.Region?.GetDisplayName(preferEnglish: UiStrings.IsEnglish) ?? snapshot.Profile.RegionId;
        bool hasCustomLabel = !string.IsNullOrWhiteSpace(snapshot.Profile.Label);
        string title = hasCustomLabel ? snapshot.Profile.Label : regionName;
        string subtitle = hasCustomLabel ? regionName : string.Empty;
        string compactTitle = hasCustomLabel ? $"{snapshot.Profile.Label} · {regionName}" : regionName;

        if (existing is null || existing.ProfileId != snapshot.Profile.Id ||
            existing.IsPrimaryProfile != snapshot.Profile.IsPrimary || existing.IsInspected != isInspected ||
            existing.Title != title || existing.Subtitle != subtitle || existing.GroupId != snapshot.Profile.GroupId)
        {
            existing = new LocationCardViewModel
            {
                ProfileId = snapshot.Profile.Id,
                IsPrimaryProfile = snapshot.Profile.IsPrimary,
                IsInspected = isInspected,
                Title = title,
                Subtitle = subtitle,
                CompactTitle = compactTitle,
                GroupId = snapshot.Profile.GroupId,
                GroupBadgeText = UiStrings.Format(nameof(UiStrings.FlyoutGroupBadgeFormat), snapshot.Profile.GroupId)
            };
        }

        existing.Update(snapshot, isOffline, lastUpdatedUtc, compact);
        return existing;
    }

    private void Update(LocationStatusSnapshot snapshot, bool isOffline, DateTimeOffset? lastUpdatedUtc, bool compact)
    {
        string statusText = StatusPresentationBuilder.GetStatusText(snapshot.CurrentStatus);
        string lastUpdatedText = FormatLastUpdated(lastUpdatedUtc, isOffline);

        string heroInterval;
        string heroCaption = string.Empty;
        string heroCountdown = string.Empty;

        if (snapshot.CurrentStatus == PowerStatus.Outage && snapshot.CurrentInterval is not null)
        {
            heroInterval = snapshot.CurrentInterval.FormatTimeRange();
            heroCaption = UiStrings.HeroLabelCurrentOutage;
            if (snapshot.TimeUntilNextEvent.HasValue)
            {
                heroCountdown = UiStrings.Format(
                    nameof(UiStrings.FlyoutCountdownInFormat),
                    StatusPresentationBuilder.FormatDuration(snapshot.TimeUntilNextEvent.Value));
            }
        }
        else if (snapshot.NextEventTimeKyiv.HasValue &&
                 snapshot.NextEventState.HasValue &&
                 snapshot.TimeUntilNextEvent.HasValue)
        {
            heroInterval = snapshot.NextEventState == SlotState.Outage && snapshot.NextOutageInterval is not null
                ? snapshot.NextOutageInterval.FormatTimeRange()
                : snapshot.CurrentInterval?.FormatTimeRange() ?? statusText;

            heroCaption = GetHeroEyebrowLabel(snapshot.NextEventState.Value);
            heroCountdown = UiStrings.Format(
                nameof(UiStrings.FlyoutCountdownInFormat),
                StatusPresentationBuilder.FormatDuration(snapshot.TimeUntilNextEvent.Value));
        }
        else if (snapshot.CurrentStatus == PowerStatus.PowerOn && !snapshot.IsStale)
        {
            heroInterval = UiStrings.FlyoutNoChangesToday;
        }
        else
        {
            heroInterval = statusText;
        }

        string compactNextEvent;
        string compactCountdown = string.Empty;

        if (snapshot.IsEmergency)
        {
            compactNextEvent = UiStrings.CompactEmergencyShort;
        }
        else if (snapshot.NextEventTimeKyiv.HasValue &&
                 snapshot.NextEventState.HasValue &&
                 snapshot.TimeUntilNextEvent.HasValue)
        {
            compactNextEvent = UiStrings.Format(
                nameof(UiStrings.CompactNextEventFormat),
                GetNextEventLabel(snapshot.NextEventState.Value),
                snapshot.NextEventTimeKyiv.Value.ToString("HH:mm", CultureInfo.InvariantCulture));
            compactCountdown = StatusPresentationBuilder.FormatDuration(snapshot.TimeUntilNextEvent.Value);
        }
        else if (snapshot.CurrentStatus == PowerStatus.PowerOn && !snapshot.IsStale)
        {
            compactNextEvent = UiStrings.CompactNoOutagesShort;
        }
        else
        {
            compactNextEvent = UiStrings.CompactNoDataShort;
        }

        var todayTimeline = TimelineBarViewModel.Reconcile(
            TodayTimeline, snapshot.EffectiveToday, UiStrings.FlyoutTodayLabel, snapshot.EvaluatedAtKyiv);
        var tomorrowTimeline = compact ? null : TimelineBarViewModel.Reconcile(
            TomorrowTimeline, snapshot.EffectiveTomorrow, UiStrings.FlyoutTomorrowLabel, null);

        bool hadHeroSubline = HasHeroSubline;
        bool showedStaleNotice = ShowStaleNotice;
        bool hadToday = HasTodayTimeline;
        bool hadTomorrow = HasTomorrowTimeline;
        SetProperty(ref _status, snapshot.CurrentStatus, nameof(Status));
        SetProperty(ref _statusText, statusText, nameof(StatusText));
        SetProperty(ref _isEmergency, snapshot.IsEmergency, nameof(IsEmergency));
        SetProperty(ref _isStale, snapshot.IsStale, nameof(IsStale));
        SetProperty(ref _isOffline, isOffline, nameof(IsOffline));
        SetProperty(ref _lastUpdatedText, lastUpdatedText, nameof(LastUpdatedText));
        SetProperty(ref _heroIntervalText, heroInterval, nameof(HeroIntervalText));
        SetProperty(ref _heroNextEventCaption, heroCaption, nameof(HeroNextEventCaption));
        SetProperty(ref _heroCountdownText, heroCountdown, nameof(HeroCountdownText));
        SetProperty(ref _compactNextEventText, compactNextEvent, nameof(CompactNextEventText));
        SetProperty(ref _compactCountdownText, compactCountdown, nameof(CompactCountdownText));
        SetProperty(ref _todayTimeline, todayTimeline, nameof(TodayTimeline));
        SetProperty(ref _tomorrowTimeline, tomorrowTimeline, nameof(TomorrowTimeline));
        if (hadHeroSubline != HasHeroSubline) OnPropertyChanged(nameof(HasHeroSubline));
        if (showedStaleNotice != ShowStaleNotice) OnPropertyChanged(nameof(ShowStaleNotice));
        if (hadToday != HasTodayTimeline) OnPropertyChanged(nameof(HasTodayTimeline));
        if (hadTomorrow != HasTomorrowTimeline) OnPropertyChanged(nameof(HasTomorrowTimeline));
    }

    private static string FormatLastUpdated(DateTimeOffset? lastUpdatedUtc, bool isOffline)
    {
        if (!lastUpdatedUtc.HasValue)
        {
            return UiStrings.FlyoutNoUpdateYet;
        }

        string kyivTime = KyivTimeProvider.GetKyivLocalDateTime(lastUpdatedUtc.Value)
            .ToString("HH:mm", CultureInfo.InvariantCulture);

        return isOffline
            ? UiStrings.Format(nameof(UiStrings.FlyoutUpdatedOfflineFormat), kyivTime)
            : UiStrings.Format(nameof(UiStrings.FlyoutUpdatedAtFormat), kyivTime);
    }

    private static string GetHeroEyebrowLabel(SlotState nextState) => nextState switch
    {
        SlotState.Outage => UiStrings.HeroLabelNextOutage,
        SlotState.Possible => UiStrings.HeroLabelPossiblePower,
        SlotState.PowerOn => UiStrings.HeroLabelExpectedPower,
        _ => string.Empty
    };

    private static string GetNextEventLabel(SlotState state) => state switch
    {
        SlotState.PowerOn => UiStrings.NextEventPowerOn,
        SlotState.Outage => UiStrings.NextEventOutage,
        SlotState.Possible => UiStrings.NextEventPossible,
        _ => UiStrings.NextEventUnknown
    };
}
