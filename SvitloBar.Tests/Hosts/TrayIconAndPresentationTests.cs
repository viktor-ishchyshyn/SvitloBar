using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Hosts;
using SvitloBar.Resources;
using SvitloBar.Services;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Hosts;

public sealed class TrayIconAndPresentationTests
{
    [Theory]
    [InlineData(PowerStatus.PowerOn)]
    [InlineData(PowerStatus.Outage)]
    [InlineData(PowerStatus.Possible)]
    [InlineData(PowerStatus.Emergency)]
    [InlineData(PowerStatus.Unknown)]
    public void TrayIconRenderer_CreateIcon_ProducesValid32x32IconsForAllStates(PowerStatus status)
    {
        using var onlineIcon = TrayIconRenderer.CreateIcon(status, isOffline: false);
        Assert.Equal(32, onlineIcon.Width);
        Assert.Equal(32, onlineIcon.Height);

        using var offlineIcon = TrayIconRenderer.CreateIcon(status, isOffline: true);
        Assert.Equal(32, offlineIcon.Width);
        Assert.Equal(32, offlineIcon.Height);
    }

    [Theory]
    [InlineData(PowerStatus.PowerOn, 74, 222, 128)]   // #4ADE80
    [InlineData(PowerStatus.Outage, 244, 63, 94)]     // #F43F5E
    [InlineData(PowerStatus.Possible, 250, 204, 21)]  // #FACC15
    [InlineData(PowerStatus.Emergency, 251, 146, 60)] // #FB923C
    [InlineData(PowerStatus.Unknown, 148, 163, 184)]  // #94A3B8
    public void TrayIconRenderer_RenderBitmap_UsesExactStatusColorOnTransparentBackground(
        PowerStatus status,
        byte r,
        byte g,
        byte b)
    {
        var expectedColor = TrayIconRenderer.GetStatusColor(status);
        Assert.Equal(r, expectedColor.R);
        Assert.Equal(g, expectedColor.G);
        Assert.Equal(b, expectedColor.B);

        using var bitmap = TrayIconRenderer.RenderBitmap(status, isOffline: false);

        // Background corners must remain transparent (no background circle).
        Assert.Equal(0, bitmap.GetPixel(0, 0).A);
        Assert.Equal(0, bitmap.GetPixel(31, 0).A);
        Assert.Equal(0, bitmap.GetPixel(0, 31).A);
        Assert.Equal(0, bitmap.GetPixel(26, 26).A);

        // Center of the lightning bolt must be filled with the exact status color.
        var centerPixel = bitmap.GetPixel(16, 16);
        Assert.Equal(255, centerPixel.A);
        Assert.Equal(r, centerPixel.R);
        Assert.Equal(g, centerPixel.G);
        Assert.Equal(b, centerPixel.B);
    }

