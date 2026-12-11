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
