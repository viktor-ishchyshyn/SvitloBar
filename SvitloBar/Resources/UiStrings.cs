using System.Globalization;
using System.Resources;
using SvitloBar.Core.Models;

namespace SvitloBar.Resources;

/// <summary>
/// Provides strongly-typed access to localized UI strings backed by <c>Resources/Strings.resx</c>
/// (Ukrainian by default) and <c>Resources/Strings.en.resx</c> (English).
/// </summary>
public static class UiStrings
{
    private static readonly ResourceManager ResourceManager =
        new("SvitloBar.Resources.Strings", typeof(UiStrings).Assembly);

    private static readonly CultureInfo UkrainianCulture = CultureInfo.GetCultureInfo("uk");
    private static readonly CultureInfo EnglishCulture = CultureInfo.GetCultureInfo("en");

    private static CultureInfo? _culture = UkrainianCulture;
    private static AppLanguage _currentLanguage = AppLanguage.Ukrainian;

    /// <summary>Raised whenever the active UI language changes so live XAML bindings and view models refresh.</summary>
    public static event EventHandler? LanguageChanged;

    /// <summary>Gets or sets an optional culture override for formatting and resource lookup.</summary>
    public static CultureInfo? Culture
    {
        get => _culture;
        set
        {
            _culture = value;
            _currentLanguage = value is not null &&
                               value.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? AppLanguage.English
                : AppLanguage.Ukrainian;
        }
    }

    /// <summary>Currently active UI display language.</summary>
    public static AppLanguage CurrentLanguage => _currentLanguage;

    /// <summary>Indicates whether English UI localization is currently active.</summary>
    public static bool IsEnglish => _currentLanguage == AppLanguage.English;

