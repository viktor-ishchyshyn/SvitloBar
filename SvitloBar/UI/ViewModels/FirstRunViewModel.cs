using System.Collections.ObjectModel;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Resources;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// ViewModel driving the compact first-run onboarding window (<c>FirstRunWindow</c>):
/// language and theme live preview, primary region/queue selection backed by <c>FeedPollingService</c>,
/// offline retry handling, autostart toggle, and Windows 11 taskbar host mode selection.
/// </summary>
public sealed class FirstRunViewModel : ObservableObject
{
    private static readonly string[] FallbackGroups =
    [
        "1.1", "1.2", "2.1", "2.2", "3.1", "3.2",
        "4.1", "4.2", "5.1", "5.2", "6.1", "6.2"
    ];

    private readonly AppSettings _initialSettings;
    private readonly Action<AppSettings, bool> _completeSetupAction;
    private readonly Func<Task>? _refreshFeedAction;
    private readonly Action<AppThemeMode>? _previewThemeAction;
    private readonly Action<AppLanguage>? _previewLanguageAction;

    private ScheduleFeed? _latestFeed;
    private RegionOption? _selectedRegion;
    private string? _selectedGroup;
    private AppLanguage _language;
    private AppThemeMode _themeMode;
    private bool _autostartEnabled;
    private StatusHostMode _hostMode;
    private bool _isLoadingFeed;
    private bool _isOfflineError;
    private bool _isFeedLoaded;
    private bool _isRetrying;
    private bool _completed;

    /// <summary>Raised when the onboarding window should close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Indicates whether onboarding has already been finalized (confirmed or dismissed).</summary>
    public bool IsCompleted => _completed;

    /// <summary>Whether the Windows 11 taskbar widget mode selector should be visible.</summary>
    public bool ShowTaskbarModeSelector { get; }

    /// <summary>Available regions populated from the live schedule feed (or fallback default).</summary>
    public ObservableCollection<RegionOption> AvailableRegions { get; } = [];

    /// <summary>Available subgroups for the currently selected region.</summary>
    public ObservableCollection<string> AvailableGroups { get; } = [];

