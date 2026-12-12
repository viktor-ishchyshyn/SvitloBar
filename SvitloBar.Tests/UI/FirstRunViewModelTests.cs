using System.Globalization;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;
using SvitloBar.Resources;
using SvitloBar.Tests.TestHelpers;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.UI;

public sealed class FirstRunViewModelTests : IDisposable
{
    public FirstRunViewModelTests()
    {
        UiStrings.ApplyLanguage(AppLanguage.Ukrainian);
    }

    public void Dispose()
    {
        UiStrings.ApplyLanguage(AppLanguage.Ukrainian);
    }

    [Theory]
    [InlineData("uk", AppLanguage.Ukrainian)]
    [InlineData("uk-UA", AppLanguage.Ukrainian)]
    [InlineData("en", AppLanguage.English)]
    [InlineData("en-US", AppLanguage.English)]
    [InlineData("de-DE", AppLanguage.English)]
    public void DetectSystemLanguage_MapsUkrainianToUkAndOthersToEnglish(string cultureName, AppLanguage expected)
    {
        var detected = UiStrings.DetectSystemLanguage(CultureInfo.GetCultureInfo(cultureName));
        Assert.Equal(expected, detected);
    }

    [Fact]
    public void LivePreview_LanguageAndThemeUpdatesImmediatelyAndLocalizesRegions()
    {
        var feed = CreateSampleFeed();
        var previewedLanguages = new List<AppLanguage>();
        var previewedThemes = new List<AppThemeMode>();

        var settings = AppSettings.CreateDefault();
        settings.Language = AppLanguage.Ukrainian;

        var vm = new FirstRunViewModel(
            initialSettings: settings,
            initialFeed: feed,
            initialIsOffline: false,
            isWindows11: true,
            completeSetupAction: (_, _) => { },
            previewThemeAction: mode => previewedThemes.Add(mode),
            previewLanguageAction: lang => previewedLanguages.Add(lang));

        Assert.True(vm.IsFeedLoaded);
        Assert.False(vm.IsLoadingFeed);
        Assert.False(vm.IsOfflineError);
        Assert.Equal("lvivska-oblast", vm.SelectedRegion?.RegionId);
        Assert.Equal("Львівська область", vm.SelectedRegion?.DisplayName);

        // Select Ternopil queue 2.2, then switch language to English -> selection preserved & localized.
        vm.SelectedRegion = vm.AvailableRegions.First(r => r.RegionId == "ternopilska-oblast");
        vm.SelectedGroup = "2.2";

        vm.IsEnglishLanguage = true;
        Assert.Equal([AppLanguage.English], previewedLanguages);
        Assert.Equal("ternopilska-oblast", vm.SelectedRegion?.RegionId);
        Assert.Equal("Ternopil Region", vm.SelectedRegion?.DisplayName);
        Assert.Equal("2.2", vm.SelectedGroup);

        vm.IsDarkThemeMode = true;
        vm.IsLightThemeMode = true;
        Assert.Equal([AppThemeMode.Dark, AppThemeMode.Light], previewedThemes);
    }

    [Fact]
    public void FeedStates_TransitionsFromLoadingToOfflineToLoaded()
    {
        var settings = AppSettings.CreateDefault();
        int retryCalls = 0;

        var vm = new FirstRunViewModel(
            initialSettings: settings,
            initialFeed: null,
            initialIsOffline: false,
            isWindows11: true,
            completeSetupAction: (_, _) => { },
            refreshFeedAction: () =>
            {
                retryCalls++;
                return Task.CompletedTask;
            });

        // Initially waiting for feed.
        Assert.True(vm.IsLoadingFeed);
        Assert.False(vm.IsOfflineError);
        Assert.False(vm.IsFeedLoaded);

        // Network fails -> offline error shown with Retry enabled.
        vm.UpdateFromFeedState(feed: null, isOffline: true);
        Assert.False(vm.IsLoadingFeed);
        Assert.True(vm.IsOfflineError);
        Assert.True(vm.RetryLoadFeedCommand.CanExecute(null));

        vm.RetryLoadFeedCommand.Execute(null);
        Assert.Equal(1, retryCalls);

        // Feed arrives -> clears loading & offline indicators and populates regions.
        vm.UpdateFromFeedState(CreateSampleFeed(), isOffline: false);
        Assert.True(vm.IsFeedLoaded);
        Assert.False(vm.IsLoadingFeed);
        Assert.False(vm.IsOfflineError);
        Assert.Equal(2, vm.AvailableRegions.Count);
    }

