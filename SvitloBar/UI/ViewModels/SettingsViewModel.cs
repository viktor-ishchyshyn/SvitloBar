using System.Collections.ObjectModel;
using System.IO;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Resources;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// Selectable region entry populated from the schedule feed (using localized Ukrainian region names)
/// with its dynamically available naturally sorted subgroups.
/// </summary>
public sealed record RegionOption(
    string RegionId,
    string DisplayName,
    IReadOnlyList<string> Groups)
{
    /// <inheritdoc />
    public override string ToString() => DisplayName;
}

/// <summary>
/// Editable row model representing a saved location profile inside the Settings locations list.
/// </summary>
public sealed class ProfileListItemViewModel : ObservableObject
{
    private string _label;
    private string _regionId;
    private string _regionDisplayName;
    private string _groupId;
    private bool _isPrimary;
    private bool _isBeingEdited;
    private bool _canMoveUp;
    private bool _canMoveDown;

    /// <summary>Stable profile identifier.</summary>
    public Guid Id { get; }

    /// <summary>Optional user-defined label (e.g. "Home", "Office").</summary>
    public string Label
    {
        get => _label;
        set
        {
            if (SetProperty(ref _label, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(Subtitle));
            }
        }
    }

    /// <summary>Canonical region slug (e.g. <c>lvivska-oblast</c>).</summary>
    public string RegionId
    {
        get => _regionId;
        set => SetProperty(ref _regionId, value);
    }

    /// <summary>Localized Ukrainian region name.</summary>
    public string RegionDisplayName
    {
        get => _regionDisplayName;
        set
        {
            if (SetProperty(ref _regionDisplayName, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(Subtitle));
            }
        }
    }

    /// <summary>Subgroup identifier (e.g. <c>1.1</c>).</summary>
    public string GroupId
    {
        get => _groupId;
        set
        {
            if (SetProperty(ref _groupId, value))
            {
                OnPropertyChanged(nameof(GroupBadgeText));
            }
        }
    }

    /// <summary>Whether this profile is marked as the primary location.</summary>
    public bool IsPrimary
    {
        get => _isPrimary;
        set => SetProperty(ref _isPrimary, value);
    }

    /// <summary>Whether this profile is currently loaded in the inline editor.</summary>
    public bool IsBeingEdited
    {
        get => _isBeingEdited;
        set => SetProperty(ref _isBeingEdited, value);
    }

    /// <summary>Whether this secondary profile can move up in the secondary locations list.</summary>
    public bool CanMoveUp
    {
        get => _canMoveUp;
        set => SetProperty(ref _canMoveUp, value);
    }

    /// <summary>Whether this secondary profile can move down in the secondary locations list.</summary>
    public bool CanMoveDown
    {
        get => _canMoveDown;
        set => SetProperty(ref _canMoveDown, value);
    }

    /// <summary>Primary display title (custom label if provided, otherwise region name).</summary>
    public string DisplayTitle => string.IsNullOrWhiteSpace(Label) ? RegionDisplayName : Label;

    /// <summary>Region subtitle when a custom label is set, otherwise empty.</summary>
    public string Subtitle => string.IsNullOrWhiteSpace(Label) ? string.Empty : RegionDisplayName;

    /// <summary>Localized queue badge text.</summary>
    public string GroupBadgeText => UiStrings.Format(nameof(UiStrings.FlyoutGroupBadgeFormat), GroupId);

    /// <summary>Initializes a new <see cref="ProfileListItemViewModel"/>.</summary>
    public ProfileListItemViewModel(
        Guid id,
        string label,
        string regionId,
        string regionDisplayName,
        string groupId,
        bool isPrimary)
    {
        Id = id;
        _label = label;
        _regionId = regionId;
        _regionDisplayName = regionDisplayName;
        _groupId = groupId;
        _isPrimary = isPrimary;
    }

    /// <summary>Notifies bindings to re-evaluate localized badge text after a live language switch.</summary>
    public void RefreshLocalizedText() => OnPropertyChanged(nameof(GroupBadgeText));

    /// <summary>Converts this row back into a persisted <see cref="LocationProfile"/>.</summary>
    public LocationProfile ToModel() => new()
    {
        Id = Id,
        Label = Label.Trim(),
        RegionId = RegionId.Trim(),
        GroupId = GroupId.Trim(),
        IsPrimary = IsPrimary
    };
}