    /// <summary>Selected UI language (applies live preview immediately).</summary>
    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (SetProperty(ref _language, value))
            {
                OnPropertyChanged(nameof(IsUkrainianLanguage));
                OnPropertyChanged(nameof(IsEnglishLanguage));
                _previewLanguageAction?.Invoke(value);
                RefreshRegionDisplayNames();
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

    /// <summary>Selected application theme (applies live preview immediately).</summary>
    public AppThemeMode ThemeMode
    {
        get => _themeMode;
        set
        {
            if (SetProperty(ref _themeMode, value))
            {
                OnPropertyChanged(nameof(IsSystemThemeMode));
                OnPropertyChanged(nameof(IsLightThemeMode));
                OnPropertyChanged(nameof(IsDarkThemeMode));
                _previewThemeAction?.Invoke(value);
            }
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

    /// <summary>Currently selected primary region.</summary>
    public RegionOption? SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            if (SetProperty(ref _selectedRegion, value))
            {
                SyncGroupsForSelectedRegion(preferredGroupId: _selectedGroup);
            }
        }
    }

    /// <summary>Currently selected primary queue/subgroup.</summary>
    public string? SelectedGroup
    {
        get => _selectedGroup;
        set => SetProperty(ref _selectedGroup, value);
    }

    /// <summary>Whether SvitloBar should start automatically with Windows (enabled by default).</summary>
    public bool AutostartEnabled
    {
        get => _autostartEnabled;
        set => SetProperty(ref _autostartEnabled, value);
    }

    /// <summary>Selected taskbar presentation host mode (fixed to TrayIcon on Windows 10).</summary>
    public StatusHostMode HostMode
    {
        get => ShowTaskbarModeSelector ? _hostMode : StatusHostMode.TrayIcon;
        set
        {
            var effective = ShowTaskbarModeSelector ? value : StatusHostMode.TrayIcon;
            if (SetProperty(ref _hostMode, effective))
            {
                OnPropertyChanged(nameof(IsTrayIconHostMode));
                OnPropertyChanged(nameof(IsTaskbarWidgetHostMode));
            }
        }
    }

    /// <summary>RadioButton binding helper for TrayIcon host mode.</summary>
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

    /// <summary>RadioButton binding helper for experimental TaskbarWidget host mode.</summary>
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

    /// <summary>Whether the region list is currently being fetched from the feed.</summary>
    public bool IsLoadingFeed
    {
        get => _isLoadingFeed;
        private set => SetProperty(ref _isLoadingFeed, value);
    }

    /// <summary>Whether feed loading failed while offline and no regions have been loaded yet.</summary>
    public bool IsOfflineError
    {
        get => _isOfflineError;
        private set => SetProperty(ref _isOfflineError, value);
    }

    /// <summary>Whether the live region directory has been loaded.</summary>
    public bool IsFeedLoaded
    {
        get => _isFeedLoaded;
        private set => SetProperty(ref _isFeedLoaded, value);
    }

    /// <summary>Retries loading the schedule feed when offline.</summary>
    public RelayCommand RetryLoadFeedCommand { get; }

    /// <summary>Saves user choices, marks first run complete, and closes the window.</summary>
    public RelayCommand StartCommand { get; }

    /// <summary>Closes the window via header close button, applying default settings.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>
    /// Initializes a new <see cref="FirstRunViewModel"/>.
    /// </summary>
    public FirstRunViewModel(
        AppSettings initialSettings,
        ScheduleFeed? initialFeed,
        bool initialIsOffline,
        bool isWindows11,
        Action<AppSettings, bool> completeSetupAction,
        Func<Task>? refreshFeedAction = null,
        Action<AppThemeMode>? previewThemeAction = null,
        Action<AppLanguage>? previewLanguageAction = null)
    {
        ArgumentNullException.ThrowIfNull(initialSettings);
        ArgumentNullException.ThrowIfNull(completeSetupAction);

        _initialSettings = initialSettings.NormalizedCopy();
        ShowTaskbarModeSelector = isWindows11;
        _completeSetupAction = completeSetupAction;
        _refreshFeedAction = refreshFeedAction;
        _previewThemeAction = previewThemeAction;
        _previewLanguageAction = previewLanguageAction;

        _language = _initialSettings.Language;
        _themeMode = _initialSettings.ThemeMode;
        _autostartEnabled = _initialSettings.AutostartEnabled;
        _hostMode = isWindows11 ? _initialSettings.HostMode : StatusHostMode.TrayIcon;

        RetryLoadFeedCommand = new RelayCommand(ExecuteRetryLoadFeed, () => !_isRetrying && _refreshFeedAction is not null);
        StartCommand = new RelayCommand(ConfirmAndStart);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));

