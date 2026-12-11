using System.Globalization;
using System.Text;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Hosts;
using SvitloBar.Resources;

namespace SvitloBar.Services;

/// <summary>
/// Formats a <see cref="LocationStatusSnapshot"/> into localized Ukrainian display strings
/// and <see cref="HostStatusPresentation"/> payloads for taskbar and system tray hosts.
/// </summary>
public static class StatusPresentationBuilder
{
    /// <summary>
    /// Builds a complete <see cref="HostStatusPresentation"/> for the primary location snapshot.
    /// </summary>
    /// <param name="snapshot">Evaluated primary location snapshot.</param>
    /// <param name="isOffline">Whether the latest network refresh failed.</param>
    /// <param name="lastUpdatedUtc">UTC timestamp of the last successful fetch/cache update.</param>
    /// <returns>Localized <see cref="HostStatusPresentation"/> ready for <see cref="IStatusHost.UpdateStatus"/>.</returns>
    public static HostStatusPresentation Build(
        LocationStatusSnapshot snapshot,
        bool isOffline,
        DateTimeOffset? lastUpdatedUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string locationTitle = FormatLocationTitle(snapshot.Profile, snapshot.Region);
        string statusText = GetStatusText(snapshot.CurrentStatus);
        string shortCountdown = snapshot.TimeUntilNextEvent.HasValue
            ? FormatDuration(snapshot.TimeUntilNextEvent.Value)
            : string.Empty;

        string tooltip = BuildTooltip(snapshot, locationTitle, statusText, shortCountdown, isOffline);

        return new HostStatusPresentation(
            Status: snapshot.CurrentStatus,
            LocationTitle: locationTitle,
            StatusText: statusText,
            ShortCountdownText: shortCountdown,
            TooltipText: tooltip,
            IsOffline: isOffline,
            IsStale: snapshot.IsStale,
            LastUpdatedUtc: lastUpdatedUtc);
    }

    /// <summary>
    /// Formats a location profile and optional region metadata into a concise title (e.g. <c>Дім — Львівська область (1.1)</c>).
    /// </summary>
    public static string FormatLocationTitle(LocationProfile profile, RegionSchedule? region)
    {
        ArgumentNullException.ThrowIfNull(profile);

        string regionName = region?.GetDisplayName() ?? profile.RegionId;
        return string.IsNullOrWhiteSpace(profile.Label)
            ? $"{regionName} ({profile.GroupId})"
            : $"{profile.Label} — {regionName} ({profile.GroupId})";
    }

    /// <summary>
    /// Returns the localized Ukrainian label for a <see cref="PowerStatus"/> value.
    /// </summary>
    public static string GetStatusText(PowerStatus status) => status switch
    {
        PowerStatus.PowerOn => UiStrings.StatusPowerOn,
        PowerStatus.Outage => UiStrings.StatusOutage,
        PowerStatus.Possible => UiStrings.StatusPossible,
        PowerStatus.Emergency => UiStrings.StatusEmergency,
        _ => UiStrings.StatusUnknown
    };

    /// <summary>
    /// Formats a remaining duration in Ukrainian (e.g. <c>1 год 20 хв</c>, <c>45 хв</c>, <c>&lt; 1 хв</c>).
    /// </summary>
    public static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return UiStrings.CountdownLessThanMinute;
        }

        if (duration < TimeSpan.FromMinutes(1))
        {
            return UiStrings.CountdownLessThanMinute;
        }

        // Round up partial seconds above whole minutes so "1m 15s" never prematurely displays "1m" or "0m".
        int totalMinutes = (int)Math.Ceiling(duration.TotalMinutes);
        int hours = totalMinutes / 60;
        int minutes = totalMinutes % 60;

        if (hours > 0 && minutes > 0)
        {
            return UiStrings.Format(nameof(UiStrings.CountdownHoursMinutesFormat), hours, minutes);
        }

        if (hours > 0)
        {
            return UiStrings.Format(nameof(UiStrings.CountdownHoursFormat), hours);
        }

        return UiStrings.Format(nameof(UiStrings.CountdownMinutesFormat), minutes);
    }

    private static string BuildTooltip(
        LocationStatusSnapshot snapshot,
        string locationTitle,
        string statusText,
        string shortCountdown,
        bool isOffline)
    {
        var sb = new StringBuilder();
        sb.Append(locationTitle);
        sb.AppendLine();

        sb.Append(statusText);
        if (isOffline)
        {
            sb.Append(" (").Append(UiStrings.StatusOfflineTag).Append(')');
        }

        if (snapshot.NextEventTimeKyiv.HasValue && snapshot.NextEventState.HasValue)
        {
            string eventLabel = GetNextEventLabel(snapshot.NextEventState.Value);
            string eventTime = snapshot.NextEventTimeKyiv.Value.ToString("HH:mm", CultureInfo.InvariantCulture);

            sb.AppendLine();
            sb.Append(UiStrings.Format(
                nameof(UiStrings.TooltipNextEventFormat),
                eventLabel,
                eventTime,
                shortCountdown));
        }
        else if (snapshot.CurrentStatus == PowerStatus.PowerOn && !snapshot.IsStale)
        {
            sb.AppendLine();
            sb.Append(UiStrings.TooltipNoOutagesToday);
        }

        return TrayIconHost.TruncateTooltip(sb.ToString());
    }

    private static string GetNextEventLabel(SlotState state) => state switch
    {
        SlotState.PowerOn => UiStrings.NextEventPowerOn,
        SlotState.Outage => UiStrings.NextEventOutage,
        SlotState.Possible => UiStrings.NextEventPossible,
        _ => UiStrings.NextEventUnknown
    };
}
