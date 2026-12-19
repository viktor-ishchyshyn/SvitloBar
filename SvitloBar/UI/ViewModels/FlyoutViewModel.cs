using System.Collections.ObjectModel;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;
using SvitloBar.UI.Theming;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// ViewModel driving <c>FlyoutWindow</c>: manages the active primary/inspected location card,
/// collapsible secondary compact cards, Pin state, and manual refresh feedback.
/// </summary>
public sealed class FlyoutViewModel : ObservableObject
{
    public UpdateViewModel? Updates { get; init; }
    public RelayCommand? OpenUpdatesCommand { get; init; }

    private readonly Func<Task> _refreshAction;
    private readonly Action<bool, bool>? _persistUiPreferences;

    private IReadOnlyList<LocationStatusSnapshot> _lastSnapshots = Array.Empty<LocationStatusSnapshot>();
    private bool _lastIsOffline;
    private DateTimeOffset? _lastUpdatedUtc;
    private Guid? _primaryProfileId;
    private Guid? _inspectedProfileId;
    private bool _suppressPersistence;
    private AppLanguage _cardLanguage;
    private bool _lightTheme;

    private LocationCardViewModel? _activeCard;
    private bool _isPinned;
    private bool _isSecondaryCardsExpanded = true;
    private bool _isRefreshing;

    /// <summary>
    /// Raised when the user clicks the Settings gear button in the flyout header.
    /// </summary>
    public event EventHandler? SettingsRequested;

    /// <summary>
    /// Card currently displayed in full detail inside <c>PrimaryLocationCard</c>.
    /// </summary>
    public LocationCardViewModel? ActiveCard
    {
        get => _activeCard;
        private set
        {
            if (SetProperty(ref _activeCard, value))
            {
                OnPropertyChanged(nameof(IsInspectingSecondary));
            }
        }
    }

    /// <summary>
    /// Secondary location cards rendered as compact single-row items below the active card.
    /// </summary>
    public ObservableCollection<LocationCardViewModel> SecondaryCards { get; } = [];

    /// <summary>Whether any secondary location profiles exist.</summary>
    public bool HasSecondaryCards => SecondaryCards.Count > 0;

    /// <summary>Localized header label for the collapsible secondary locations section.</summary>
    public string SecondarySectionHeader =>
        UiStrings.Format(nameof(UiStrings.FlyoutOtherLocationsFormat), SecondaryCards.Count);

    /// <summary>Whether the active detail card is currently displaying a secondary location for inspection.</summary>
    public bool IsInspectingSecondary => ActiveCard is not null && !ActiveCard.IsPrimaryProfile;