        UpdateFromFeedState(initialFeed, initialIsOffline);
    }

    /// <summary>
    /// Updates the available regions, subgroups, and loading/offline indicators when feed state changes.
    /// </summary>
    public void UpdateFromFeedState(ScheduleFeed? feed, bool isOffline)
    {
        bool regionsChanged = _latestFeed is null
            ? feed is not null || AvailableRegions.Count == 0
            : !ReferenceEquals(_latestFeed.Regions, feed?.Regions);

        _latestFeed = feed;

        if (feed is not null && feed.Regions.Count > 0)
        {
            IsFeedLoaded = true;
            IsLoadingFeed = false;
            IsOfflineError = false;
        }
        else if (isOffline && !_isRetrying)
        {
            IsFeedLoaded = false;
            IsLoadingFeed = false;
            IsOfflineError = true;
        }
        else
        {
            IsFeedLoaded = false;
            IsLoadingFeed = true;
            IsOfflineError = false;
        }

        if (regionsChanged)
        {
            PopulateRegionsAndPreserveSelection();
        }
    }

    /// <summary>
    /// Builds finalized <see cref="AppSettings"/> reflecting the user's onboarding selections.
    /// </summary>
    public AppSettings BuildConfiguredSettings()
    {
        var primary = _initialSettings.GetPrimaryProfile();
        string regionId = !string.IsNullOrWhiteSpace(SelectedRegion?.RegionId)
            ? SelectedRegion.RegionId.Trim()
            : primary.RegionId;
        string groupId = !string.IsNullOrWhiteSpace(SelectedGroup)
            ? SelectedGroup.Trim()
            : primary.GroupId;

        var configured = _initialSettings.NormalizedCopy();
        configured.Profiles =
        [
            new LocationProfile
            {
                Id = primary.Id == Guid.Empty ? Guid.NewGuid() : primary.Id,
                Label = primary.Label,
                RegionId = regionId,
                GroupId = groupId,
                IsPrimary = true
            }
        ];
        configured.Language = Language;
        configured.ThemeMode = ThemeMode;
        configured.AutostartEnabled = AutostartEnabled;
        configured.HostMode = ShowTaskbarModeSelector ? HostMode : StatusHostMode.TrayIcon;
        configured.FirstRunCompleted = true;
        configured.Normalize();
        return configured;
    }

    /// <summary>
    /// Finalizes onboarding with user-selected settings and closes the window.
    /// </summary>
    public void ConfirmAndStart()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        var configured = BuildConfiguredSettings();
        _completeSetupAction(configured, true);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Finalizes onboarding with safe default settings when the user closes the window via the titlebar X button.
    /// </summary>
    public void DismissWithDefaults()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        var defaults = _initialSettings.NormalizedCopy();
        defaults.HostMode = StatusHostMode.TrayIcon;
        defaults.FirstRunCompleted = true;
        defaults.Normalize();
        _completeSetupAction(defaults, false);
    }

    private void RefreshRegionDisplayNames()
    {
        PopulateRegionsAndPreserveSelection();
    }

    private void PopulateRegionsAndPreserveSelection()
    {
        string preferredRegionId = SelectedRegion?.RegionId ?? _initialSettings.GetPrimaryProfile().RegionId;
        string preferredGroupId = SelectedGroup ?? _initialSettings.GetPrimaryProfile().GroupId;

        var options = new List<RegionOption>();
        if (_latestFeed is not null && _latestFeed.Regions.Count > 0)
        {
            bool preferEnglish = Language == AppLanguage.English;
            foreach (var region in _latestFeed.GetOrderedRegions(preferEnglish: preferEnglish))
            {
                var groups = region.AvailableGroups.Count > 0
                    ? region.AvailableGroups
                    : FallbackGroups;
                options.Add(new RegionOption(region.RegionId, region.GetDisplayName(preferEnglish: preferEnglish), groups));
            }
        }
        else
        {
            var groups = FallbackGroups
                .Append(preferredGroupId)
                .Where(g => !string.IsNullOrWhiteSpace(g))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g, GroupIdComparer.Instance)
                .ToArray();
            options.Add(new RegionOption(preferredRegionId, preferredRegionId, groups));
        }

        AvailableRegions.Clear();
        foreach (var option in options)
        {
            AvailableRegions.Add(option);
        }

        var matchedRegion = AvailableRegions.FirstOrDefault(r =>
            r.RegionId.Equals(preferredRegionId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableRegions.FirstOrDefault();

        _selectedRegion = matchedRegion;
        OnPropertyChanged(nameof(SelectedRegion));
        SyncGroupsForSelectedRegion(preferredGroupId);
    }

    private void SyncGroupsForSelectedRegion(string? preferredGroupId)
    {
        var sourceGroups = SelectedRegion?.Groups is { Count: > 0 } groups
            ? groups
            : FallbackGroups;

        AvailableGroups.Clear();
        foreach (string group in sourceGroups)
        {
            AvailableGroups.Add(group);
        }

        string? nextGroup = !string.IsNullOrWhiteSpace(preferredGroupId)
            ? AvailableGroups.FirstOrDefault(g => g.Equals(preferredGroupId, StringComparison.OrdinalIgnoreCase))
            : null;
        nextGroup ??= AvailableGroups.FirstOrDefault();

        _selectedGroup = nextGroup;
        OnPropertyChanged(nameof(SelectedGroup));
    }

    private async void ExecuteRetryLoadFeed()
    {
        if (_isRetrying || _refreshFeedAction is null)
        {
            return;
        }

        _isRetrying = true;
        IsOfflineError = false;
        IsLoadingFeed = true;
        RetryLoadFeedCommand.RaiseCanExecuteChanged();

        try
        {
            await _refreshFeedAction();
        }
        catch
        {
            // Coordinator/polling service handles network failures safely.
        }
        finally
        {
            _isRetrying = false;
            if (!IsFeedLoaded)
            {
                IsLoadingFeed = false;
                IsOfflineError = true;
            }

            RetryLoadFeedCommand.RaiseCanExecuteChanged();
        }
    }
}