/// <summary>
/// ViewModel driving <c>SettingsWindow</c>: manages multi-location profiles (across different regions or
/// multiple queues in the same region), notification and sound preferences, and Windows autostart.
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    private const int WarningMinutesStep = 5;

    private static readonly string[] FallbackGroups =
    [
        "1.1", "1.2", "2.1", "2.2", "3.1", "3.2",
        "4.1", "4.2", "5.1", "5.2", "6.1", "6.2"
    ];

    private AppSettings _baselineSettings;
    private ScheduleFeed? _latestFeed;
    private readonly Action<AppSettings> _saveSettingsAction;
    private readonly Func<FlyoutShortcut, bool>? _tryApplyShortcut;
    private bool _automaticUpdateChecks;
    private bool _shortcutUnavailable;
    private FlyoutShortcut _shortcut = new();
    private readonly Action<bool, string?>? _testNotificationAction;
    private readonly Func<string?>? _browseSoundFileAction;
    private readonly Action<AppThemeMode>? _previewThemeAction;
    private readonly Action<AppLanguage>? _previewLanguageAction;

    private RegionOption? _selectedRegion;
    private string? _selectedGroup;
    private string _editorLabel = string.Empty;
    private Guid? _editingProfileId;
    private string _validationMessage = string.Empty;
    private bool _isFeedLoaded;
    private bool _suppressDirtyNotifications;

    private bool _outageWarningEnabled;
    private int _outageWarningMinutes;
    private string _outageWarningMinutesText = AppSettings.DefaultOutageWarningMinutes.ToString();
    private bool _scheduleChangeAlertsEnabled;
    private bool _notifyOnlyPrimaryLocation = true;
    private bool _soundAlertsEnabled;
    private string? _customSoundPath;
    private bool _autostartEnabled;
    private bool _widgetHoverOpensFlyout;
    private StatusHostMode _hostMode = StatusHostMode.TrayIcon;
    private AppThemeMode _themeMode = AppThemeMode.System;
    private AppLanguage _language = AppLanguage.Ukrainian;

    /// <summary>
    /// Raised when the Settings window should close (after saving or canceling).
    /// </summary>
    public event EventHandler? CloseRequested;

    public event EventHandler? ShortcutRejected;

    /// <summary>Saved location profiles currently configured by the user.</summary>
    public ObservableCollection<ProfileListItemViewModel> Profiles { get; } = [];

    /// <summary>Available regions from the latest feed (or fallback entries if offline before first fetch).</summary>
    public ObservableCollection<RegionOption> AvailableRegions { get; } = [];

    /// <summary>Subgroups dynamically available for <see cref="SelectedRegion"/>.</summary>
    public ObservableCollection<string> AvailableGroups { get; } = [];

    /// <summary>Whether the upstream feed has been loaded and populated the full region directory.</summary>
    public bool IsFeedLoaded
    {
        get => _isFeedLoaded;
        private set => SetProperty(ref _isFeedLoaded, value);
    }

    /// <summary>Currently selected region in the Add/Edit location form.</summary>
    public RegionOption? SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            if (SetProperty(ref _selectedRegion, value))
            {
                ValidationMessage = string.Empty;
                SyncGroupsForSelectedRegion(preferredGroupId: null);
                AddOrUpdateProfileCommand.RaiseCanExecuteChanged();
                if (IsEditingProfile)
                {
                    NotifyDirtyStateChanged();
                }
            }
        }
    }

    /// <summary>Currently selected subgroup in the Add/Edit location form.</summary>
    public string? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (SetProperty(ref _selectedGroup, value))
            {
                ValidationMessage = string.Empty;
                AddOrUpdateProfileCommand.RaiseCanExecuteChanged();
                if (IsEditingProfile)
                {
                    NotifyDirtyStateChanged();
                }
            }
        }
    }

    /// <summary>Optional custom profile label typed into the Add/Edit location form.</summary>
    public string EditorLabel
    {
        get => _editorLabel;
        set
        {
            if (SetProperty(ref _editorLabel, value) && IsEditingProfile)
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Indicates whether the inline location editor is modifying an existing profile.</summary>
    public bool IsEditingProfile => _editingProfileId.HasValue;

    /// <summary>Dynamic submit button text ("Add location" vs. "Update location").</summary>
    public string EditorPrimaryButtonText => IsEditingProfile
        ? UiStrings.SettingsSaveEditButton
        : UiStrings.SettingsAddLocationButton;

    /// <summary>Inline validation feedback for duplicate or incomplete profile entries.</summary>
    public string ValidationMessage
    {
        get => _validationMessage;
        private set => SetProperty(ref _validationMessage, value);
    }

    /// <summary>Whether profiles can be deleted (at least one profile must always remain).</summary>
    public bool CanDeleteProfile => Profiles.Count > 1;

    /// <summary>Whether any setting or location profile differs from the saved baseline.</summary>
    public bool HasUnsavedChanges => ComputeHasUnsavedChanges();

    /// <summary>Whether upcoming outage warning Toast notifications are enabled.</summary>
    public bool OutageWarningEnabled
    {
        get => _outageWarningEnabled;
        set
        {
            if (SetProperty(ref _outageWarningEnabled, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Upcoming outage warning lead time in minutes (1 to 120).</summary>
    public int OutageWarningMinutes
    {
        get => _outageWarningMinutes;
        set
        {
            int normalized = Math.Clamp(value, AppSettings.MinOutageWarningMinutes, AppSettings.MaxOutageWarningMinutes);
            if (SetProperty(ref _outageWarningMinutes, normalized))
            {
                string formatted = normalized.ToString();
                if (_outageWarningMinutesText != formatted)
                {
                    _outageWarningMinutesText = formatted;
                    OnPropertyChanged(nameof(OutageWarningMinutesText));
                }

                DecreaseWarningMinutesCommand?.RaiseCanExecuteChanged();
                IncreaseWarningMinutesCommand?.RaiseCanExecuteChanged();
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Editable text representation of <see cref="OutageWarningMinutes"/> (1..120) for numeric input.</summary>
    public string OutageWarningMinutesText
    {
        get => _outageWarningMinutesText;
        set
        {
            string raw = value ?? string.Empty;
            if (!SetProperty(ref _outageWarningMinutesText, raw))
            {
                return;
            }

            if (int.TryParse(raw.Trim(), out int parsed) &&
                parsed >= AppSettings.MinOutageWarningMinutes &&
                parsed <= AppSettings.MaxOutageWarningMinutes)
            {
                if (_outageWarningMinutes != parsed)
                {
                    _outageWarningMinutes = parsed;
                    OnPropertyChanged(nameof(OutageWarningMinutes));
                    DecreaseWarningMinutesCommand?.RaiseCanExecuteChanged();
                    IncreaseWarningMinutesCommand?.RaiseCanExecuteChanged();
                    NotifyDirtyStateChanged();
                }
            }
        }
    }

    /// <summary>Whether notifications are scoped strictly to the primary location (<c>true</c>) or all saved locations (<c>false</c>).</summary>
    public bool NotifyOnlyPrimaryLocation
    {
        get => _notifyOnlyPrimaryLocation;
        set
        {
            if (SetProperty(ref _notifyOnlyPrimaryLocation, value))
            {
                OnPropertyChanged(nameof(IsNotifyPrimaryOnly));
                OnPropertyChanged(nameof(IsNotifyAllLocations));
                OnPropertyChanged(nameof(ScheduleChangeHintText));
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>RadioButton binding helper for primary-only notifications.</summary>
    public bool IsNotifyPrimaryOnly
    {
        get => NotifyOnlyPrimaryLocation;
        set
        {
            if (value)
            {
                NotifyOnlyPrimaryLocation = true;
            }
        }
    }

    /// <summary>RadioButton binding helper for all-locations notifications.</summary>
    public bool IsNotifyAllLocations
    {
        get => !NotifyOnlyPrimaryLocation;
        set
        {
            if (value)
            {
                NotifyOnlyPrimaryLocation = false;
            }
        }
    }

    /// <summary>Dynamic hint under the schedule-change toggle aligned with <see cref="NotifyOnlyPrimaryLocation"/>.</summary>
    public string ScheduleChangeHintText => NotifyOnlyPrimaryLocation
        ? UiStrings.SettingsScheduleChangeHintPrimary
        : UiStrings.SettingsScheduleChangeHintAll;

    /// <summary>Whether schedule-change alerts for configured profiles are enabled.</summary>
    public bool ScheduleChangeAlertsEnabled
    {
        get => _scheduleChangeAlertsEnabled;
        set
        {
            if (SetProperty(ref _scheduleChangeAlertsEnabled, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Whether sound alerts are enabled alongside Toast notifications.</summary>
    public bool SoundAlertsEnabled
    {
        get => _soundAlertsEnabled;
        set
        {
            if (SetProperty(ref _soundAlertsEnabled, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Optional full path to a custom <c>.wav</c> or <c>.mp3</c> alert sound.</summary>
    public string? CustomSoundPath
    {
        get => _customSoundPath;
        set
        {
            string? normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (SetProperty(ref _customSoundPath, normalized))
            {
                OnPropertyChanged(nameof(HasCustomSound));
                OnPropertyChanged(nameof(SoundDisplayName));
                OnPropertyChanged(nameof(SoundFullPathTooltip));
                ResetSoundCommand.RaiseCanExecuteChanged();
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Whether a custom sound file is currently configured.</summary>
    public bool HasCustomSound => !string.IsNullOrWhiteSpace(CustomSoundPath);

    /// <summary>Compact display name of the active sound (custom filename or default chime label).</summary>
    public string SoundDisplayName => HasCustomSound
        ? Path.GetFileName(CustomSoundPath!)
        : UiStrings.SettingsSoundDefaultLabel;

    /// <summary>Tooltip showing full path for custom audio files or default chime label.</summary>
    public string SoundFullPathTooltip => HasCustomSound
        ? CustomSoundPath!
        : UiStrings.SettingsSoundDefaultLabel;

    /// <summary>Whether Windows Registry autostart is enabled.</summary>
    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set
        {
            if (SetProperty(ref _autostartEnabled, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>Whether pointing at the widget opens the flyout.</summary>
    public bool WidgetHoverOpensFlyout
    {
        get => _widgetHoverOpensFlyout;
        set
        {
            if (SetProperty(ref _widgetHoverOpensFlyout, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    public StatusHostMode HostMode
    {
        get => _hostMode;
        set
        {
            StatusHostMode normalized = Enum.IsDefined(value) ? value : StatusHostMode.TrayIcon;
            if (SetProperty(ref _hostMode, normalized))
            {
                OnPropertyChanged(nameof(IsTrayIconHostMode));
                OnPropertyChanged(nameof(IsTaskbarWidgetHostMode));
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>RadioButton binding helper for Stage 1 system tray icon mode.</summary>
    public bool IsTrayIconHostMode
    {
        get => HostMode == StatusHostMode.TrayIcon;
        set
        {
            if (value)
            {
                HostMode = StatusHostMode.TrayIcon;
            }
        }
    }

    /// <summary>RadioButton binding helper for Stage 2 Windows 11 taskbar widget mode.</summary>
    public bool IsTaskbarWidgetHostMode
    {
        get => HostMode == StatusHostMode.TaskbarWidget;
        set
        {
            if (value)
            {
                HostMode = StatusHostMode.TaskbarWidget;
            }
        }
    }

    /// <summary>Selected UI color theme (System default, Light, or Dark).</summary>
    public AppThemeMode ThemeMode
    {
        get => _themeMode;
        set
        {
            AppThemeMode normalized = Enum.IsDefined(value) ? value : AppThemeMode.System;
            if (SetProperty(ref _themeMode, normalized))
            {
                OnPropertyChanged(nameof(IsSystemThemeMode));
                OnPropertyChanged(nameof(IsLightThemeMode));
                OnPropertyChanged(nameof(IsDarkThemeMode));
                if (!_suppressDirtyNotifications)
                {
                    _previewThemeAction?.Invoke(normalized);
                }
                NotifyDirtyStateChanged();
            }
        }
    }

    public IReadOnlyList<string> ModifierOptions { get; } =
        [FlyoutShortcut.ControlAlt, FlyoutShortcut.ControlShift, FlyoutShortcut.ControlAltShift];

    public IReadOnlyList<string> KeyOptions { get; } =
        Enumerable.Range('A', 26).Select(i => ((char)i).ToString()).ToArray();

    public UpdateViewModel? Updates { get; init; }

    public bool AutomaticUpdateChecks
    {
        get => _automaticUpdateChecks;
        set
        {
            if (SetProperty(ref _automaticUpdateChecks, value))
            {
                NotifyDirtyStateChanged();
            }
        }
    }

    public bool ShortcutEnabled
    {
        get => _shortcut.Enabled;
        set => EditShortcut(_shortcut with { Enabled = value });
    }

    public string ShortcutModifiers
    {
        get => _shortcut.Modifiers;
        set => EditShortcut(_shortcut with { Modifiers = value });
    }

    public string ShortcutKey
    {
        get => _shortcut.Key;
        set => EditShortcut(_shortcut with { Key = value });
    }

    public bool ShortcutUnavailable
    {
        get => _shortcutUnavailable;
        private set => SetProperty(ref _shortcutUnavailable, value);
    }

    private void EditShortcut(FlyoutShortcut value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (value.IsValid() && SetProperty(ref _shortcut, value, property))
        {
            ShortcutUnavailable = false;
            NotifyDirtyStateChanged();
        }
    }

    /// <summary>RadioButton binding helper for System theme mode.</summary>
    public bool IsSystemThemeMode
    {
        get => ThemeMode == AppThemeMode.System;
        set
        {
            if (value)
            {
                ThemeMode = AppThemeMode.System;
            }
        }
    }

    /// <summary>RadioButton binding helper for Light theme mode.</summary>
    public bool IsLightThemeMode
    {
        get => ThemeMode == AppThemeMode.Light;
        set
        {
            if (value)
            {
                ThemeMode = AppThemeMode.Light;
            }
        }
    }

    /// <summary>RadioButton binding helper for Dark theme mode.</summary>
    public bool IsDarkThemeMode
    {
        get => ThemeMode == AppThemeMode.Dark;
        set
        {
            if (value)
            {
                ThemeMode = AppThemeMode.Dark;
            }
        }
    }

    /// <summary>Selected UI display language (Ukrainian default, or English).</summary>
    public AppLanguage Language
    {
        get => _language;
        set
        {
            AppLanguage normalized = Enum.IsDefined(value) ? value : AppLanguage.Ukrainian;
            if (SetProperty(ref _language, normalized))
            {
                OnPropertyChanged(nameof(IsUkrainianLanguage));
                OnPropertyChanged(nameof(IsEnglishLanguage));
                if (!_suppressDirtyNotifications)
                {
                    _previewLanguageAction?.Invoke(normalized);
                    RefreshLocalizedContent();
                }
                NotifyDirtyStateChanged();
            }
        }
    }

    /// <summary>RadioButton binding helper for Ukrainian UI language.</summary>
    public bool IsUkrainianLanguage
    {
        get => Language == AppLanguage.Ukrainian;
        set
        {
            if (value)
            {
                Language = AppLanguage.Ukrainian;
            }
        }
    }

    /// <summary>RadioButton binding helper for English UI language.</summary>
    public bool IsEnglishLanguage
    {
        get => Language == AppLanguage.English;
        set
        {
            if (value)
            {
                Language = AppLanguage.English;
            }
        }
    }

    /// <summary>Adds a new profile or saves edits to the currently edited profile.</summary>
    public RelayCommand AddOrUpdateProfileCommand { get; }

    /// <summary>Loads an existing profile into the inline editor.</summary>
    public RelayCommand BeginEditProfileCommand { get; }

    /// <summary>Cancels inline profile editing.</summary>
    public RelayCommand CancelEditProfileCommand { get; }

    /// <summary>Marks the specified profile as the primary location.</summary>
    public RelayCommand SetPrimaryProfileCommand { get; }

    /// <summary>Moves a secondary location profile one position higher.</summary>
    public RelayCommand MoveProfileUpCommand { get; }

    /// <summary>Moves a secondary location profile one position lower.</summary>
    public RelayCommand MoveProfileDownCommand { get; }

    /// <summary>Removes the specified profile when more than one profile exists.</summary>
    public RelayCommand DeleteProfileCommand { get; }

    /// <summary>Decrements <see cref="OutageWarningMinutes"/> by 5 minutes (clamped at 1).</summary>
    public RelayCommand DecreaseWarningMinutesCommand { get; }

    /// <summary>Increments <see cref="OutageWarningMinutes"/> by 5 minutes (clamped at 120).</summary>
    public RelayCommand IncreaseWarningMinutesCommand { get; }

    /// <summary>Opens the file browser to select a custom <c>.wav</c>/<c>.mp3</c> sound.</summary>
    public RelayCommand BrowseSoundCommand { get; }

    /// <summary>Resets alert audio back to the built-in default chime.</summary>
    public RelayCommand ResetSoundCommand { get; }

    /// <summary>Sends a test Toast notification using the currently selected notification/sound state.</summary>
    public RelayCommand TestNotificationCommand { get; }

    /// <summary>Persists settings and closes the Settings window.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Closes the Settings window without saving.</summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>
    /// Initializes a new <see cref="SettingsViewModel"/>.
    /// </summary>
    public SettingsViewModel(
        AppSettings currentSettings,
        ScheduleFeed? currentFeed,
        Action<AppSettings> saveSettingsAction,
        Action<bool, string?>? testNotificationAction = null,
        Func<string?>? browseSoundFileAction = null,
        Action<AppThemeMode>? previewThemeAction = null,
        Action<AppLanguage>? previewLanguageAction = null,
        Func<FlyoutShortcut, bool>? tryApplyShortcut = null,
        bool shortcutUnavailable = false)
    {
        ArgumentNullException.ThrowIfNull(currentSettings);
        ArgumentNullException.ThrowIfNull(saveSettingsAction);

        _baselineSettings = currentSettings;
        _latestFeed = currentFeed;
        _saveSettingsAction = saveSettingsAction;
        _tryApplyShortcut = tryApplyShortcut;
        _shortcutUnavailable = shortcutUnavailable;
        _testNotificationAction = testNotificationAction;
        _browseSoundFileAction = browseSoundFileAction;
        _previewThemeAction = previewThemeAction;
        _previewLanguageAction = previewLanguageAction;

        AddOrUpdateProfileCommand = new RelayCommand(AddOrUpdateProfile, CanAddOrUpdateProfile);
        BeginEditProfileCommand = new RelayCommand(ExecuteBeginEditProfile);
        CancelEditProfileCommand = new RelayCommand(CancelEditProfile);
        SetPrimaryProfileCommand = new RelayCommand(ExecuteSetPrimaryProfile);
        MoveProfileUpCommand = new RelayCommand(ExecuteMoveProfileUp, CanExecuteMoveProfileUp);
        MoveProfileDownCommand = new RelayCommand(ExecuteMoveProfileDown, CanExecuteMoveProfileDown);
        DeleteProfileCommand = new RelayCommand(ExecuteDeleteProfile, _ => CanDeleteProfile);
        DecreaseWarningMinutesCommand = new RelayCommand(
            () => OutageWarningMinutes = Math.Max(AppSettings.MinOutageWarningMinutes, OutageWarningMinutes - WarningMinutesStep),
            () => OutageWarningMinutes > AppSettings.MinOutageWarningMinutes);
        IncreaseWarningMinutesCommand = new RelayCommand(
            () => OutageWarningMinutes = Math.Min(AppSettings.MaxOutageWarningMinutes, OutageWarningMinutes + WarningMinutesStep),
            () => OutageWarningMinutes < AppSettings.MaxOutageWarningMinutes);
        BrowseSoundCommand = new RelayCommand(ExecuteBrowseSound);
        ResetSoundCommand = new RelayCommand(() => CustomSoundPath = null, () => HasCustomSound);
        TestNotificationCommand = new RelayCommand(() => _testNotificationAction?.Invoke(SoundAlertsEnabled, CustomSoundPath));
        SaveCommand = new RelayCommand(SaveAndClose);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));

        LoadFromSettings(currentSettings, currentFeed);
    }

    /// <summary>
    /// Refreshes available regions and subgroups when a fresh schedule feed arrives while Settings is open.
    /// </summary>
    public void RefreshFeedIfChanged(ScheduleFeed? feed)
    {
        // A 304 response updates the timestamp but shares the same region map.
        if (!ReferenceEquals(_latestFeed?.Regions, feed?.Regions))
        {
            RefreshAvailableRegions(feed);
        }
    }

    public void RefreshAvailableRegions(ScheduleFeed? feed)
    {
        _latestFeed = feed;
        string? previousRegionId = SelectedRegion?.RegionId;
        string? previousGroupId = SelectedGroup;

        PopulateRegionOptions(feed, Profiles.Select(p => p.ToModel()).ToArray());

        foreach (var profile in Profiles)
        {
            var matched = AvailableRegions.FirstOrDefault(r =>
                r.RegionId.Equals(profile.RegionId, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                profile.RegionDisplayName = matched.DisplayName;
            }
        }

        var nextRegion = AvailableRegions.FirstOrDefault(r =>
            r.RegionId.Equals(previousRegionId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableRegions.FirstOrDefault();

        _selectedRegion = nextRegion;
        OnPropertyChanged(nameof(SelectedRegion));
        SyncGroupsForSelectedRegion(previousGroupId);
        AddOrUpdateProfileCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Refreshes all ViewModel-bound localized text and region display names after a live language switch.
    /// </summary>
    public void RefreshLocalizedContent()
    {
        RefreshAvailableRegions(_latestFeed);

        foreach (var profile in Profiles)
        {
            profile.RefreshLocalizedText();
        }

        OnPropertyChanged(nameof(EditorPrimaryButtonText));
        OnPropertyChanged(nameof(ScheduleChangeHintText));
        OnPropertyChanged(nameof(SoundDisplayName));
        OnPropertyChanged(nameof(SoundFullPathTooltip));
    }

    /// <summary>
    /// Clamps and synchronizes <see cref="OutageWarningMinutesText"/> back to a valid integer in 1..120
    /// (invoked when the custom minutes input loses focus or right before saving).
    /// </summary>
    public void NormalizeWarningMinutesText()
    {
        if (int.TryParse(_outageWarningMinutesText?.Trim(), out int parsed))
        {
            OutageWarningMinutes = Math.Clamp(
                parsed,
                AppSettings.MinOutageWarningMinutes,
                AppSettings.MaxOutageWarningMinutes);
        }

        string formatted = OutageWarningMinutes.ToString();
        if (_outageWarningMinutesText != formatted)
        {
            _outageWarningMinutesText = formatted;
            OnPropertyChanged(nameof(OutageWarningMinutesText));
        }
    }

    /// <summary>
    /// Persists all current edits without raising <see cref="CloseRequested"/> and updates the clean baseline.
    /// Automatically applies any valid in-progress location edit before persisting.
    /// </summary>
    /// <returns><c>true</c> if settings were saved; <c>false</c> if an active location edit failed validation.</returns>
    public bool Save()
    {
        if (IsEditingProfile && !TryApplyAddOrUpdateProfile())
        {
            return false;
        }

        NormalizeWarningMinutesText();
        var updated = BuildUpdatedSettings();
        ShortcutUnavailable = _tryApplyShortcut?.Invoke(updated.Shortcut) == false;
        if (ShortcutUnavailable)
        {
            ShortcutRejected?.Invoke(this, EventArgs.Empty);
            return false;
        }

        _saveSettingsAction(updated);
        _baselineSettings = CloneNormalized(updated);
        NotifyDirtyStateChanged();
        return true;
    }

    /// <summary>
    /// Builds a normalized <see cref="AppSettings"/> snapshot reflecting all current edits.
    /// </summary>
    public AppSettings BuildUpdatedSettings()
    {
        var updated = new AppSettings
        {
            Profiles = Profiles.Select(p => p.ToModel()).ToList(),
            SecondaryCardsExpanded = _baselineSettings.SecondaryCardsExpanded,
            FlyoutPinned = _baselineSettings.FlyoutPinned,
            OutageWarningEnabled = OutageWarningEnabled,
            OutageWarningMinutes = OutageWarningMinutes,
            ScheduleChangeAlertsEnabled = ScheduleChangeAlertsEnabled,
            NotifyOnlyPrimaryLocation = NotifyOnlyPrimaryLocation,
            SoundAlertsEnabled = SoundAlertsEnabled,
            CustomSoundPath = CustomSoundPath,
            AutostartEnabled = AutostartEnabled,
            FirstRunCompleted = true,
            HostMode = HostMode,
            ThemeMode = ThemeMode,
            Language = Language,
            AutomaticUpdateChecks = AutomaticUpdateChecks,
            Shortcut = _shortcut,
            WidgetHoverOpensFlyout = WidgetHoverOpensFlyout
        };

        updated.Normalize();
        return updated;
    }

    private void LoadFromSettings(AppSettings settings, ScheduleFeed? feed)
    {
        _baselineSettings = CloneNormalized(settings);
        _suppressDirtyNotifications = true;
        try
        {
            OutageWarningEnabled = _baselineSettings.OutageWarningEnabled;
            OutageWarningMinutes = _baselineSettings.OutageWarningMinutes;
            OutageWarningMinutesText = OutageWarningMinutes.ToString();
            ScheduleChangeAlertsEnabled = _baselineSettings.ScheduleChangeAlertsEnabled;
            NotifyOnlyPrimaryLocation = _baselineSettings.NotifyOnlyPrimaryLocation;
            SoundAlertsEnabled = _baselineSettings.SoundAlertsEnabled;
            CustomSoundPath = _baselineSettings.CustomSoundPath;
            AutostartEnabled = _baselineSettings.AutostartEnabled;
            HostMode = _baselineSettings.HostMode;
            AutomaticUpdateChecks = _baselineSettings.AutomaticUpdateChecks;
            _shortcut = _baselineSettings.Shortcut;
            WidgetHoverOpensFlyout = _baselineSettings.WidgetHoverOpensFlyout;
            ThemeMode = _baselineSettings.ThemeMode;
            Language = _baselineSettings.Language;

            PopulateRegionOptions(feed, _baselineSettings.Profiles);

            Profiles.Clear();
            // Always place the primary profile first while preserving the relative order of secondary profiles.
            foreach (var profile in _baselineSettings.Profiles.OrderByDescending(p => p.IsPrimary))
            {
                string displayName = AvailableRegions
                    .FirstOrDefault(r => r.RegionId.Equals(profile.RegionId, StringComparison.OrdinalIgnoreCase))
                    ?.DisplayName ?? profile.RegionId;

                Profiles.Add(new ProfileListItemViewModel(
                    profile.Id,
                    profile.Label,
                    profile.RegionId,
                    displayName,
                    profile.GroupId,
                    profile.IsPrimary));
            }
        }
        finally
        {
            _suppressDirtyNotifications = false;
        }

        UpdateProfileOrderStates();
        OnPropertyChanged(nameof(CanDeleteProfile));
        DeleteProfileCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(HasUnsavedChanges));

        var defaultRegion = AvailableRegions.FirstOrDefault(r =>
            r.RegionId.Equals(Profiles.FirstOrDefault()?.RegionId ?? AppSettings.DefaultRegionId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableRegions.FirstOrDefault();

        SelectedRegion = defaultRegion;
        if (defaultRegion is not null && AvailableGroups.Count > 0)
        {
            // Suggest the next unused subgroup in the primary region to make adding a second queue effortless.
            string? suggestedGroup = AvailableGroups.FirstOrDefault(g =>
                !Profiles.Any(p =>
                    p.RegionId.Equals(defaultRegion.RegionId, StringComparison.OrdinalIgnoreCase) &&
                    p.GroupId.Equals(g, StringComparison.OrdinalIgnoreCase)))
                ?? AvailableGroups[0];
            SelectedGroup = suggestedGroup;
        }
    }

    private void PopulateRegionOptions(ScheduleFeed? feed, IReadOnlyList<LocationProfile> existingProfiles)
    {
        var options = new List<RegionOption>();
        var knownIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (feed is not null && feed.Regions.Count > 0)
        {
            bool preferEnglish = UiStrings.IsEnglish;
            IsFeedLoaded = true;
            foreach (var region in feed.GetOrderedRegions(preferEnglish: preferEnglish))
            {
                var groups = region.AvailableGroups.Count > 0
                    ? region.AvailableGroups
                    : FallbackGroups;

                options.Add(new RegionOption(region.RegionId, region.GetDisplayName(preferEnglish: preferEnglish), groups));
                knownIds.Add(region.RegionId);
            }
        }
        else
        {
            IsFeedLoaded = false;
        }

        // Ensure every region referenced by existing profiles (or the default region) is always selectable offline.
        foreach (var profile in existingProfiles)
        {
            if (string.IsNullOrWhiteSpace(profile.RegionId) || !knownIds.Add(profile.RegionId))
            {
                continue;
            }

            var groups = FallbackGroups
                .Append(profile.GroupId)
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g, GroupIdComparer.Instance)
                .ToArray();

            options.Add(new RegionOption(profile.RegionId, profile.RegionId, groups));
        }

        if (options.Count == 0)
        {
            options.Add(new RegionOption(AppSettings.DefaultRegionId, AppSettings.DefaultRegionId, FallbackGroups));
        }

        AvailableRegions.Clear();
        foreach (var option in options)
        {
            AvailableRegions.Add(option);
        }
    }

    private void SyncGroupsForSelectedRegion(string? preferredGroupId)
    {
        AvailableGroups.Clear();
        if (SelectedRegion is null)
        {
            _selectedGroup = null;
            OnPropertyChanged(nameof(SelectedGroup));
            return;
        }

        var groups = SelectedRegion.Groups.Count > 0 ? SelectedRegion.Groups : FallbackGroups;
        foreach (var group in groups)
        {
            AvailableGroups.Add(group);
        }

        if (!string.IsNullOrWhiteSpace(preferredGroupId) &&
            !AvailableGroups.Contains(preferredGroupId, StringComparer.OrdinalIgnoreCase))
        {
            AvailableGroups.Add(preferredGroupId);
        }

        string? nextGroup = !string.IsNullOrWhiteSpace(preferredGroupId)
            ? AvailableGroups.FirstOrDefault(g => g.Equals(preferredGroupId, StringComparison.OrdinalIgnoreCase))
            : AvailableGroups.FirstOrDefault(g => g.Equals(_selectedGroup, StringComparison.OrdinalIgnoreCase))
              ?? AvailableGroups.FirstOrDefault();

        _selectedGroup = nextGroup;
        OnPropertyChanged(nameof(SelectedGroup));
    }

    private bool CanAddOrUpdateProfile() =>
        SelectedRegion is not null && !string.IsNullOrWhiteSpace(SelectedGroup);

    private void AddOrUpdateProfile()
    {
        _ = TryApplyAddOrUpdateProfile();
    }

    private bool TryApplyAddOrUpdateProfile()
    {
        if (SelectedRegion is null || string.IsNullOrWhiteSpace(SelectedGroup))
        {
            ValidationMessage = UiStrings.SettingsValidationSelectRegionGroup;
            return false;
        }

        string regionId = SelectedRegion.RegionId.Trim();
        string groupId = SelectedGroup.Trim();
        string label = EditorLabel.Trim();

        // Allow multiple different queues within the same region, while preventing exact (RegionId, GroupId) duplicates.
        bool isDuplicate = Profiles.Any(p =>
            p.Id != _editingProfileId &&
            p.RegionId.Equals(regionId, StringComparison.OrdinalIgnoreCase) &&
            p.GroupId.Equals(groupId, StringComparison.OrdinalIgnoreCase));

        if (isDuplicate)
        {
            ValidationMessage = UiStrings.SettingsDuplicateProfileWarning;
            return false;
        }

        ValidationMessage = string.Empty;

        if (_editingProfileId.HasValue)
        {
            var existing = Profiles.FirstOrDefault(p => p.Id == _editingProfileId.Value);
            if (existing is not null)
            {
                existing.Label = label;
                existing.RegionId = regionId;
                existing.RegionDisplayName = SelectedRegion.DisplayName;
                existing.GroupId = groupId;
            }

            CancelEditProfile();
            NotifyDirtyStateChanged();
            return true;
        }

        var added = new ProfileListItemViewModel(
            id: Guid.NewGuid(),
            label: label,
            regionId: regionId,
            regionDisplayName: SelectedRegion.DisplayName,
            groupId: groupId,
            isPrimary: Profiles.Count == 0);

        Profiles.Add(added);
        EditorLabel = string.Empty;

        UpdateProfileOrderStates();
        OnPropertyChanged(nameof(CanDeleteProfile));
        DeleteProfileCommand.RaiseCanExecuteChanged();
        NotifyDirtyStateChanged();
        return true;
    }

    private void ExecuteBeginEditProfile(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null)
        {
            return;
        }

        foreach (var item in Profiles)
        {
            item.IsBeingEdited = item.Id == target.Id;
        }

        _editingProfileId = target.Id;
        ValidationMessage = string.Empty;
        EditorLabel = target.Label;

        var region = AvailableRegions.FirstOrDefault(r =>
            r.RegionId.Equals(target.RegionId, StringComparison.OrdinalIgnoreCase));
        if (region is null)
        {
            region = new RegionOption(target.RegionId, target.RegionDisplayName, [target.GroupId]);
            AvailableRegions.Add(region);
        }

        _selectedRegion = region;
        OnPropertyChanged(nameof(SelectedRegion));
        SyncGroupsForSelectedRegion(target.GroupId);

        OnPropertyChanged(nameof(IsEditingProfile));
        OnPropertyChanged(nameof(EditorPrimaryButtonText));
        AddOrUpdateProfileCommand.RaiseCanExecuteChanged();
    }

    private void CancelEditProfile()
    {
        _editingProfileId = null;
        EditorLabel = string.Empty;
        ValidationMessage = string.Empty;

        foreach (var item in Profiles)
        {
            item.IsBeingEdited = false;
        }

        OnPropertyChanged(nameof(IsEditingProfile));
        OnPropertyChanged(nameof(EditorPrimaryButtonText));
        NotifyDirtyStateChanged();
    }

    private void ExecuteSetPrimaryProfile(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null)
        {
            return;
        }

        foreach (var item in Profiles)
        {
            item.IsPrimary = item.Id == target.Id;
        }

        int targetIndex = Profiles.IndexOf(target);
        if (targetIndex > 0)
        {
            // Keep primary location pinned at index 0 while preserving the relative order of the rest.
            Profiles.Move(targetIndex, 0);
        }

        UpdateProfileOrderStates();
        NotifyDirtyStateChanged();
    }

    private bool CanExecuteMoveProfileUp(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null || target.IsPrimary)
        {
            return false;
        }

        int index = Profiles.IndexOf(target);
        return index > 1;
    }

    private void ExecuteMoveProfileUp(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null || target.IsPrimary)
        {
            return;
        }

        int index = Profiles.IndexOf(target);
        if (index <= 1)
        {
            return;
        }

        Profiles.Move(index, index - 1);
        UpdateProfileOrderStates();
        NotifyDirtyStateChanged();
    }

    private bool CanExecuteMoveProfileDown(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null || target.IsPrimary)
        {
            return false;
        }

        int index = Profiles.IndexOf(target);
        return index >= 1 && index < Profiles.Count - 1;
    }

    private void ExecuteMoveProfileDown(object? parameter)
    {
        var target = ResolveProfile(parameter);
        if (target is null || target.IsPrimary)
        {
            return;
        }

        int index = Profiles.IndexOf(target);
        if (index < 1 || index >= Profiles.Count - 1)
        {
            return;
        }

        Profiles.Move(index, index + 1);
        UpdateProfileOrderStates();
        NotifyDirtyStateChanged();
    }

    private void ExecuteDeleteProfile(object? parameter)
    {
        if (Profiles.Count <= 1)
        {
            return;
        }

        var target = ResolveProfile(parameter);
        if (target is null)
        {
            return;
        }

        if (_editingProfileId == target.Id)
        {
            CancelEditProfile();
        }

        bool wasPrimary = target.IsPrimary;
        Profiles.Remove(target);

        if (wasPrimary && Profiles.Count > 0)
        {
            Profiles[0].IsPrimary = true;
        }

        UpdateProfileOrderStates();
        OnPropertyChanged(nameof(CanDeleteProfile));
        DeleteProfileCommand.RaiseCanExecuteChanged();
        NotifyDirtyStateChanged();
    }

    private void UpdateProfileOrderStates()
    {
        for (int i = 0; i < Profiles.Count; i++)
        {
            var item = Profiles[i];
            item.CanMoveUp = !item.IsPrimary && i > 1;
            item.CanMoveDown = !item.IsPrimary && i >= 1 && i < Profiles.Count - 1;
        }

        MoveProfileUpCommand.RaiseCanExecuteChanged();
        MoveProfileDownCommand.RaiseCanExecuteChanged();
    }

    private void ExecuteBrowseSound()
    {
        string? chosenPath = _browseSoundFileAction?.Invoke();
        if (!string.IsNullOrWhiteSpace(chosenPath))
        {
            CustomSoundPath = chosenPath;
        }
    }

    private void SaveAndClose()
    {
        if (Save())
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void NotifyDirtyStateChanged()
    {
        if (!_suppressDirtyNotifications)
        {
            OnPropertyChanged(nameof(HasUnsavedChanges));
        }
    }

    private bool HasPendingEditorEdits()
    {
        if (!_editingProfileId.HasValue)
        {
            return false;
        }

        var edited = Profiles.FirstOrDefault(p => p.Id == _editingProfileId.Value);
        if (edited is null)
        {
            return false;
        }

        string currentLabel = EditorLabel.Trim();
        string currentRegionId = SelectedRegion?.RegionId.Trim() ?? string.Empty;
        string currentGroupId = SelectedGroup?.Trim() ?? string.Empty;

        return !string.Equals(currentLabel, edited.Label.Trim(), StringComparison.Ordinal) ||
               !string.Equals(currentRegionId, edited.RegionId.Trim(), StringComparison.OrdinalIgnoreCase) ||
               !string.Equals(currentGroupId, edited.GroupId.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private bool ComputeHasUnsavedChanges()
    {
        if (_baselineSettings is null)
        {
            return false;
        }

        if (HasPendingEditorEdits())
        {
            return true;
        }

        var current = BuildUpdatedSettings();

        if (current.OutageWarningEnabled != _baselineSettings.OutageWarningEnabled ||
            current.OutageWarningMinutes != _baselineSettings.OutageWarningMinutes ||
            current.ScheduleChangeAlertsEnabled != _baselineSettings.ScheduleChangeAlertsEnabled ||
            current.NotifyOnlyPrimaryLocation != _baselineSettings.NotifyOnlyPrimaryLocation ||
            current.SoundAlertsEnabled != _baselineSettings.SoundAlertsEnabled ||
            !string.Equals(current.CustomSoundPath, _baselineSettings.CustomSoundPath, StringComparison.OrdinalIgnoreCase) ||
            current.AutostartEnabled != _baselineSettings.AutostartEnabled ||
            current.AutomaticUpdateChecks != _baselineSettings.AutomaticUpdateChecks ||
            current.Shortcut != _baselineSettings.Shortcut ||
            current.HostMode != _baselineSettings.HostMode ||
            current.WidgetHoverOpensFlyout != _baselineSettings.WidgetHoverOpensFlyout ||
            current.ThemeMode != _baselineSettings.ThemeMode ||
            current.Language != _baselineSettings.Language)
        {
            return true;
        }

        if (current.Profiles.Count != _baselineSettings.Profiles.Count)
        {
            return true;
        }

        for (int i = 0; i < current.Profiles.Count; i++)
        {
            var a = current.Profiles[i];
            var b = _baselineSettings.Profiles[i];

            if (a.Id != b.Id ||
                a.IsPrimary != b.IsPrimary ||
                !string.Equals(a.Label, b.Label, StringComparison.Ordinal) ||
                !string.Equals(a.RegionId, b.RegionId, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(a.GroupId, b.GroupId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static AppSettings CloneNormalized(AppSettings source)
    {
        var clone = source.NormalizedCopy();
        clone.Profiles = clone.Profiles.OrderByDescending(p => p.IsPrimary).ToList();
        return clone;
    }

    private ProfileListItemViewModel? ResolveProfile(object? parameter) => parameter switch
    {
        ProfileListItemViewModel item => item,
        Guid id => Profiles.FirstOrDefault(p => p.Id == id),
        _ => null
    };
}