    /// <summary>
    /// Resolves the initial UI language from Windows UI culture: Ukrainian for <c>uk</c>, English for all others.
    /// </summary>
    public static AppLanguage DetectSystemLanguage(CultureInfo? culture = null)
    {
        var effectiveCulture = culture ?? CultureInfo.CurrentUICulture;
        return effectiveCulture.TwoLetterISOLanguageName.Equals("uk", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.Ukrainian
            : AppLanguage.English;
    }

    /// <summary>
    /// Switches the active UI language live and notifies subscribed XAML bindings and views.
    /// </summary>
    public static void ApplyLanguage(AppLanguage language, bool forceNotify = false)
    {
        if (!Enum.IsDefined(language))
        {
            language = AppLanguage.Ukrainian;
        }

        bool changed = _currentLanguage != language;
        _currentLanguage = language;
        _culture = language == AppLanguage.English ? EnglishCulture : UkrainianCulture;

        if (changed || forceNotify)
        {
            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }
    }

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

    /// <summary>Format string for countdown badge (e.g. "In 1h 20m").</summary>
    public static string FlyoutCountdownInFormat => Get(nameof(FlyoutCountdownInFormat));

    /// <summary>Format string for next-event caption (e.g. "Outage at 19:00").</summary>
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

    /// <summary>Format string for timeline hover tooltips (e.g. "19:00 - 21:00 · Scheduled outage").</summary>
    public static string TimelineTooltipFormat => Get(nameof(TimelineTooltipFormat));

    /// <summary>Format string for compact card next-event text.</summary>
    public static string CompactNextEventFormat => Get(nameof(CompactNextEventFormat));

    /// <summary>Short status text on compact cards when no outages are scheduled.</summary>
    public static string CompactNoOutagesShort => Get(nameof(CompactNoOutagesShort));

    /// <summary>Short status text on compact cards during emergency outages.</summary>
    public static string CompactEmergencyShort => Get(nameof(CompactEmergencyShort));

    /// <summary>Short status text on compact cards when no data is available.</summary>
    public static string CompactNoDataShort => Get(nameof(CompactNoDataShort));

    /// <summary>Settings window title.</summary>
    public static string SettingsWindowTitle => Get(nameof(SettingsWindowTitle));

    /// <summary>Settings header title.</summary>
    public static string SettingsHeaderTitle => Get(nameof(SettingsHeaderTitle));

    /// <summary>Locations section title in Settings.</summary>
    public static string SettingsLocationsSection => Get(nameof(SettingsLocationsSection));

    /// <summary>Locations section description in Settings.</summary>
    public static string SettingsLocationsDescription => Get(nameof(SettingsLocationsDescription));

    /// <summary>Hint displayed when the region list has not been loaded from the feed yet.</summary>
    public static string SettingsLocationsEmptyFeedHint => Get(nameof(SettingsLocationsEmptyFeedHint));

    /// <summary>Label for the optional profile name field.</summary>
    public static string SettingsProfileLabelHeader => Get(nameof(SettingsProfileLabelHeader));

    /// <summary>Placeholder for the optional profile name input.</summary>
    public static string SettingsProfileLabelPlaceholder => Get(nameof(SettingsProfileLabelPlaceholder));

    /// <summary>Label for the region selector.</summary>
    public static string SettingsRegionHeader => Get(nameof(SettingsRegionHeader));

    /// <summary>Label for the subgroup selector.</summary>
    public static string SettingsGroupHeader => Get(nameof(SettingsGroupHeader));

    /// <summary>Button text to add a new location profile.</summary>
    public static string SettingsAddLocationButton => Get(nameof(SettingsAddLocationButton));

    /// <summary>Button text to save edits to an existing location profile.</summary>
    public static string SettingsSaveEditButton => Get(nameof(SettingsSaveEditButton));

    /// <summary>Button text to cancel profile editing.</summary>
    public static string SettingsCancelEditButton => Get(nameof(SettingsCancelEditButton));

    /// <summary>Badge text marking the primary profile.</summary>
    public static string SettingsPrimaryBadge => Get(nameof(SettingsPrimaryBadge));

    /// <summary>Tooltip for setting a profile as primary.</summary>
    public static string SettingsSetPrimaryTooltip => Get(nameof(SettingsSetPrimaryTooltip));

    /// <summary>Tooltip for editing a location profile.</summary>
    public static string SettingsEditLocationTooltip => Get(nameof(SettingsEditLocationTooltip));

    /// <summary>Tooltip for deleting a location profile.</summary>
    public static string SettingsDeleteLocationTooltip => Get(nameof(SettingsDeleteLocationTooltip));

    /// <summary>Tooltip for moving a secondary location profile up in the list.</summary>
    public static string SettingsMoveUpTooltip => Get(nameof(SettingsMoveUpTooltip));

    /// <summary>Tooltip for moving a secondary location profile down in the list.</summary>
    public static string SettingsMoveDownTooltip => Get(nameof(SettingsMoveDownTooltip));

    /// <summary>Validation message shown when attempting to add a duplicate region+group pair.</summary>
    public static string SettingsDuplicateProfileWarning => Get(nameof(SettingsDuplicateProfileWarning));

    /// <summary>Validation message shown when region or subgroup is not selected.</summary>
    public static string SettingsValidationSelectRegionGroup => Get(nameof(SettingsValidationSelectRegionGroup));

    /// <summary>Notifications section title in Settings.</summary>
    public static string SettingsNotificationsSection => Get(nameof(SettingsNotificationsSection));

    /// <summary>Toggle label for upcoming outage warnings.</summary>
    public static string SettingsOutageWarningToggle => Get(nameof(SettingsOutageWarningToggle));

    /// <summary>Label for upcoming outage warning lead-time selector.</summary>
    public static string SettingsOutageWarningLeadTime => Get(nameof(SettingsOutageWarningLeadTime));

    /// <summary>15-minute warning option label.</summary>
    public static string SettingsMinutesOption15 => Get(nameof(SettingsMinutesOption15));

    /// <summary>30-minute warning option label.</summary>
    public static string SettingsMinutesOption30 => Get(nameof(SettingsMinutesOption30));

    /// <summary>Short unit suffix for minutes input.</summary>
    public static string SettingsMinutesUnit => Get(nameof(SettingsMinutesUnit));

    /// <summary>Tooltip for the custom outage warning minutes input box.</summary>
    public static string SettingsCustomMinutesTooltip => Get(nameof(SettingsCustomMinutesTooltip));

    /// <summary>Toggle label for schedule change alerts.</summary>
    public static string SettingsScheduleChangeToggle => Get(nameof(SettingsScheduleChangeToggle));

    /// <summary>Hint describing scoped schedule change notifications.</summary>
    public static string SettingsScheduleChangeHint => Get(nameof(SettingsScheduleChangeHint));

    /// <summary>Hint when schedule change notifications apply only to the primary location.</summary>
    public static string SettingsScheduleChangeHintPrimary => Get(nameof(SettingsScheduleChangeHintPrimary));

    /// <summary>Hint when schedule change notifications apply to all saved locations.</summary>
    public static string SettingsScheduleChangeHintAll => Get(nameof(SettingsScheduleChangeHintAll));

    /// <summary>Label for the notification location scope selector.</summary>
    public static string SettingsNotificationScopeLabel => Get(nameof(SettingsNotificationScopeLabel));

    /// <summary>Option label to notify only for the primary location.</summary>
    public static string SettingsNotifyPrimaryOnly => Get(nameof(SettingsNotifyPrimaryOnly));

    /// <summary>Option label to notify for all configured locations.</summary>
    public static string SettingsNotifyAllLocations => Get(nameof(SettingsNotifyAllLocations));

    /// <summary>Tooltip for decrementing outage warning minutes by 5.</summary>
    public static string SettingsDecreaseMinutesTooltip => Get(nameof(SettingsDecreaseMinutesTooltip));

    /// <summary>Tooltip for incrementing outage warning minutes by 5.</summary>
    public static string SettingsIncreaseMinutesTooltip => Get(nameof(SettingsIncreaseMinutesTooltip));

    /// <summary>Hero eyebrow caption when an upcoming scheduled outage is next.</summary>
    public static string HeroLabelNextOutage => Get(nameof(HeroLabelNextOutage));

    /// <summary>Hero eyebrow caption during an active scheduled outage.</summary>
    public static string HeroLabelCurrentOutage => Get(nameof(HeroLabelCurrentOutage));

    /// <summary>Hero eyebrow caption when transitioning to a possible-power window.</summary>
    public static string HeroLabelPossiblePower => Get(nameof(HeroLabelPossiblePower));

    /// <summary>Hero eyebrow caption when transitioning to scheduled power restoration.</summary>
    public static string HeroLabelExpectedPower => Get(nameof(HeroLabelExpectedPower));

    /// <summary>Toggle label for alert sounds.</summary>
    public static string SettingsSoundToggle => Get(nameof(SettingsSoundToggle));

    /// <summary>Label for the active alert sound file display.</summary>
    public static string SettingsSoundFileLabel => Get(nameof(SettingsSoundFileLabel));

    /// <summary>Display name of the built-in default alert chime.</summary>
    public static string SettingsSoundDefaultLabel => Get(nameof(SettingsSoundDefaultLabel));

    /// <summary>Button text to browse for a custom audio file.</summary>
    public static string SettingsSoundBrowseButton => Get(nameof(SettingsSoundBrowseButton));

    /// <summary>Button text to reset the alert sound back to default.</summary>
    public static string SettingsSoundResetButton => Get(nameof(SettingsSoundResetButton));

    /// <summary>Tooltip for the compact sound reset button.</summary>
    public static string SettingsSoundResetTooltip => Get(nameof(SettingsSoundResetTooltip));

    /// <summary>File dialog filter for supported custom alert sound formats.</summary>
    public static string SettingsSoundFileFilter => Get(nameof(SettingsSoundFileFilter));

    /// <summary>File dialog title when choosing a custom sound file.</summary>
    public static string SettingsSoundDialogTitle => Get(nameof(SettingsSoundDialogTitle));

    /// <summary>Button text to trigger a test Toast notification and sound.</summary>
    public static string SettingsTestNotificationButton => Get(nameof(SettingsTestNotificationButton));

    /// <summary>System section title in Settings.</summary>
    public static string SettingsSystemSection => Get(nameof(SettingsSystemSection));

    /// <summary>Toggle label for Windows Registry autostart.</summary>
    public static string SettingsAutostartToggle => Get(nameof(SettingsAutostartToggle));

    /// <summary>Hint explaining user-level autostart without admin elevation.</summary>
    public static string SettingsAutostartHint => Get(nameof(SettingsAutostartHint));

    /// <summary>Label for the taskbar host presentation mode section.</summary>
    public static string SettingsTaskbarModeLabel => Get(nameof(SettingsTaskbarModeLabel));

    /// <summary>Option label for Stage 1 system tray icon mode.</summary>
    public static string SettingsTaskbarModeTrayOnly => Get(nameof(SettingsTaskbarModeTrayOnly));

    /// <summary>Option label for experimental Stage 2 taskbar widget mode.</summary>
    public static string SettingsTaskbarModeWidgetSoon => Get(nameof(SettingsTaskbarModeWidgetSoon));

    /// <summary>Advisory note displayed below the taskbar presentation mode selector.</summary>
    public static string SettingsTaskbarModeHint => Get(nameof(SettingsTaskbarModeHint));

    /// <summary>Label for the application UI theme selector in Settings.</summary>
    public static string SettingsThemeLabel => Get(nameof(SettingsThemeLabel));

    /// <summary>Option label for System UI theme mode.</summary>
    public static string SettingsThemeSystem => Get(nameof(SettingsThemeSystem));

    /// <summary>Option label for Light UI theme mode.</summary>
    public static string SettingsThemeLight => Get(nameof(SettingsThemeLight));

    /// <summary>Option label for Dark UI theme mode.</summary>
    public static string SettingsThemeDark => Get(nameof(SettingsThemeDark));

    /// <summary>Label for the application UI language selector in Settings.</summary>
    public static string SettingsLanguageLabel => Get(nameof(SettingsLanguageLabel));

    /// <summary>Option label for Ukrainian UI language.</summary>
    public static string SettingsLanguageUkrainian => Get(nameof(SettingsLanguageUkrainian));

    /// <summary>Option label for English UI language.</summary>
    public static string SettingsLanguageEnglish => Get(nameof(SettingsLanguageEnglish));

    /// <summary>Compact widget label when no outages are scheduled today.</summary>
    public static string WidgetStatusNoOutages => Get(nameof(WidgetStatusNoOutages));

    /// <summary>Compact widget label when feed data is offline.</summary>
    public static string WidgetStatusOffline => Get(nameof(WidgetStatusOffline));

    /// <summary>Compact widget label when no schedule data is available.</summary>
    public static string WidgetStatusNoData => Get(nameof(WidgetStatusNoData));

    /// <summary>Primary button text to save Settings.</summary>
    public static string SettingsSaveButton => Get(nameof(SettingsSaveButton));

    /// <summary>Secondary button text to close Settings without saving.</summary>
    public static string SettingsCancelButton => Get(nameof(SettingsCancelButton));

    /// <summary>Tooltip for the Settings window close button.</summary>
    public static string SettingsCloseTooltip => Get(nameof(SettingsCloseTooltip));

    /// <summary>Confirmation dialog title when closing Settings with unsaved changes.</summary>
    public static string SettingsUnsavedTitle => Get(nameof(SettingsUnsavedTitle));

    /// <summary>Confirmation dialog description when closing Settings with unsaved changes.</summary>
    public static string SettingsUnsavedMessage => Get(nameof(SettingsUnsavedMessage));

    /// <summary>Confirmation dialog button to discard unsaved changes.</summary>
    public static string SettingsDontSaveButton => Get(nameof(SettingsDontSaveButton));

    /// <summary>Toast title format for upcoming outage alerts.</summary>
    public static string NotificationUpcomingOutageTitle => Get(nameof(NotificationUpcomingOutageTitle));

    /// <summary>Toast body format for upcoming outage alerts.</summary>
    public static string NotificationUpcomingOutageBody => Get(nameof(NotificationUpcomingOutageBody));

    /// <summary>Toast title format for schedule change alerts.</summary>
    public static string NotificationScheduleChangedTitle => Get(nameof(NotificationScheduleChangedTitle));

    /// <summary>Toast detail phrase when today's schedule changed.</summary>
    public static string NotificationScheduleTodayChanged => Get(nameof(NotificationScheduleTodayChanged));

    /// <summary>Toast detail phrase when tomorrow's schedule was newly published.</summary>
    public static string NotificationScheduleTomorrowPublished => Get(nameof(NotificationScheduleTomorrowPublished));

    /// <summary>Toast detail phrase when tomorrow's schedule was modified.</summary>
    public static string NotificationScheduleTomorrowChanged => Get(nameof(NotificationScheduleTomorrowChanged));

    /// <summary>Toast detail phrase when regional emergency shutdowns started.</summary>
    public static string NotificationEmergencyStarted => Get(nameof(NotificationEmergencyStarted));

    /// <summary>Toast detail phrase when regional emergency shutdowns ended.</summary>
    public static string NotificationEmergencyEnded => Get(nameof(NotificationEmergencyEnded));

    /// <summary>Toast detail format listing newly added outage intervals.</summary>
    public static string NotificationIntervalsAddedFormat => Get(nameof(NotificationIntervalsAddedFormat));

    /// <summary>Toast detail format listing removed outage intervals.</summary>
    public static string NotificationIntervalsRemovedFormat => Get(nameof(NotificationIntervalsRemovedFormat));

    /// <summary>Toast detail format listing newly published tomorrow outage intervals.</summary>
    public static string NotificationTomorrowOutagesFormat => Get(nameof(NotificationTomorrowOutagesFormat));

    /// <summary>Toast detail phrase when newly published tomorrow schedule has no outages.</summary>
    public static string NotificationTomorrowNoOutages => Get(nameof(NotificationTomorrowNoOutages));

    public static string SettingsWriteFailed => Get(nameof(SettingsWriteFailed));

    /// <summary>Toast title for test notifications triggered from Settings.</summary>
    public static string NotificationTestTitle => Get(nameof(NotificationTestTitle));

    /// <summary>Toast body for test notifications triggered from Settings.</summary>
    public static string NotificationTestBody => Get(nameof(NotificationTestBody));

    /// <summary>First-run onboarding window title.</summary>
    public static string FirstRunWindowTitle => Get(nameof(FirstRunWindowTitle));

    /// <summary>First-run welcome headline.</summary>
    public static string FirstRunWelcomeTitle => Get(nameof(FirstRunWelcomeTitle));

    /// <summary>First-run short welcome subtitle.</summary>
    public static string FirstRunWelcomeSubtitle => Get(nameof(FirstRunWelcomeSubtitle));

    /// <summary>First-run primary location section title.</summary>
    public static string FirstRunLocationSection => Get(nameof(FirstRunLocationSection));

    /// <summary>First-run subtle loading message while fetching regions from feed.</summary>
    public static string FirstRunLoadingFeedHint => Get(nameof(FirstRunLoadingFeedHint));

    /// <summary>First-run offline error notice when the region list could not be loaded.</summary>
    public static string FirstRunOfflineFeedHint => Get(nameof(FirstRunOfflineFeedHint));

    /// <summary>First-run retry button label for reloading regions.</summary>
    public static string FirstRunRetryButton => Get(nameof(FirstRunRetryButton));

    /// <summary>First-run primary action button to save setup and open SvitloBar.</summary>
    public static string FirstRunStartButton => Get(nameof(FirstRunStartButton));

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
