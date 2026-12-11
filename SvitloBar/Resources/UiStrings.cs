using System.Globalization;
using System.Resources;

namespace SvitloBar.Resources;

/// <summary>
/// Provides strongly-typed access to localized UI strings backed by <c>Resources/Strings.resx</c>
/// (Ukrainian by default, structured for future English satellite resources).
/// </summary>
public static class UiStrings
{
    private static readonly ResourceManager ResourceManager =
        new("SvitloBar.Resources.Strings", typeof(UiStrings).Assembly);

    /// <summary>Gets or sets an optional culture override for formatting and resource lookup.</summary>
    public static CultureInfo? Culture { get; set; }

    /// <summary>Application display name.</summary>
    public static string AppName => Get(nameof(AppName));

    /// <summary>Tray menu item to open the flyout.</summary>
    public static string MenuOpen => Get(nameof(MenuOpen));

    /// <summary>Tray menu item to trigger immediate manual refresh.</summary>
    public static string MenuRefreshNow => Get(nameof(MenuRefreshNow));

    /// <summary>Tray menu item to open Settings.</summary>
    public static string MenuSettings => Get(nameof(MenuSettings));

    /// <summary>Tray menu item to exit the application.</summary>
    public static string MenuExit => Get(nameof(MenuExit));

    /// <summary>Status label when power is ON.</summary>
    public static string StatusPowerOn => Get(nameof(StatusPowerOn));

    /// <summary>Status label during a scheduled outage.</summary>
    public static string StatusOutage => Get(nameof(StatusOutage));

    /// <summary>Status label during a possible/transitional power window.</summary>
    public static string StatusPossible => Get(nameof(StatusPossible));

    /// <summary>Status label when regional emergency shutdowns are active.</summary>
    public static string StatusEmergency => Get(nameof(StatusEmergency));

    /// <summary>Status label when schedule data is missing or stale.</summary>
    public static string StatusUnknown => Get(nameof(StatusUnknown));

    /// <summary>Compact offline indicator tag.</summary>
    public static string StatusOfflineTag => Get(nameof(StatusOfflineTag));

    /// <summary>Format string for hours and minutes countdown.</summary>
    public static string CountdownHoursMinutesFormat => Get(nameof(CountdownHoursMinutesFormat));

    /// <summary>Format string for whole-hours countdown.</summary>
    public static string CountdownHoursFormat => Get(nameof(CountdownHoursFormat));

    /// <summary>Format string for minutes-only countdown.</summary>
    public static string CountdownMinutesFormat => Get(nameof(CountdownMinutesFormat));

    /// <summary>Label for countdown shorter than one minute.</summary>
    public static string CountdownLessThanMinute => Get(nameof(CountdownLessThanMinute));

    /// <summary>Format string for the next event line in tooltips.</summary>
    public static string TooltipNextEventFormat => Get(nameof(TooltipNextEventFormat));

    /// <summary>Label shown when no scheduled outages remain today.</summary>
    public static string TooltipNoOutagesToday => Get(nameof(TooltipNoOutagesToday));

    /// <summary>Initial tooltip before cached or fetched schedule data is ready.</summary>
    public static string TooltipLoading => Get(nameof(TooltipLoading));

    /// <summary>Next event label when transitioning to power ON.</summary>
    public static string NextEventPowerOn => Get(nameof(NextEventPowerOn));

    /// <summary>Next event label when transitioning to scheduled outage.</summary>
    public static string NextEventOutage => Get(nameof(NextEventOutage));

    /// <summary>Next event label when transitioning to possible power.</summary>
    public static string NextEventPossible => Get(nameof(NextEventPossible));

    /// <summary>Next event label when transitioning to unknown state.</summary>
    public static string NextEventUnknown => Get(nameof(NextEventUnknown));

    /// <summary>Tooltip for the manual refresh button in the flyout header.</summary>
    public static string FlyoutRefreshTooltip => Get(nameof(FlyoutRefreshTooltip));

    /// <summary>Tooltip for the pin button when unpinned.</summary>
    public static string FlyoutPinTooltip => Get(nameof(FlyoutPinTooltip));

    /// <summary>Tooltip for the pin button when pinned.</summary>
    public static string FlyoutUnpinTooltip => Get(nameof(FlyoutUnpinTooltip));

    /// <summary>Tooltip for the settings button in the flyout header.</summary>
    public static string FlyoutSettingsTooltip => Get(nameof(FlyoutSettingsTooltip));

    /// <summary>Format string for the last-updated timestamp when online.</summary>
    public static string FlyoutUpdatedAtFormat => Get(nameof(FlyoutUpdatedAtFormat));

