using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SvitloBar.Core.Models;
using SvitloBar.Resources;
using SvitloBar.Tests.TestHelpers;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.UI;

public sealed class SettingsViewModelTests
{
    private static ScheduleFeed BuildMultiRegionFeed()
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var day = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);

        var lvivGroups = new[] { "1.1", "1.2", "2.1", "2.2" };
        var kyivGroups = new[] { "1.1", "2.1", "10.1", "60.1" };
        var ternopilGroups = new[] { "1.1", "3.1", "6.2" };

        static RegionSchedule MakeRegion(string id, string ua, string en, string[] groups, DaySchedule day) =>
            new(
                id,
                ua,
                en,
                false,
                groups.ToDictionary(g => g, g => new GroupSchedule(g, day, null)),
                groups);

        var regions = new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase)
        {
            ["lvivska-oblast"] = MakeRegion("lvivska-oblast", "Львівська область", "Lviv Region", lvivGroups, day),
            ["kyiv"] = MakeRegion("kyiv", "Київ", "Kyiv", kyivGroups, day),
            ["ternopilska-oblast"] = MakeRegion("ternopilska-oblast", "Тернопільська область", "Ternopil Region", ternopilGroups, day)
        };

        return new ScheduleFeed(dec11, dec11.AddDays(1), FakeClock.FromKyivLocal(2026, 12, 11, 14, 0), regions);
    }

    [Fact]
    public void LocationsManagement_SupportsMultipleQueuesInSameRegionAndDifferentRegions()
    {
        var feed = BuildMultiRegionFeed();
        var initialSettings = AppSettings.CreateDefault();
        initialSettings.FlyoutPinned = true;
        initialSettings.SecondaryCardsExpanded = false;

        AppSettings? savedSettings = null;
        bool closed = false;

        var vm = new SettingsViewModel(
            initialSettings,
            feed,
            saveSettingsAction: s => savedSettings = s);
        vm.CloseRequested += (_, _) => closed = true;

        // Regions populated in Ukrainian; default Lviv 1.1 already loaded; cannot delete the single profile.
        Assert.True(vm.IsFeedLoaded);
        Assert.Equal(3, vm.AvailableRegions.Count);
        Assert.Single(vm.Profiles);
        Assert.False(vm.CanDeleteProfile);
        Assert.False(vm.DeleteProfileCommand.CanExecute(vm.Profiles[0]));

        // Add a SECOND queue from the SAME region (Lviv 2.2) -> succeeds!
        var lvivRegion = vm.AvailableRegions.First(r => r.RegionId == "lvivska-oblast");
        vm.SelectedRegion = lvivRegion;
        Assert.Equal(["1.1", "1.2", "2.1", "2.2"], vm.AvailableGroups);

        vm.SelectedGroup = "2.2";
        vm.EditorLabel = "Офіс";
        vm.AddOrUpdateProfileCommand.Execute(null);

        Assert.Equal(2, vm.Profiles.Count);
        Assert.Empty(vm.ValidationMessage);
        Assert.True(vm.CanDeleteProfile);

        // Attempt to add duplicate (lvivska-oblast, 2.2) -> rejected with validation warning.
        vm.SelectedRegion = lvivRegion;
        vm.SelectedGroup = "2.2";
        vm.AddOrUpdateProfileCommand.Execute(null);
        Assert.Equal(2, vm.Profiles.Count);
        Assert.Equal(UiStrings.SettingsDuplicateProfileWarning, vm.ValidationMessage);

        // Switching to Kyiv dynamically loads Kyiv's subgroups (including 60.1).
        var kyivRegion = vm.AvailableRegions.First(r => r.RegionId == "kyiv");
        vm.SelectedRegion = kyivRegion;
        Assert.Equal(["1.1", "2.1", "10.1", "60.1"], vm.AvailableGroups);

        vm.SelectedGroup = "60.1";
        vm.EditorLabel = "Батьки";
        vm.AddOrUpdateProfileCommand.Execute(null);
        Assert.Equal(3, vm.Profiles.Count);

        // Edit profile 0 to add a custom label "Дім" without triggering duplicate check against itself.
        vm.BeginEditProfileCommand.Execute(vm.Profiles[0]);
        Assert.True(vm.IsEditingProfile);
        vm.EditorLabel = "Дім";
        vm.AddOrUpdateProfileCommand.Execute(null);
        Assert.False(vm.IsEditingProfile);
        Assert.Equal("Дім", vm.Profiles[0].Label);

        // Switch primary to Lviv 2.2 (moves it to index 0) and delete Kyiv 60.1 (now at index 2).
        vm.SetPrimaryProfileCommand.Execute(vm.Profiles[1]);
        Assert.True(vm.Profiles[0].IsPrimary);
        Assert.Equal("2.2", vm.Profiles[0].GroupId);
        Assert.False(vm.Profiles[1].IsPrimary);

        vm.DeleteProfileCommand.Execute(vm.Profiles[2]);
        Assert.Equal(2, vm.Profiles.Count);

        // Save preserves FlyoutPinned and SecondaryCardsExpanded while persisting updated profiles.
        vm.SaveCommand.Execute(null);
        Assert.True(closed);
        Assert.NotNull(savedSettings);
        Assert.True(savedSettings.FlyoutPinned);
        Assert.False(savedSettings.SecondaryCardsExpanded);
        Assert.Equal(2, savedSettings.Profiles.Count);
        Assert.Equal("2.2", savedSettings.GetPrimaryProfile().GroupId);
        Assert.Equal("lvivska-oblast", savedSettings.GetPrimaryProfile().RegionId);
    }

    [Fact]
    public void NotificationsSoundAndAutostart_BindBrowseResetAndTestProperly()
    {
        var initial = AppSettings.CreateDefault();
        initial.OutageWarningEnabled = true;
        initial.OutageWarningMinutes = 15;
        initial.ScheduleChangeAlertsEnabled = true;
        initial.SoundAlertsEnabled = true;
        initial.AutostartEnabled = true;

        AppSettings? saved = null;
        (bool SoundEnabled, string? CustomPath)? lastTestCall = null;

        var vm = new SettingsViewModel(
            initial,
            currentFeed: null,
            saveSettingsAction: s => saved = s,
            testNotificationAction: (soundEnabled, path) => lastTestCall = (soundEnabled, path),
            browseSoundFileAction: () => @"C:\Media\chime.mp3");

        Assert.False(vm.IsFeedLoaded);
        Assert.False(vm.HasUnsavedChanges);
        Assert.True(vm.NotifyOnlyPrimaryLocation);
        Assert.True(vm.IsNotifyPrimaryOnly);
        Assert.False(vm.IsNotifyAllLocations);
        Assert.True(vm.IsTrayIconHostMode);
        Assert.False(vm.IsTaskbarWidgetHostMode);
        Assert.Equal(UiStrings.SettingsScheduleChangeHintPrimary, vm.ScheduleChangeHintText);
        Assert.Equal("15", vm.OutageWarningMinutesText);
        Assert.False(vm.HasCustomSound);
        Assert.Equal(UiStrings.SettingsSoundDefaultLabel, vm.SoundDisplayName);

        // Switch notification scope to All locations -> updates dynamic hint and marks dirty.
        vm.IsNotifyAllLocations = true;
        Assert.False(vm.NotifyOnlyPrimaryLocation);
        Assert.Equal(UiStrings.SettingsScheduleChangeHintAll, vm.ScheduleChangeHintText);
        Assert.True(vm.HasUnsavedChanges);

        // NumberBox +/- commands step by 5 min and clamp to 1..120.
        vm.IncreaseWarningMinutesCommand.Execute(null);
        Assert.Equal(20, vm.OutageWarningMinutes);
        Assert.Equal("20", vm.OutageWarningMinutesText);

        vm.DecreaseWarningMinutesCommand.Execute(null);
        Assert.Equal(15, vm.OutageWarningMinutes);

        vm.OutageWarningMinutesText = "3";
        vm.DecreaseWarningMinutesCommand.Execute(null);
        Assert.Equal(1, vm.OutageWarningMinutes);
        Assert.False(vm.DecreaseWarningMinutesCommand.CanExecute(null));

        // Out-of-range text clamps to 1..120 on NormalizeWarningMinutesText().
        vm.OutageWarningMinutesText = "200";
        vm.NormalizeWarningMinutesText();
        Assert.Equal(120, vm.OutageWarningMinutes);
        Assert.Equal("120", vm.OutageWarningMinutesText);
        Assert.False(vm.IncreaseWarningMinutesCommand.CanExecute(null));

        vm.OutageWarningMinutesText = "45";
        vm.ScheduleChangeAlertsEnabled = false;
        vm.AutostartEnabled = false;
        vm.IsTaskbarWidgetHostMode = true;
        Assert.Equal(StatusHostMode.TaskbarWidget, vm.HostMode);
        Assert.False(vm.IsTrayIconHostMode);

        vm.BrowseSoundCommand.Execute(null);
        Assert.True(vm.HasCustomSound);
        Assert.Equal("chime.mp3", vm.SoundDisplayName);

        vm.TestNotificationCommand.Execute(null);
        Assert.Equal((true, @"C:\Media\chime.mp3"), lastTestCall);

        // Disable sound and reset to default.
        vm.SoundAlertsEnabled = false;
        vm.ResetSoundCommand.Execute(null);
        Assert.False(vm.HasCustomSound);
        Assert.Null(vm.CustomSoundPath);

        vm.TestNotificationCommand.Execute(null);
        Assert.Equal((false, (string?)null), lastTestCall);

        vm.SaveCommand.Execute(null);
        Assert.False(vm.HasUnsavedChanges);
        Assert.NotNull(saved);
        Assert.False(saved.NotifyOnlyPrimaryLocation);
        Assert.Equal(45, saved.OutageWarningMinutes);
        Assert.False(saved.ScheduleChangeAlertsEnabled);
        Assert.False(saved.SoundAlertsEnabled);
        Assert.Null(saved.CustomSoundPath);
        Assert.False(saved.AutostartEnabled);
        Assert.Equal(StatusHostMode.TaskbarWidget, saved.HostMode);
    }

    [Fact]
    public void FluentDarkTheme_SettingsControlStyles_ParseAndApplyCleanly()
    {
        Exception? threadError = null;

        var staThread = new Thread(() =>
        {
            try
            {
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

                var theme = new ResourceDictionary
                {
                    Source = new Uri("/SvitloBar;component/UI/Styles/FluentDarkTheme.xaml", UriKind.Relative)
                };

                var host = new StackPanel { Width = 480 };
                host.Resources.MergedDictionaries.Add(theme);

                host.Children.Add(new CheckBox { Style = (Style)theme["FluentToggleSwitchStyle"], IsChecked = true });
                host.Children.Add(new RadioButton { Style = (Style)theme["FluentSegmentedRadioButtonStyle"], IsChecked = true, Content = "15 хв" });
                host.Children.Add(new TextBox { Style = (Style)theme["FluentTextBoxStyle"], Tag = "Label" });
                host.Children.Add(new ComboBox { Style = (Style)theme["FluentComboBoxStyle"], ItemsSource = new[] { "1.1", "1.2" }, SelectedIndex = 0 });
                host.Children.Add(new Button { Style = (Style)theme["FluentPrimaryButtonStyle"], Content = "Save" });
                host.Children.Add(new Button { Style = (Style)theme["FluentSecondaryButtonStyle"], Content = "Cancel" });
                host.Children.Add(new Button { Style = (Style)theme["FluentLocationActionButtonStyle"], Content = "Add" });
                host.Children.Add(new Button { Style = (Style)theme["FluentDangerIconButtonStyle"] });

                host.Measure(new Size(480, double.PositiveInfinity));
                host.Arrange(new Rect(0, 0, 480, host.DesiredSize.Height));
                host.UpdateLayout();

                Assert.True(host.ActualHeight > 0);
            }
            catch (Exception ex)
            {
                threadError = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)), "STA Settings theme style test timed out.");
        Assert.Null(threadError);
    }

    [Fact]
    public void ReorderingSecondaryProfiles_KeepsPrimaryFirstUpdatesCanMoveStatesAndMarksDirty()
    {
        var feed = BuildMultiRegionFeed();
        var p1 = new LocationProfile { Label = "Дім", RegionId = "lvivska-oblast", GroupId = "1.1", IsPrimary = true };
        var p2 = new LocationProfile { Label = "Офіс", RegionId = "lvivska-oblast", GroupId = "2.2", IsPrimary = false };
        var p3 = new LocationProfile { Label = "Київ", RegionId = "kyiv", GroupId = "10.1", IsPrimary = false };
        var p4 = new LocationProfile { Label = "Тернопіль", RegionId = "ternopilska-oblast", GroupId = "3.1", IsPrimary = false };

        var initial = new AppSettings { Profiles = [p1, p2, p3, p4] };
        initial.Normalize();

        AppSettings? saved = null;
        var vm = new SettingsViewModel(initial, feed, s => saved = s);

        Assert.False(vm.HasUnsavedChanges);
        Assert.Equal(["1.1", "2.2", "10.1", "3.1"], vm.Profiles.Select(p => p.GroupId).ToArray());

        // Primary cannot move; first secondary cannot move up; last secondary cannot move down.
        Assert.False(vm.Profiles[0].CanMoveUp);
        Assert.False(vm.Profiles[0].CanMoveDown);
        Assert.False(vm.Profiles[1].CanMoveUp);
        Assert.True(vm.Profiles[1].CanMoveDown);
        Assert.True(vm.Profiles[2].CanMoveUp);
        Assert.True(vm.Profiles[2].CanMoveDown);
        Assert.True(vm.Profiles[3].CanMoveUp);
        Assert.False(vm.Profiles[3].CanMoveDown);

        // Move last secondary ("3.1") up -> swaps with "10.1" and marks HasUnsavedChanges = true.
        vm.MoveProfileUpCommand.Execute(vm.Profiles[3]);
        Assert.True(vm.HasUnsavedChanges);
        Assert.Equal(["1.1", "2.2", "3.1", "10.1"], vm.Profiles.Select(p => p.GroupId).ToArray());

        // Move first secondary ("2.2") down -> swaps with "3.1".
        vm.MoveProfileDownCommand.Execute(vm.Profiles[1]);
        Assert.Equal(["1.1", "3.1", "2.2", "10.1"], vm.Profiles.Select(p => p.GroupId).ToArray());
        Assert.False(vm.Profiles[1].CanMoveUp);
        Assert.False(vm.Profiles[3].CanMoveDown);

        // Promoting "2.2" to Primary moves it to index 0 while preserving order of remaining secondaries.
        vm.SetPrimaryProfileCommand.Execute(vm.Profiles[2]);
        Assert.Equal(["2.2", "1.1", "3.1", "10.1"], vm.Profiles.Select(p => p.GroupId).ToArray());
        Assert.True(vm.Profiles[0].IsPrimary);
        Assert.False(vm.Profiles[0].CanMoveUp);
        Assert.False(vm.Profiles[0].CanMoveDown);
        Assert.False(vm.Profiles[1].CanMoveUp);
        Assert.True(vm.Profiles[1].CanMoveDown);

        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        Assert.Equal(["2.2", "1.1", "3.1", "10.1"], saved.Profiles.Select(p => p.GroupId).ToArray());
    }

    [Fact]
    public void ActiveLocationEdit_TrackedInHasUnsavedChangesAndAutoAppliedOnSave()
    {
        var feed = BuildMultiRegionFeed();
        var primary = new LocationProfile { Label = "Дім", RegionId = "lvivska-oblast", GroupId = "1.1", IsPrimary = true };
        var secondary = new LocationProfile { Label = "Офіс", RegionId = "lvivska-oblast", GroupId = "2.2", IsPrimary = false };
        var initial = new AppSettings { Profiles = [primary, secondary] };
        initial.Normalize();

        AppSettings? saved = null;
        bool closed = false;
        var vm = new SettingsViewModel(initial, feed, s => saved = s);
        vm.CloseRequested += (_, _) => closed = true;

        Assert.False(vm.HasUnsavedChanges);

        // Begin editing primary without changing anything yet -> still clean.
        vm.BeginEditProfileCommand.Execute(vm.Profiles[0]);
        Assert.True(vm.IsEditingProfile);
        Assert.False(vm.HasUnsavedChanges);

        // Changing editor label immediately marks HasUnsavedChanges = true even before clicking Update.
        vm.EditorLabel = "Квартира";
        Assert.True(vm.HasUnsavedChanges);

        // Editing into a duplicate (lvivska-oblast, 2.2) blocks Save and surfaces ValidationMessage.
        vm.SelectedGroup = "2.2";
        Assert.False(vm.Save());
        Assert.Null(saved);
        Assert.Equal(UiStrings.SettingsDuplicateProfileWarning, vm.ValidationMessage);

        // Fixing subgroup to valid 1.2 and clicking Save auto-applies the active edit without needing Update click.
        vm.SelectedGroup = "1.2";
        vm.SaveCommand.Execute(null);

        Assert.True(closed);
        Assert.False(vm.IsEditingProfile);
        Assert.False(vm.HasUnsavedChanges);
        Assert.NotNull(saved);
        Assert.Equal("Квартира", saved.Profiles[0].Label);
        Assert.Equal("1.2", saved.Profiles[0].GroupId);
    }
}