    [Fact]
    public void TrayIconRenderer_RenderBitmap_OfflineModeDrawsBottomRightBadge()
    {
        using var onlineBitmap = TrayIconRenderer.RenderBitmap(PowerStatus.PowerOn, isOffline: false);
        using var offlineBitmap = TrayIconRenderer.RenderBitmap(PowerStatus.PowerOn, isOffline: true);

        // Bottom-right badge region is transparent when online, opaque when offline.
        Assert.Equal(0, onlineBitmap.GetPixel(26, 26).A);
        Assert.Equal(255, offlineBitmap.GetPixel(26, 26).A);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(IntPtr process, uint flags);

    [Fact]
    public void TrayIconRenderer_RepeatedCreationAndDisposal_DoesNotThrowOrLeakHandles()
    {
        PowerStatus[] states =
        [
            PowerStatus.PowerOn,
            PowerStatus.Outage,
            PowerStatus.Possible,
            PowerStatus.Emergency,
            PowerStatus.Unknown
        ];

        using var process = Process.GetCurrentProcess();
        // Keep one live icon so both counters are nonzero even in a headless test host.
        using var warmup = TrayIconRenderer.CreateIcon(PowerStatus.Unknown, isOffline: true);
        uint gdi = GetGuiResources(process.Handle, 0);
        uint user = GetGuiResources(process.Handle, 1);
        Assert.True(gdi > 0 && user > 0);

        for (int i = 0; i < 300; i++)
        {
            using var icon = TrayIconRenderer.CreateIcon(states[i % states.Length], isOffline: (i % 2) == 0);
            Assert.NotEqual(IntPtr.Zero, icon.Handle);
        }

        // Allow a small fixed margin for process-wide framework initialization.
        Assert.InRange(GetGuiResources(process.Handle, 0), 1u, gdi + 5);
        Assert.InRange(GetGuiResources(process.Handle, 1), 1u, user + 5);
    }

    [Fact]
    public void TrayIconHost_TruncateTooltip_Enforces127CharacterWindowsLimit()
    {
        string overlong = new('А', 200);
        string truncated = TrayIconHost.TruncateTooltip(overlong);

        Assert.Equal(TrayIconHost.MaxTooltipLength, truncated.Length);
        Assert.EndsWith("…", truncated);

        Assert.Equal(UiStrings.AppName, TrayIconHost.TruncateTooltip("   "));
    }

    [Fact]
    public void StatusPresentationBuilder_FormatsUkrainianDurationsAndOfflineTooltip()
    {
        Assert.Equal("< 1 хв", StatusPresentationBuilder.FormatDuration(TimeSpan.FromSeconds(25)));
        Assert.Equal("45 хв", StatusPresentationBuilder.FormatDuration(TimeSpan.FromMinutes(45)));
        Assert.Equal("2 год", StatusPresentationBuilder.FormatDuration(TimeSpan.FromHours(2)));
        Assert.Equal("1 год 20 хв", StatusPresentationBuilder.FormatDuration(TimeSpan.FromMinutes(80)));

        var date = new DateOnly(2026, 12, 11);
        var profile = new LocationProfile
        {
            Label = "Дім",
            RegionId = "lvivska-oblast",
            GroupId = "1.1",
            IsPrimary = true
        };

        var today = TestFeedBuilder.BuildDaySchedule(
            date,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage));
        var region = new RegionSchedule(
            "lvivska-oblast",
            "Львівська область",
            "Lviv Region",
            false,
            new Dictionary<string, GroupSchedule> { ["1.1"] = new("1.1", today, null) },
            ["1.1"]);
        var feed = new ScheduleFeed(
            date,
            date.AddDays(1),
            DateTimeOffset.UtcNow,
            new Dictionary<string, RegionSchedule> { ["lvivska-oblast"] = region });

        var calculator = new ScheduleCalculator();
        var snapshot = calculator.Evaluate(feed, profile, FakeClock.FromKyivLocal(2026, 12, 11, 17, 40));

        var presentation = StatusPresentationBuilder.Build(snapshot, isOffline: true, feed.FetchedAtUtc);

        Assert.Equal(PowerStatus.PowerOn, presentation.Status);
        Assert.Equal("Дім — Львівська область (1.1)", presentation.LocationTitle);
        Assert.Equal("Світло є", presentation.StatusText);
        Assert.Equal("1 год 20 хв", presentation.ShortCountdownText);
        Assert.Contains("(офлайн)", presentation.TooltipText);
        Assert.Contains("19:00", presentation.TooltipText);
        Assert.True(presentation.TooltipText.Length <= TrayIconHost.MaxTooltipLength);
    }

    [Fact]
    public void TrayIconHost_BuildWpfContextMenu_CreatesLocalizedFluentMenuWithIconsAndEvents()
    {
        Exception? threadError = null;

        var staThread = new Thread(() =>
        {
            try
            {
                using var host = new TrayIconHost();
                bool flyoutRaised = false;
                bool refreshRaised = false;
                bool settingsRaised = false;
                bool exitRaised = false;

                host.FlyoutRequested += (_, _) => flyoutRaised = true;
                host.RefreshRequested += (_, _) => refreshRaised = true;
                host.SettingsRequested += (_, _) => settingsRaised = true;
                host.ExitRequested += (_, _) => exitRaised = true;

                ContextMenu menu = host.BuildWpfContextMenu();

                Assert.Equal(PlacementMode.MousePoint, menu.Placement);
                Assert.False(menu.StaysOpen);
                Assert.Equal(5, menu.Items.Count);
                Assert.IsType<Separator>(menu.Items[3]);

                var menuItems = menu.Items.OfType<MenuItem>().ToArray();
                Assert.Equal(4, menuItems.Length);
                Assert.Equal(UiStrings.MenuOpen, menuItems[0].Header);
                Assert.Equal(UiStrings.MenuRefreshNow, menuItems[1].Header);
                Assert.Equal(UiStrings.MenuSettings, menuItems[2].Header);
                Assert.Equal(UiStrings.MenuExit, menuItems[3].Header);
                Assert.All(menuItems, item => Assert.IsType<TextBlock>(item.Icon));

                menuItems[0].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                menuItems[1].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                menuItems[2].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
                menuItems[3].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));

                Assert.True(flyoutRaised);
                Assert.True(refreshRaised);
                Assert.True(settingsRaised);
                Assert.True(exitRaised);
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
        Assert.True(staThread.Join(TimeSpan.FromSeconds(5)), "STA WPF ContextMenu test timed out.");
        Assert.Null(threadError);
    }
}
