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
public sealed class LocationCardViewModel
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

    /// <summary>Localized subgroup pill text (e.g. <c>Черга 1.1</c>).</summary>
    public string GroupBadgeText { get; init; } = string.Empty;

    /// <summary>Current effective power status.</summary>
    public PowerStatus Status { get; init; }

    /// <summary>Localized live status text.</summary>
    public string StatusText { get; init; } = string.Empty;

    /// <summary>Whether regional emergency outages are active.</summary>
    public bool IsEmergency { get; init; }

    /// <summary>Whether today's schedule data is stale or missing.</summary>
    public bool IsStale { get; init; }

    /// <summary>Whether cached offline data is currently shown.</summary>
    public bool IsOffline { get; init; }

    /// <summary>Formatted last-updated timestamp or offline indicator.</summary>
    public string LastUpdatedText { get; init; } = string.Empty;

    /// <summary>Prominent hero interval or status display (e.g. <c>19:00 – 21:00</c>).</summary>
    public string HeroIntervalText { get; init; } = string.Empty;

    /// <summary>Caption describing the upcoming transition (e.g. <c>Відключення о 19:00</c>).</summary>
    public string HeroNextEventCaption { get; init; } = string.Empty;

    /// <summary>Prominent countdown text (e.g. <c>Через 1 год 20 хв</c>).</summary>
    public string HeroCountdownText { get; init; } = string.Empty;

    /// <summary>Indicates whether the hero sub-row (next event caption or countdown) has content to display.</summary>
    public bool HasHeroSubline =>
        !string.IsNullOrWhiteSpace(HeroNextEventCaption) ||
        !string.IsNullOrWhiteSpace(HeroCountdownText);

    /// <summary>Compact next-event text for single-row secondary cards.</summary>
    public string CompactNextEventText { get; init; } = string.Empty;

    /// <summary>Compact countdown duration for single-row secondary cards.</summary>
    public string CompactCountdownText { get; init; } = string.Empty;

    /// <summary>24-hour timeline model for today, or <c>null</c> when unavailable.</summary>
    public TimelineBarViewModel? TodayTimeline { get; init; }

    /// <summary>24-hour timeline model for tomorrow, or <c>null</c> when unpublished.</summary>
    public TimelineBarViewModel? TomorrowTimeline { get; init; }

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
        bool isInspected = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string regionName = snapshot.Region?.GetDisplayName() ?? snapshot.Profile.RegionId;
        bool hasCustomLabel = !string.IsNullOrWhiteSpace(snapshot.Profile.Label);
        string title = hasCustomLabel ? snapshot.Profile.Label : regionName;
        string subtitle = hasCustomLabel ? regionName : string.Empty;
        string compactTitle = hasCustomLabel ? $"{snapshot.Profile.Label} · {regionName}" : regionName;

        string statusText = StatusPresentationBuilder.GetStatusText(snapshot.CurrentStatus);
        string lastUpdatedText = FormatLastUpdated(lastUpdatedUtc, isOffline);

        string heroInterval;
        string heroCaption = string.Empty;
        string heroCountdown = string.Empty;

        if (snapshot.CurrentStatus == PowerStatus.Outage && snapshot.CurrentInterval is not null)
        {
            heroInterval = snapshot.CurrentInterval.FormatTimeRange();
            if (snapshot.NextEventTimeKyiv.HasValue &&
                snapshot.NextEventState.HasValue &&
                snapshot.TimeUntilNextEvent.HasValue)
            {
                heroCaption = FormatNextEventCaption(snapshot.NextEventState.Value, snapshot.NextEventTimeKyiv.Value);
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

            heroCaption = FormatNextEventCaption(snapshot.NextEventState.Value, snapshot.NextEventTimeKyiv.Value);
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

        TimelineBarViewModel? todayTimeline = snapshot.EffectiveToday is not null
            ? TimelineBarViewModel.FromDaySchedule(snapshot.EffectiveToday, UiStrings.FlyoutTodayLabel, snapshot.EvaluatedAtKyiv)
            : null;

        TimelineBarViewModel? tomorrowTimeline = snapshot.EffectiveTomorrow is not null
            ? TimelineBarViewModel.FromDaySchedule(snapshot.EffectiveTomorrow, UiStrings.FlyoutTomorrowLabel, currentKyivTime: null)
            : null;

        return new LocationCardViewModel
        {
            ProfileId = snapshot.Profile.Id,
            IsPrimaryProfile = snapshot.Profile.IsPrimary,
            IsInspected = isInspected,
            Title = title,
            Subtitle = subtitle,
            CompactTitle = compactTitle,
            GroupId = snapshot.Profile.GroupId,
            GroupBadgeText = UiStrings.Format(nameof(UiStrings.FlyoutGroupBadgeFormat), snapshot.Profile.GroupId),
            Status = snapshot.CurrentStatus,
            StatusText = statusText,
            IsEmergency = snapshot.IsEmergency,
            IsStale = snapshot.IsStale,
            IsOffline = isOffline,
            LastUpdatedText = lastUpdatedText,
            HeroIntervalText = heroInterval,
            HeroNextEventCaption = heroCaption,
            HeroCountdownText = heroCountdown,
            CompactNextEventText = compactNextEvent,
            CompactCountdownText = compactCountdown,
            TodayTimeline = todayTimeline,
            TomorrowTimeline = tomorrowTimeline
        };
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

    private static string FormatNextEventCaption(SlotState nextState, DateTime nextEventTimeKyiv)
    {
        string time = nextEventTimeKyiv.ToString("HH:mm", CultureInfo.InvariantCulture);
        return UiStrings.Format(
            nameof(UiStrings.FlyoutNextEventPrefixFormat),
            GetNextEventLabel(nextState),
            time);
    }

    private static string GetNextEventLabel(SlotState state) => state switch
    {
        SlotState.PowerOn => UiStrings.NextEventPowerOn,
        SlotState.Outage => UiStrings.NextEventOutage,
        SlotState.Possible => UiStrings.NextEventPossible,
        _ => UiStrings.NextEventUnknown
    };
}
