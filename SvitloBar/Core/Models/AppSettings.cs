namespace SvitloBar.Core.Models;

/// <summary>
/// Persisted user configuration stored in <c>%LocalAppData%\SvitloBar\settings.json</c>.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// Default region slug assigned on initial setup.
    /// </summary>
    public const string DefaultRegionId = "lvivska-oblast";

    /// <summary>
    /// Default subgroup assigned on initial setup.
    /// </summary>
    public const string DefaultGroupId = "1.1";

    /// <summary>
    /// Default upcoming outage warning lead time in minutes.
    /// </summary>
    public const int DefaultOutageWarningMinutes = 15;

    /// <summary>
    /// Minimum allowed upcoming outage warning lead time in minutes.
    /// </summary>
    public const int MinOutageWarningMinutes = 1;

    /// <summary>
    /// Maximum allowed upcoming outage warning lead time in minutes.
    /// </summary>
    public const int MaxOutageWarningMinutes = 120;

    /// <summary>
    /// Quick preset lead-time options (in minutes) for upcoming outage alerts.
    /// </summary>
    public static readonly IReadOnlyList<int> SupportedWarningMinutes = [15, 30];

    /// <summary>
    /// Saved location profiles. Exactly one profile is marked as primary after normalization.
    /// </summary>
    public List<LocationProfile> Profiles { get; set; } = [];

    /// <summary>
    /// Whether secondary compact location cards are expanded in the flyout.
    /// </summary>
    public bool SecondaryCardsExpanded { get; set; } = true;

    /// <summary>
    /// Whether the flyout window remains open when losing focus.
    /// </summary>
    public bool FlyoutPinned { get; set; }

    /// <summary>
    /// Whether upcoming outage warning notifications are enabled.
    /// </summary>
    public bool OutageWarningEnabled { get; set; } = true;

    /// <summary>
    /// Lead time in minutes before a scheduled outage to fire a warning notification (1 to 120).
    /// </summary>
    public int OutageWarningMinutes { get; set; } = DefaultOutageWarningMinutes;

    /// <summary>
    /// Whether schedule change notifications for selected location profiles are enabled.
    /// </summary>
    public bool ScheduleChangeAlertsEnabled { get; set; } = true;

    /// <summary>
    /// When <c>true</c>, outage warnings and schedule change notifications trigger only for the primary location;
    /// when <c>false</c>, notifications trigger for all configured location profiles.
    /// </summary>
    public bool NotifyOnlyPrimaryLocation { get; set; } = true;

    /// <summary>
    /// Whether sound alerts are enabled alongside Toast notifications.
    /// </summary>
    public bool SoundAlertsEnabled { get; set; } = true;

    /// <summary>
    /// Optional path to a custom <c>.wav</c> or <c>.mp3</c> alert audio file.
    /// </summary>
    public string? CustomSoundPath { get; set; }

    /// <summary>
    /// Whether SvitloBar is configured to start automatically with Windows.
    /// </summary>
    public bool AutostartEnabled { get; set; } = true;

    /// <summary>
    /// Tracks whether first-run initialization (such as initial autostart registration) has completed.
    /// </summary>
    public bool FirstRunCompleted { get; set; }

    /// <summary>
    /// Active taskbar presentation host (Stage 1 TrayIcon or Stage 2 TaskbarWidget).
    /// </summary>
    public StatusHostMode HostMode { get; set; } = StatusHostMode.TrayIcon;

    /// <summary>
    /// Application UI theme preference (System default, Light, or Dark).
    /// </summary>
    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;

    /// <summary>
    /// Application UI language (Ukrainian by default, or English).
    /// </summary>
    public AppLanguage Language { get; set; } = AppLanguage.Ukrainian;

    /// <summary>
    /// Whether hovering the Stage 2 taskbar widget automatically opens the flyout.
    /// </summary>
    public bool WidgetHoverOpensFlyout { get; set; }

    public FlyoutShortcut Shortcut { get; set; } = new();

    public bool AutomaticUpdateChecks { get; set; } = true;

    /// <summary>
    /// Creates a new <see cref="AppSettings"/> instance populated with valid defaults.
    /// </summary>
    /// <returns>Default application settings.</returns>
    public static AppSettings CreateDefault()
    {
        var settings = new AppSettings
        {
            Profiles =
            [
                new LocationProfile
                {
                    Id = Guid.NewGuid(),
                    Label = string.Empty,
                    RegionId = DefaultRegionId,
                    GroupId = DefaultGroupId,
                    IsPrimary = true
                }
            ]
        };

        settings.Normalize();
        return settings;
    }

    /// <summary>
    /// Enforces configuration invariants (valid warning minutes, non-empty profiles, and a single primary profile).
    /// </summary>
    public void Normalize()
    {
        if (Shortcut is null || !Shortcut.IsValid())
        {
            Shortcut = new();
        }

        if (OutageWarningMinutes < MinOutageWarningMinutes || OutageWarningMinutes > MaxOutageWarningMinutes)
        {
            OutageWarningMinutes = DefaultOutageWarningMinutes;
        }

        if (!Enum.IsDefined(HostMode))
        {
            HostMode = StatusHostMode.TrayIcon;
        }

        if (!Enum.IsDefined(ThemeMode))
        {
            ThemeMode = AppThemeMode.System;
        }

        if (!Enum.IsDefined(Language))
        {
            Language = AppLanguage.Ukrainian;
        }

        CustomSoundPath = string.IsNullOrWhiteSpace(CustomSoundPath)
            ? null
            : CustomSoundPath.Trim();

        Profiles ??= [];

        var cleaned = new List<LocationProfile>(Profiles.Count);
        var seenIds = new HashSet<Guid>();

        foreach (var profile in Profiles)
        {
            if (profile is null)
            {
                continue;
            }

            var regionId = profile.RegionId?.Trim() ?? string.Empty;
            var groupId = profile.GroupId?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(regionId) || string.IsNullOrWhiteSpace(groupId))
            {
                continue;
            }

            var id = profile.Id == Guid.Empty || !seenIds.Add(profile.Id)
                ? Guid.NewGuid()
                : profile.Id;

            seenIds.Add(id);

            cleaned.Add(profile with
            {
                Id = id,
                Label = profile.Label?.Trim() ?? string.Empty,
                RegionId = regionId,
                GroupId = groupId
            });
        }

        if (cleaned.Count == 0)
        {
            cleaned.Add(new LocationProfile
            {
                Id = Guid.NewGuid(),
                Label = string.Empty,
                RegionId = DefaultRegionId,
                GroupId = DefaultGroupId,
                IsPrimary = true
            });
        }

        int primaryIndex = cleaned.FindIndex(p => p.IsPrimary);
        if (primaryIndex < 0)
        {
            primaryIndex = 0;
        }

        for (int i = 0; i < cleaned.Count; i++)
        {
            bool shouldBePrimary = i == primaryIndex;
            if (cleaned[i].IsPrimary != shouldBePrimary)
            {
                cleaned[i] = cleaned[i] with { IsPrimary = shouldBePrimary };
            }
        }

        Profiles = cleaned;
    }

    internal AppSettings NormalizedCopy()
    {
        var copy = (AppSettings)MemberwiseClone();
        // Normalize builds a new list of immutable profiles.
        copy.Normalize();
        return copy;
    }

    /// <summary>
    /// Reads the primary location without modifying the profile list.
    /// </summary>
    /// <returns>The active primary <see cref="LocationProfile"/>.</returns>
    public LocationProfile GetPrimaryProfile()
    {
        return Profiles.FirstOrDefault(p => p.IsPrimary) ?? Profiles.FirstOrDefault() ?? CreateDefault().Profiles[0];
    }
}