    [Fact]
    public void Windows10_HidesTaskbarModeSelectorAndLocksToTrayIcon()
    {
        var settings = AppSettings.CreateDefault();
        settings.HostMode = StatusHostMode.TaskbarWidget;

        AppSettings? saved = null;
        var vm = new FirstRunViewModel(
            initialSettings: settings,
            initialFeed: CreateSampleFeed(),
            initialIsOffline: false,
            isWindows11: false,
            completeSetupAction: (s, _) => saved = s);

        Assert.False(vm.ShowTaskbarModeSelector);
        Assert.Equal(StatusHostMode.TrayIcon, vm.HostMode);

        // Attempting to select widget on Windows 10 remains locked to TrayIcon.
        vm.IsTaskbarWidgetHostMode = true;
        Assert.Equal(StatusHostMode.TrayIcon, vm.HostMode);

        vm.ConfirmAndStart();
        Assert.NotNull(saved);
        Assert.Equal(StatusHostMode.TrayIcon, saved.HostMode);
    }

    [Fact]
    public void ConfirmAndStart_PersistsChoicesAndIsIdempotent()
    {
        var settings = AppSettings.CreateDefault();
        AppSettings? saved = null;
        bool? completedByUser = null;
        int callbackCount = 0;
        int closeCount = 0;

        var vm = new FirstRunViewModel(
            initialSettings: settings,
            initialFeed: CreateSampleFeed(),
            initialIsOffline: false,
            isWindows11: true,
            completeSetupAction: (s, byUser) =>
            {
                saved = s;
                completedByUser = byUser;
                callbackCount++;
            });
        vm.CloseRequested += (_, _) => closeCount++;

        vm.SelectedRegion = vm.AvailableRegions.First(r => r.RegionId == "ternopilska-oblast");
        vm.SelectedGroup = "2.2";
        vm.IsEnglishLanguage = true;
        vm.IsDarkThemeMode = true;
        vm.AutostartEnabled = false;
        vm.IsTaskbarWidgetHostMode = true;

        vm.StartCommand.Execute(null);
        // Subsequent confirm/dismiss must not re-fire completion.
        vm.ConfirmAndStart();
        vm.DismissWithDefaults();

        Assert.Equal(1, callbackCount);
        Assert.Equal(1, closeCount);
        Assert.True(completedByUser);
        Assert.NotNull(saved);
        Assert.True(saved.FirstRunCompleted);
        Assert.Equal(AppLanguage.English, saved.Language);
        Assert.Equal(AppThemeMode.Dark, saved.ThemeMode);
        Assert.False(saved.AutostartEnabled);
        Assert.Equal(StatusHostMode.TaskbarWidget, saved.HostMode);
        Assert.Single(saved.Profiles);
        Assert.Equal("ternopilska-oblast", saved.Profiles[0].RegionId);
        Assert.Equal("2.2", saved.Profiles[0].GroupId);
        Assert.True(saved.Profiles[0].IsPrimary);
    }

    [Fact]
    public void DismissWithDefaults_AppliesDefaultsInTrayModeWithoutCrash()
    {
        var settings = AppSettings.CreateDefault();
        settings.Language = AppLanguage.Ukrainian;
        AppSettings? saved = null;
        bool? completedByUser = null;

        var vm = new FirstRunViewModel(
            initialSettings: settings,
            initialFeed: null,
            initialIsOffline: true,
            isWindows11: true,
            completeSetupAction: (s, byUser) =>
            {
                saved = s;
                completedByUser = byUser;
            });

        // User tweaked widget mode before hitting X -> dismiss reverts to safe defaults in Tray mode.
        vm.IsTaskbarWidgetHostMode = true;
        vm.DismissWithDefaults();

        Assert.False(completedByUser);
        Assert.NotNull(saved);
        Assert.True(saved.FirstRunCompleted);
        Assert.True(saved.AutostartEnabled);
        Assert.Equal(StatusHostMode.TrayIcon, saved.HostMode);
        Assert.Equal(AppSettings.DefaultRegionId, saved.GetPrimaryProfile().RegionId);
        Assert.Equal(AppSettings.DefaultGroupId, saved.GetPrimaryProfile().GroupId);
    }

    private static ScheduleFeed CreateSampleFeed()
    {
        var today = new DateOnly(2026, 12, 11);
        var tomorrow = new DateOnly(2026, 12, 12);
        var slots = TestFeedBuilder.BuildSlotsMap(1);

        var lviv = TestFeedBuilder.BuildRegionObject(
            "lvivska-oblast",
            "Львівська область",
            "Lviv Region",
            false,
            new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
            {
                ["1.1"] = new() { ["2026-12-11"] = slots },
                ["1.2"] = new() { ["2026-12-11"] = slots }
            });

        var ternopil = TestFeedBuilder.BuildRegionObject(
            "ternopilska-oblast",
            "Тернопільська область",
            "Ternopil Region",
            false,
            new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
            {
                ["1.1"] = new() { ["2026-12-11"] = slots },
                ["2.2"] = new() { ["2026-12-11"] = slots }
            });

        string json = TestFeedBuilder.BuildFeedJson(today, tomorrow, lviv, ternopil);
        return new ScheduleFeedParser().Parse(json, DateTimeOffset.UtcNow);
    }
}