    /// <summary>Format string for the last-updated timestamp when offline.</summary>
    public static string FlyoutUpdatedOfflineFormat => Get(nameof(FlyoutUpdatedOfflineFormat));

    /// <summary>Placeholder timestamp label before any feed has loaded.</summary>
    public static string FlyoutNoUpdateYet => Get(nameof(FlyoutNoUpdateYet));

    /// <summary>Label prefix for today's timeline.</summary>
    public static string FlyoutTodayLabel => Get(nameof(FlyoutTodayLabel));

    /// <summary>Label prefix for tomorrow's timeline.</summary>
    public static string FlyoutTomorrowLabel => Get(nameof(FlyoutTomorrowLabel));

    /// <summary>Format string for countdown badge (e.g. "Через 1 год 20 хв").</summary>
    public static string FlyoutCountdownInFormat => Get(nameof(FlyoutCountdownInFormat));

    /// <summary>Format string for next-event caption (e.g. "Відключення о 19:00").</summary>
    public static string FlyoutNextEventPrefixFormat => Get(nameof(FlyoutNextEventPrefixFormat));

    /// <summary>Label when no scheduled outages occur today.</summary>
    public static string FlyoutNoChangesToday => Get(nameof(FlyoutNoChangesToday));

    /// <summary>Warning text shown when regional emergency shutdowns are active.</summary>
    public static string FlyoutEmergencyBanner => Get(nameof(FlyoutEmergencyBanner));

    /// <summary>Notice text shown when cached schedule data is stale or unavailable.</summary>
    public static string FlyoutStaleBanner => Get(nameof(FlyoutStaleBanner));

    /// <summary>Format string for the collapsible secondary locations header.</summary>
    public static string FlyoutOtherLocationsFormat => Get(nameof(FlyoutOtherLocationsFormat));

    /// <summary>Chip label to return from inspecting a secondary location back to the primary profile.</summary>
    public static string FlyoutReturnToPrimaryLabel => Get(nameof(FlyoutReturnToPrimaryLabel));

    /// <summary>Tooltip for the return-to-primary chip.</summary>
    public static string FlyoutReturnToPrimaryTooltip => Get(nameof(FlyoutReturnToPrimaryTooltip));

    /// <summary>Format string for the subgroup pill badge.</summary>
    public static string FlyoutGroupBadgeFormat => Get(nameof(FlyoutGroupBadgeFormat));

    /// <summary>Timeline tooltip status for PowerOn slots.</summary>
    public static string SlotStatusPowerOn => Get(nameof(SlotStatusPowerOn));

    /// <summary>Timeline tooltip status for scheduled Outage slots.</summary>
    public static string SlotStatusOutage => Get(nameof(SlotStatusOutage));

    /// <summary>Timeline tooltip status for Possible slots.</summary>
    public static string SlotStatusPossible => Get(nameof(SlotStatusPossible));

    /// <summary>Timeline tooltip status for Unknown slots.</summary>
    public static string SlotStatusUnknown => Get(nameof(SlotStatusUnknown));

    /// <summary>Format string for timeline hover tooltips (e.g. "19:00 – 21:00 · Планове відключення").</summary>
    public static string TimelineTooltipFormat => Get(nameof(TimelineTooltipFormat));

    /// <summary>Format string for compact card next-event text.</summary>
    public static string CompactNextEventFormat => Get(nameof(CompactNextEventFormat));

    /// <summary>Short status text on compact cards when no outages are scheduled.</summary>
    public static string CompactNoOutagesShort => Get(nameof(CompactNoOutagesShort));

    /// <summary>Short status text on compact cards during emergency outages.</summary>
    public static string CompactEmergencyShort => Get(nameof(CompactEmergencyShort));

    /// <summary>Short status text on compact cards when no data is available.</summary>
    public static string CompactNoDataShort => Get(nameof(CompactNoDataShort));

    /// <summary>
    /// Looks up a localized string by resource key.
    /// </summary>
    /// <param name="key">Resource key in <c>Strings.resx</c>.</param>
    /// <returns>Localized string, or the key itself if missing.</returns>
    public static string Get(string key)
    {
        return ResourceManager.GetString(key, Culture) ?? key;
    }

    /// <summary>
    /// Formats a localized string resource using the active culture.
    /// </summary>
    /// <param name="key">Resource key in <c>Strings.resx</c>.</param>
    /// <param name="args">Format arguments.</param>
    /// <returns>Formatted localized string.</returns>
    public static string Format(string key, params object[] args)
    {
        return string.Format(Culture ?? CultureInfo.CurrentUICulture, Get(key), args);
    }
}
