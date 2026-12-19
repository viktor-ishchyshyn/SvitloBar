using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;
using SvitloBar.Tests.TestHelpers;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.UI;

public sealed class FlyoutViewModelTests
{
    private static readonly LocationProfile LvivPrimary = new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Label = "Дім",
        RegionId = "lvivska-oblast",
        GroupId = "1.1",
        IsPrimary = true
    };

    private static readonly LocationProfile TernopilSecondary = new()
    {
        Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Label = "Друг",
        RegionId = "ternopilska-oblast",
        GroupId = "2.2",
        IsPrimary = false
    };

    private static readonly LocationProfile KyivSecondary = new()
    {
        Id = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        Label = string.Empty,
        RegionId = "kyiv",
        GroupId = "10.1",
        IsPrimary = false
    };

    private static ScheduleFeed BuildSampleFeed(bool publishTomorrowForLviv, bool kyivEmergency = false)
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var lvivToday = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage));
        var lvivTomorrow = publishTomorrowForLviv
            ? TestFeedBuilder.BuildDaySchedule(
                dec12,
                SlotState.PowerOn,
                (TestFeedBuilder.Slot(8, 0), TestFeedBuilder.Slot(10, 0), SlotState.Outage))
            : null;

        var ternopilToday = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(17, 0), TestFeedBuilder.Slot(20, 0), SlotState.Outage));

        var kyivToday = TestFeedBuilder.BuildDaySchedule(dec11, SlotState.PowerOn);

        var regions = new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase)
        {
            ["lvivska-oblast"] = new(
                "lvivska-oblast",
                "Львівська область",
                "Lviv Region",
                false,
                new Dictionary<string, GroupSchedule> { ["1.1"] = new("1.1", lvivToday, lvivTomorrow) },
                ["1.1"]),
            ["ternopilska-oblast"] = new(
                "ternopilska-oblast",
                "Тернопільська область",
                "Ternopil Region",
                false,
                new Dictionary<string, GroupSchedule> { ["2.2"] = new("2.2", ternopilToday, null) },
                ["2.2"]),
            ["kyiv"] = new(
                "kyiv",
                "Київ",
                "Kyiv",
                kyivEmergency,
                new Dictionary<string, GroupSchedule> { ["10.1"] = new("10.1", kyivToday, null) },
                ["10.1"])
        };

        return new ScheduleFeed(dec11, dec12, FakeClock.FromKyivLocal(2026, 12, 11, 17, 30), regions);
    }

    [Fact]
    public void Tick_RefreshesMarkersAndCountdownWithoutReplacingCardsOrSegments()
    {
        var vm = new FlyoutViewModel(() => Task.CompletedTask);
        var settings = new AppSettings { Profiles = [LvivPrimary, TernopilSecondary] };
        var calculator = new ScheduleCalculator();
        var now = FakeClock.FromKyivLocal(2026, 12, 11, 17, 40);
        void Update(DateTimeOffset time)
        {
            var feed = BuildSampleFeed(true);
            vm.UpdateState(settings.Profiles.Select(p => calculator.Evaluate(feed, p, time)).ToArray(),
                settings, false, time);
        }

        Update(now);
        var active = vm.ActiveCard!;
        var today = active.TodayTimeline!;
        var tomorrow = active.TomorrowTimeline;
        var compact = Assert.Single(vm.SecondaryCards);
        var miniTimeline = compact.TodayTimeline!;
        var previousCountdown = active.HeroCountdownText;
        var changes = new List<string?>();
        today.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        int mutations = 0;
        vm.SecondaryCards.CollectionChanged += (_, _) => mutations++;
        today.HighlightIntervalForSlot(38);

        Update(now.AddMinutes(1));

        Assert.Same(active, vm.ActiveCard);
        Assert.Same(today, active.TodayTimeline);
        Assert.Same(tomorrow, active.TomorrowTimeline);
        Assert.Same(compact, Assert.Single(vm.SecondaryCards));
        Assert.Same(miniTimeline, compact.TodayTimeline);
        Assert.Equal(0, mutations);
        Assert.Contains(nameof(TimelineBarViewModel.CurrentTimeFraction), changes);
        Assert.Equal(1061.0 / 1440, today.CurrentTimeFraction, 8);
        Assert.Equal(today.CurrentTimeFraction, miniTimeline.CurrentTimeFraction);
        Assert.True(today.Segments[38].IsHighlighted);
        Assert.NotEqual(previousCountdown, active.HeroCountdownText);

        Update(now.AddHours(2));
        Assert.Equal(PowerStatus.Outage, active.Status);
        Assert.Same(today, active.TodayTimeline);
        Assert.Equal(UiStrings.HeroLabelCurrentOutage, active.HeroNextEventCaption);
    }

    [Fact]
    public void Changes_RefreshOnlyAffectedDaysAndInvalidateLocalizedContent()
    {
        var vm = new FlyoutViewModel(() => Task.CompletedTask);
        var settings = new AppSettings { Profiles = [LvivPrimary, TernopilSecondary] };
        var feed = BuildSampleFeed(true);
        var now = FakeClock.FromKyivLocal(2026, 12, 11, 17, 40);
        var calculator = new ScheduleCalculator();
        var snapshot = calculator.Evaluate(feed, LvivPrimary, now);
        var other = calculator.Evaluate(feed, TernopilSecondary, now);
        vm.UpdateState([snapshot, other], settings, false, now);
        var initial = vm.ActiveCard!.TodayTimeline;
        var tomorrow = vm.ActiveCard.TomorrowTimeline;
        var changed = snapshot with
        {
            EffectiveToday = TestFeedBuilder.BuildDaySchedule(snapshot.EffectiveToday!.Date, SlotState.Outage)
        };
        vm.UpdateState([changed, other], settings, true, now);
        Assert.NotSame(initial, vm.ActiveCard.TodayTimeline);
        Assert.Same(tomorrow, vm.ActiveCard.TomorrowTimeline);
        Assert.True(vm.ActiveCard.IsOffline);
        vm.SelectLocation(TernopilSecondary.Id);
        Assert.Null(Assert.Single(vm.SecondaryCards).TomorrowTimeline);
        vm.ReturnToPrimary();
        Assert.NotNull(vm.ActiveCard!.TomorrowTimeline);

        var language = UiStrings.CurrentLanguage;
        try
        {
            UiStrings.ApplyLanguage(AppLanguage.English);
            vm.UpdateState([snapshot, other], settings, false, now);
            Assert.StartsWith(UiStrings.FlyoutTodayLabel, vm.ActiveCard.TodayTimeline!.Title);
            var next = calculator.Evaluate(feed, LvivPrimary, now.AddHours(8));
            vm.UpdateState([next], settings, true, now);
            Assert.Equal(new DateOnly(2026, 12, 12), vm.ActiveCard.TodayTimeline!.Date);
            Assert.True(vm.ActiveCard.TodayTimeline.ShowCurrentTimeMarker);
            Assert.Null(vm.ActiveCard.TomorrowTimeline);
        }
        finally
        {
            UiStrings.ApplyLanguage(language);
        }
    }

    [Fact]
    public void UpdateState_SingleProfileWithUnpublishedAndPublishedTomorrow_HidesOrShowsTomorrowTimeline()
    {
        var calculator = new ScheduleCalculator();
        var evalUtc = FakeClock.FromKyivLocal(2026, 12, 11, 17, 40);
        var settings = new AppSettings { Profiles = [LvivPrimary] };
        settings.Normalize();

        var vm = new FlyoutViewModel(() => Task.CompletedTask);

        // Tomorrow unpublished -> TomorrowTimeline is null, Secondary section hidden.
        var feedNoTomorrow = BuildSampleFeed(publishTomorrowForLviv: false);
        vm.UpdateState(
            [calculator.Evaluate(feedNoTomorrow, LvivPrimary, evalUtc)],
            settings,
            isOffline: false,
            lastUpdatedUtc: feedNoTomorrow.FetchedAtUtc);

        Assert.NotNull(vm.ActiveCard);
        Assert.Equal("Дім", vm.ActiveCard.Title);
        Assert.Equal("Львівська область", vm.ActiveCard.Subtitle);
        Assert.Equal(UiStrings.HeroLabelNextOutage, vm.ActiveCard.HeroNextEventCaption);
        Assert.Equal("19:00 – 21:00", vm.ActiveCard.HeroIntervalText);
        Assert.Equal("Через 1 год 20 хв", vm.ActiveCard.HeroCountdownText);
        Assert.True(vm.ActiveCard.HasTodayTimeline);
        Assert.False(vm.ActiveCard.HasTomorrowTimeline);
        Assert.Null(vm.ActiveCard.TomorrowTimeline);
        Assert.False(vm.HasSecondaryCards);
        Assert.Empty(vm.SecondaryCards);

        // Tomorrow published -> TomorrowTimeline appears with 48 segments and no current-time marker.
        var feedWithTomorrow = BuildSampleFeed(publishTomorrowForLviv: true);
        vm.UpdateState(
            [calculator.Evaluate(feedWithTomorrow, LvivPrimary, evalUtc)],
            settings,
            isOffline: true,
            lastUpdatedUtc: feedWithTomorrow.FetchedAtUtc);

        Assert.NotNull(vm.ActiveCard);
        Assert.True(vm.ActiveCard.HasTomorrowTimeline);
        Assert.NotNull(vm.ActiveCard.TomorrowTimeline);
        Assert.Equal(48, vm.ActiveCard.TomorrowTimeline.Segments.Count);
        Assert.False(vm.ActiveCard.TomorrowTimeline.ShowCurrentTimeMarker);
        Assert.Contains("Офлайн", vm.ActiveCard.LastUpdatedText);
    }

    [Fact]
    public void SelectLocationAndReturnToPrimary_SwapsSecondaryCardAndRestoresPrimaryCleanly()
    {
        var calculator = new ScheduleCalculator();
        var evalUtc = FakeClock.FromKyivLocal(2026, 12, 11, 17, 40);
        var feed = BuildSampleFeed(publishTomorrowForLviv: false, kyivEmergency: true);
        var settings = new AppSettings
        {
            Profiles = [LvivPrimary, TernopilSecondary, KyivSecondary]
        };
        settings.Normalize();

        var snapshots = settings.Profiles
            .Select(p => calculator.Evaluate(feed, p, evalUtc))
            .ToArray();

        var vm = new FlyoutViewModel(() => Task.CompletedTask);
        vm.UpdateState(snapshots, settings, isOffline: false, lastUpdatedUtc: feed.FetchedAtUtc);

        Assert.Equal(LvivPrimary.Id, vm.ActiveCard!.ProfileId);
        Assert.False(vm.IsInspectingSecondary);
        Assert.True(vm.HasSecondaryCards);
        Assert.Equal(2, vm.SecondaryCards.Count);
        Assert.Equal("Інші локації (2)", vm.SecondarySectionHeader);

        // Click Ternopil secondary card -> swaps into ActiveCard; Primary moves first in SecondaryCards.
        vm.SelectLocationCommand.Execute(TernopilSecondary.Id);

        Assert.Equal(TernopilSecondary.Id, vm.ActiveCard!.ProfileId);
        Assert.True(vm.ActiveCard.IsInspected);
        Assert.True(vm.IsInspectingSecondary);
        Assert.Equal(PowerStatus.Outage, vm.ActiveCard.Status);
        Assert.Equal("17:00 – 20:00", vm.ActiveCard.HeroIntervalText);
        Assert.Equal(2, vm.SecondaryCards.Count);
        Assert.Equal(LvivPrimary.Id, vm.SecondaryCards[0].ProfileId);
        Assert.True(vm.SecondaryCards[0].IsPrimaryProfile);

        // Return to primary restores Lviv 1.1.
        vm.ReturnToPrimaryCommand.Execute(null);

        Assert.Equal(LvivPrimary.Id, vm.ActiveCard!.ProfileId);
        Assert.False(vm.ActiveCard.IsInspected);
        Assert.False(vm.IsInspectingSecondary);

        // Inspect Kyiv, then remove Kyiv from settings -> UpdateState falls back safely to Primary.
        vm.SelectLocation(KyivSecondary.Id);
        Assert.Equal(KyivSecondary.Id, vm.ActiveCard!.ProfileId);
        Assert.True(vm.ActiveCard.IsEmergency);

        var reducedSettings = new AppSettings { Profiles = [LvivPrimary, TernopilSecondary] };
        reducedSettings.Normalize();
        vm.UpdateState(snapshots.Take(2).ToArray(), reducedSettings, isOffline: false, lastUpdatedUtc: feed.FetchedAtUtc);

        Assert.Equal(LvivPrimary.Id, vm.ActiveCard!.ProfileId);
        Assert.False(vm.IsInspectingSecondary);
    }

    [Fact]
    public async Task Commands_PinCollapseSettingsAndRefresh_UpdateStateAndPersistPreferences()
    {
        var persisted = new List<(bool Pinned, bool Expanded)>();
        var refreshGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var vm = new FlyoutViewModel(
            refreshAction: () => refreshGate.Task,
            persistUiPreferences: (pinned, expanded) => persisted.Add((pinned, expanded)));

        var settings = AppSettings.CreateDefault();
        settings.FlyoutPinned = false;
        settings.SecondaryCardsExpanded = true;

        // Initial UpdateState must NOT trigger persistence callback.
        vm.UpdateState([], settings, isOffline: false, lastUpdatedUtc: null);
        Assert.Empty(persisted);
        Assert.Equal(UiStrings.FlyoutPinTooltip, vm.PinTooltip);

        // Toggle Pin -> persists and updates tooltip.
        vm.TogglePinCommand.Execute(null);
        Assert.True(vm.IsPinned);
        Assert.Equal(UiStrings.FlyoutUnpinTooltip, vm.PinTooltip);
        Assert.Single(persisted);
        Assert.Equal((true, true), persisted[^1]);

        // Toggle Secondary collapse -> persists.
        vm.ToggleSecondaryCardsCommand.Execute(null);
        Assert.False(vm.IsSecondaryCardsExpanded);
        Assert.Equal(2, persisted.Count);
        Assert.Equal((true, false), persisted[^1]);

        // OpenSettingsCommand raises event.
        bool settingsOpened = false;
        vm.SettingsRequested += (_, _) => settingsOpened = true;
        vm.OpenSettingsCommand.Execute(null);
        Assert.True(settingsOpened);

        // RefreshCommand sets IsRefreshing while in-flight and clears on completion.
        var refreshTask = vm.RefreshCommand.ExecuteAsync();
        Assert.True(vm.IsRefreshing);
        Assert.False(vm.RefreshCommand.CanExecute(null));

        refreshGate.SetResult();
        await refreshTask;

        Assert.False(vm.IsRefreshing);
        Assert.True(vm.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void RefreshCommand_ExecutedFromWpfButtonOnDispatcherThread_CompletesOnUiThreadWithoutCrossThreadCrash()
    {
        Exception? capturedException = null;
        bool completedCleanly = false;

        var staThread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));

            var frame = new DispatcherFrame();
            dispatcher.UnhandledException += (_, args) =>
            {
                capturedException = args.Exception;
                args.Handled = true;
                frame.Continue = false;
            };

            var refreshGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var vm = new FlyoutViewModel(refreshAction: () => refreshGate.Task);

            // Binding a real WPF Button subscribes ButtonBase.OnCanExecuteChanged, which enforces Dispatcher.VerifyAccess().
            var button = new Button { Command = vm.RefreshCommand };

            int canExecuteChanges = 0;
            vm.RefreshCommand.CanExecuteChanged += (_, _) =>
            {
                dispatcher.VerifyAccess();
                canExecuteChanges++;
            };

            // Trigger manual refresh exactly like clicking the WPF Button.
            button.Command.Execute(null);
            Assert.True(vm.IsRefreshing);
            Assert.False(button.IsEnabled);

            // Complete the async refresh from a background ThreadPool thread (matching FeedPollingService).
            _ = Task.Run(async () =>
            {
                await Task.Delay(25);
                refreshGate.SetResult();
                await Task.Delay(60);
                _ = dispatcher.BeginInvoke(() =>
                {
                    completedCleanly = !vm.IsRefreshing && button.IsEnabled && canExecuteChanges >= 2;
                    frame.Continue = false;
                });
            });

            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        });

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)), "STA dispatcher test timed out.");

        Assert.Null(capturedException);
        Assert.True(completedCleanly);
    }

    [Fact]
    public async Task RefreshCommand_WhenRefreshActionThrows_RecoversWithoutCrashingAndResetsIsRefreshing()
    {
        var vm = new FlyoutViewModel(
            refreshAction: async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("Simulated network failure");
            });

        await vm.RefreshCommand.ExecuteAsync();

        Assert.False(vm.IsRefreshing);
        Assert.True(vm.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void UpdateState_NoOutagesToday_SetsFullHeroTextAndHidesHeroSubline()
    {
        var calculator = new ScheduleCalculator();
        var evalUtc = FakeClock.FromKyivLocal(2026, 12, 11, 13, 22);
        var feed = BuildSampleFeed(publishTomorrowForLviv: false, kyivEmergency: false);
        var settings = new AppSettings { Profiles = [KyivSecondary with { IsPrimary = true }] };
        settings.Normalize();

        var vm = new FlyoutViewModel(() => Task.CompletedTask);
        vm.UpdateState(
            [calculator.Evaluate(feed, settings.Profiles[0], evalUtc)],
            settings,
            isOffline: false,
            lastUpdatedUtc: evalUtc);

        Assert.NotNull(vm.ActiveCard);
        Assert.Equal(UiStrings.FlyoutNoChangesToday, vm.ActiveCard.HeroIntervalText);
        Assert.False(vm.ActiveCard.HasHeroSubline);
        Assert.Empty(vm.ActiveCard.HeroCountdownText);
    }

    [Fact]
    public void FluentDarkTheme_LoadsAndAppliesAllFlyoutAndTrayContextMenuStylesCleanly()
    {
        Exception? threadError = null;

        var staThread = new Thread(() =>
        {
            try
            {
                // Ensure WPF pack URI scheme is initialized in headless test hosts.
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

                var theme = new ResourceDictionary
                {
                    Source = new Uri("/SvitloBar;component/UI/Styles/FluentDarkTheme.xaml", UriKind.Relative)
                };

                var contextMenuStyle = Assert.IsType<Style>(theme["FluentContextMenuStyle"]);
                var menuItemStyle = Assert.IsType<Style>(theme["FluentMenuItemStyle"]);
                var separatorStyle = Assert.IsType<Style>(theme["FluentMenuSeparatorStyle"]);
                var compactIconStyle = Assert.IsType<Style>(theme["FluentCompactIconButtonStyle"]);
                var compactToggleStyle = Assert.IsType<Style>(theme["FluentCompactIconToggleButtonStyle"]);

                Assert.NotNull(theme["TimelineTickBrush"]);
                Assert.NotNull(theme["DividerBrush"]);
                Assert.NotNull(theme["MenuSurfaceBrush"]);

                // Apply templates on real WPF controls and measure to verify every ControlTemplate/Storyboard resolves cleanly.
                var host = new StackPanel();
                host.Resources.MergedDictionaries.Add(theme);

                var actionBtn = new Button { Style = compactIconStyle };
                var pinToggle = new ToggleButton { Style = compactToggleStyle, IsChecked = true };
                host.Children.Add(actionBtn);
                host.Children.Add(pinToggle);

                host.Measure(new Size(384, double.PositiveInfinity));
                host.Arrange(new Rect(0, 0, 384, host.DesiredSize.Height));
                host.UpdateLayout();

                Assert.Equal(26.0, actionBtn.ActualWidth, precision: 2);
                Assert.Equal(26.0, pinToggle.ActualHeight, precision: 2);

                var menu = new ContextMenu { Style = contextMenuStyle };
                menu.Resources.MergedDictionaries.Add(theme);
                menu.Items.Add(new MenuItem { Header = UiStrings.MenuOpen, Style = menuItemStyle });
                menu.Items.Add(new Separator { Style = separatorStyle });
                menu.ApplyTemplate();
                menu.Measure(new Size(300, 300));
                Assert.True(menu.DesiredSize.Width >= 196.0);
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
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)), "STA FluentDarkTheme test timed out.");
        Assert.Null(threadError);
    }
}