    /// <summary>Whether the flyout stays open across focus loss.</summary>
    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                OnPropertyChanged(nameof(PinTooltip));
                PersistPreferencesIfEnabled();
            }
        }
    }

    /// <summary>Dynamic localized tooltip for the Pin toggle button.</summary>
    public string PinTooltip => IsPinned ? UiStrings.FlyoutUnpinTooltip : UiStrings.FlyoutPinTooltip;

    /// <summary>Whether secondary compact location cards are currently expanded.</summary>
    public bool IsSecondaryCardsExpanded
    {
        get => _isSecondaryCardsExpanded;
        set
        {
            if (SetProperty(ref _isSecondaryCardsExpanded, value))
            {
                PersistPreferencesIfEnabled();
            }
        }
    }

    /// <summary>Whether a manual feed refresh is currently in progress.</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (SetProperty(ref _isRefreshing, value))
            {
                RefreshCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Triggers an immediate manual schedule refresh.</summary>
    public AsyncRelayCommand RefreshCommand { get; }

    /// <summary>Toggles <see cref="IsPinned"/>.</summary>
    public RelayCommand TogglePinCommand { get; }

    /// <summary>Toggles <see cref="IsSecondaryCardsExpanded"/>.</summary>
    public RelayCommand ToggleSecondaryCardsCommand { get; }

    /// <summary>Swaps the clicked secondary card into the primary detail view.</summary>
    public RelayCommand SelectLocationCommand { get; }

    /// <summary>Restores the configured primary location profile into the detail view.</summary>
    public RelayCommand ReturnToPrimaryCommand { get; }

    /// <summary>Requests opening the Settings window (wired in Phase 4).</summary>
    public RelayCommand OpenSettingsCommand { get; }

    /// <summary>
    /// Initializes a new <see cref="FlyoutViewModel"/>.
    /// </summary>
    /// <param name="refreshAction">Asynchronous delegate performing manual schedule refresh.</param>
    /// <param name="persistUiPreferences">Optional callback receiving <c>(flyoutPinned, secondaryCardsExpanded)</c> on user toggles.</param>
    public FlyoutViewModel(
        Func<Task> refreshAction,
        Action<bool, bool>? persistUiPreferences = null)
    {
        ArgumentNullException.ThrowIfNull(refreshAction);

        _refreshAction = refreshAction;
        _persistUiPreferences = persistUiPreferences;

        RefreshCommand = new AsyncRelayCommand(ExecuteRefreshAsync, () => !IsRefreshing);
        TogglePinCommand = new RelayCommand(() => IsPinned = !IsPinned);
        ToggleSecondaryCardsCommand = new RelayCommand(() => IsSecondaryCardsExpanded = !IsSecondaryCardsExpanded);
        SelectLocationCommand = new RelayCommand(ExecuteSelectLocation);
        ReturnToPrimaryCommand = new RelayCommand(ReturnToPrimary, () => IsInspectingSecondary);
        OpenSettingsCommand = new RelayCommand(() => SettingsRequested?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>
    /// Updates the flyout state from the coordinator's latest snapshots and settings.
    /// </summary>
    public void UpdateState(
        IReadOnlyList<LocationStatusSnapshot> snapshots,
        AppSettings settings,
        bool isOffline,
        DateTimeOffset? lastUpdatedUtc)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(settings);

        _suppressPersistence = true;
        try
        {
            IsPinned = settings.FlyoutPinned;
            IsSecondaryCardsExpanded = settings.SecondaryCardsExpanded;
        }
        finally
        {
            _suppressPersistence = false;
        }

        _lastSnapshots = snapshots;
        _lastIsOffline = isOffline;
        _lastUpdatedUtc = lastUpdatedUtc;

        RebuildCards();
    }

    /// <summary>
    /// Swaps the profile identified by <paramref name="profileId"/> into <see cref="ActiveCard"/> for inspection.
    /// Selecting the configured primary profile returns to normal primary mode.
    /// </summary>
    /// <param name="profileId">Target location profile identifier.</param>
    public void SelectLocation(Guid profileId)
    {
        if (profileId == Guid.Empty || _lastSnapshots.Count == 0)
        {
            return;
        }

        if (!_lastSnapshots.Any(s => s.Profile.Id == profileId))
        {
            return;
        }

        _inspectedProfileId = profileId == _primaryProfileId ? null : profileId;
        RebuildCards();
    }

    /// <summary>
    /// Clears any secondary inspection and restores the primary location profile to <see cref="ActiveCard"/>.
    /// </summary>
    public void ReturnToPrimary()
    {
        if (!_inspectedProfileId.HasValue)
        {
            return;
        }

        _inspectedProfileId = null;
        RebuildCards();
    }

    private void RebuildCards()
    {
        if (_lastSnapshots.Count == 0)
        {
            _primaryProfileId = null;
            _inspectedProfileId = null;
            ActiveCard = null;
            SecondaryCards.Clear();
            OnPropertyChanged(nameof(HasSecondaryCards));
            OnPropertyChanged(nameof(SecondarySectionHeader));
            ReturnToPrimaryCommand.RaiseCanExecuteChanged();
            return;
        }

        var primarySnapshot = _lastSnapshots.FirstOrDefault(s => s.Profile.IsPrimary) ?? _lastSnapshots[0];
        _primaryProfileId = primarySnapshot.Profile.Id;

        LocationStatusSnapshot activeSnapshot = primarySnapshot;
        if (_inspectedProfileId.HasValue)
        {
            var inspected = _lastSnapshots.FirstOrDefault(s => s.Profile.Id == _inspectedProfileId.Value);
            if (inspected is not null)
            {
                activeSnapshot = inspected;
            }
            else
            {
                _inspectedProfileId = null;
            }
        }

        bool isInspectedSecondary = activeSnapshot.Profile.Id != _primaryProfileId;
        // Segment tooltips and converted brushes depend on the active language and palette.
        bool reuse = _cardLanguage == UiStrings.CurrentLanguage && _lightTheme == ThemeManager.IsLightTheme;
        if (!reuse)
        {
            _cardLanguage = UiStrings.CurrentLanguage;
            _lightTheme = ThemeManager.IsLightTheme;
            OnPropertyChanged(nameof(PinTooltip));
        }

        ActiveCard = LocationCardViewModel.FromSnapshot(
            activeSnapshot,
            _lastIsOffline,
            _lastUpdatedUtc,
            isInspected: isInspectedSecondary,
            existing: reuse ? ActiveCard : null);

        int index = 0;

        // Keep primary profile first in the compact list when inspecting a secondary location so returning is effortless.
        foreach (var snapshot in _lastSnapshots
            .Where(s => s.Profile.Id != activeSnapshot.Profile.Id)
            .OrderByDescending(s => s.Profile.IsPrimary))
        {
            var previous = index < SecondaryCards.Count ? SecondaryCards[index] : null;
            var card = LocationCardViewModel.FromSnapshot(snapshot, _lastIsOffline, _lastUpdatedUtc,
                existing: reuse ? previous : null, compact: true);
            if (previous is null)
            {
                SecondaryCards.Add(card);
            }
            else if (!ReferenceEquals(previous, card))
            {
                SecondaryCards[index] = card;
            }
            index++;
        }

        while (SecondaryCards.Count > index)
        {
            SecondaryCards.RemoveAt(SecondaryCards.Count - 1);
        }

        OnPropertyChanged(nameof(HasSecondaryCards));
        OnPropertyChanged(nameof(SecondarySectionHeader));
        ReturnToPrimaryCommand.RaiseCanExecuteChanged();
    }

    private void ExecuteSelectLocation(object? parameter)
    {
        switch (parameter)
        {
            case Guid id:
                SelectLocation(id);
                break;
            case LocationCardViewModel card:
                SelectLocation(card.ProfileId);
                break;
        }
    }

    private async Task ExecuteRefreshAsync()
    {
        if (IsRefreshing)
        {
            return;
        }

        IsRefreshing = true;
        try
        {
            await _refreshAction();
        }
        catch (OperationCanceledException)
        {
            // Expected if refresh is canceled during application shutdown.
        }
        catch (Exception)
        {
            // Manual refresh must never crash the UI on transient/offline/unexpected failures.
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private void PersistPreferencesIfEnabled()
    {
        if (_suppressPersistence)
        {
            return;
        }

        _persistUiPreferences?.Invoke(IsPinned, IsSecondaryCardsExpanded);
    }
}
