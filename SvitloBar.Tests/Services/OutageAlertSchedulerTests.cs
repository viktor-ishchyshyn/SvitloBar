using System.IO;
using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;
using SvitloBar.Core.Scheduling;
using SvitloBar.Resources;
using SvitloBar.Services;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Services;

public sealed class OutageAlertSchedulerTests
{
    private static readonly LocationProfile Lviv11 = new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Label = "Дім",
        RegionId = "lvivska-oblast",
        GroupId = "1.1",
        IsPrimary = true
    };

    private static readonly LocationProfile Lviv22 = new()
    {
        Id = Guid.Parse("22222222-2222-2222-2222-222222222222"),
        Label = "Офіс",
        RegionId = "lvivska-oblast",
        GroupId = "2.2",
        IsPrimary = false
    };

    private static readonly LocationProfile UnselectedKyiv = new()
    {
        Id = Guid.Parse("99999999-9999-9999-9999-999999999999"),
        Label = "Unwatched",
        RegionId = "kyiv",
        GroupId = "10.1",
        IsPrimary = false
    };

    private static LocationStatusSnapshot BuildSnapshotAt(
        LocationProfile profile,
        int evalHour,
        int evalMinute,
        bool isEmergency = false)
    {
        var dec11 = new DateOnly(2026, 12, 11);
        var today = TestFeedBuilder.BuildDaySchedule(
            dec11,
            SlotState.PowerOn,
            (TestFeedBuilder.Slot(19, 0), TestFeedBuilder.Slot(21, 0), SlotState.Outage),
            (TestFeedBuilder.Slot(23, 0), TestFeedBuilder.Slot(24, 0), SlotState.Outage));

        var region = new RegionSchedule(
            profile.RegionId,
            "Львівська область",
            "Lviv Region",
            isEmergency,
            new Dictionary<string, GroupSchedule> { [profile.GroupId] = new(profile.GroupId, today, null) },
            [profile.GroupId]);

        var feed = new ScheduleFeed(
            dec11,
            dec11.AddDays(1),
            FakeClock.FromKyivLocal(2026, 12, 11, 12, 0),
            new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase) { [profile.RegionId] = region });

        var calculator = new ScheduleCalculator();
        return calculator.Evaluate(feed, profile, FakeClock.FromKyivLocal(2026, 12, 11, evalHour, evalMinute));
    }

    [Fact]
    public void PropVariant_MatchesNativeSize()
    {
        Assert.Equal(IntPtr.Size == 8 ? 24 : 16,
            System.Runtime.InteropServices.Marshal.SizeOf<NotificationService.PropVariant>());
    }

    [Fact]
    public void RejectedToast_RetriesUntilAcceptedThenDeduplicates()
    {
        var notifications = new RecordingNotificationService { Accept = false };
        var sound = new RecordingSoundService();
        var scheduler = new OutageAlertScheduler(notifications, sound);
        var snapshot = BuildSnapshotAt(Lviv11, 18, 50);
        var settings = new AppSettings { Profiles = [Lviv11] };
        Assert.Equal(0, scheduler.EvaluateSnapshots([snapshot], settings));
        Assert.Empty(sound.PlayedPaths);
        notifications.Accept = true;
        Assert.Equal(1, scheduler.EvaluateSnapshots([snapshot], settings));
        Assert.Equal(0, scheduler.EvaluateSnapshots([snapshot], settings));
        Assert.Equal(2, notifications.Items.Count);
        Assert.Single(sound.PlayedPaths);
    }

    [Fact]
    public void EvaluateSnapshots_15Vs30MinuteThresholdAndDeduplication_FiresOncePerOutage()
    {
        var notifications = new RecordingNotificationService();
        var sound = new RecordingSoundService();
        var scheduler = new OutageAlertScheduler(notifications, sound);

        var settings = new AppSettings
        {
            Profiles = [Lviv11],
            OutageWarningEnabled = true,
            OutageWarningMinutes = 15,
            SoundAlertsEnabled = true,
            CustomSoundPath = @"C:\Sounds\alert.mp3"
        };
        settings.Normalize();

        // 25 minutes before 19:00 outage -> must NOT fire when threshold is 15 min.
        var snapAt1835 = BuildSnapshotAt(Lviv11, 18, 35);
        Assert.Equal(0, scheduler.EvaluateSnapshots([snapAt1835], settings));
        Assert.Empty(notifications.Items);
        Assert.Empty(sound.PlayedPaths);

        // Switching threshold to 30 min -> now 25m <= 30m fires once with custom sound.
        settings.OutageWarningMinutes = 30;
        Assert.Equal(1, scheduler.EvaluateSnapshots([snapAt1835], settings));
        var sent = Assert.Single(notifications.Items);
        Assert.Contains("Дім", sent.Title);
        Assert.Contains("19:00 – 21:00", sent.Body);
        Assert.True(sent.Silent);
        Assert.Equal([@"C:\Sounds\alert.mp3"], sound.PlayedPaths);

        // Repeated evaluation 10 minutes later (18:45) for the SAME 19:00 outage -> deduplicated!
        var snapAt1845 = BuildSnapshotAt(Lviv11, 18, 45);
        Assert.Equal(0, scheduler.EvaluateSnapshots([snapAt1845], settings));
        Assert.Single(notifications.Items);
        Assert.Single(sound.PlayedPaths);

        // Later distinct outage at 23:00 (evaluated at 22:45 -> 15m away) -> fires again!
        var snapAt2245 = BuildSnapshotAt(Lviv11, 22, 45);
        Assert.Equal(1, scheduler.EvaluateSnapshots([snapAt2245], settings));
        Assert.Equal(2, notifications.Items.Count);
        Assert.Contains("23:00 – 24:00", notifications.Items[1].Body);
        Assert.Equal(2, sound.PlayedPaths.Count);

        // Custom lead time (e.g. 45 min) works when NotifyOnlyPrimaryLocation == false;
        // when NotifyOnlyPrimaryLocation == true, secondary Lviv22 is skipped.
        settings.Profiles = [Lviv11, Lviv22];
        settings.OutageWarningMinutes = 45;
        settings.NotifyOnlyPrimaryLocation = true;
        var snapLviv22At1820 = BuildSnapshotAt(Lviv22, 18, 20);
        Assert.Equal(0, scheduler.EvaluateSnapshots([snapLviv22At1820], settings));

        settings.NotifyOnlyPrimaryLocation = false;
        Assert.Equal(1, scheduler.EvaluateSnapshots([snapLviv22At1820], settings));
        Assert.Equal(3, notifications.Items.Count);
    }

    [Fact]
    public void EvaluateSnapshots_RespectsIndependentTogglesAndSuppressesEmergency()
    {
        var notifications = new RecordingNotificationService();
        var sound = new RecordingSoundService();
        var scheduler = new OutageAlertScheduler(notifications, sound);

        var snap = BuildSnapshotAt(Lviv11, 18, 50);

        // Outage warnings disabled -> no toast, no sound.
        var disabledSettings = new AppSettings
        {
            Profiles = [Lviv11],
            OutageWarningEnabled = false,
            OutageWarningMinutes = 15,
            SoundAlertsEnabled = true
        };
        Assert.Equal(0, scheduler.EvaluateSnapshots([snap], disabledSettings));
        Assert.Empty(notifications.Items);
        Assert.Empty(sound.PlayedPaths);

        // Emergency mode active -> skip scheduled outage countdown warning.
        var emergencySnap = BuildSnapshotAt(Lviv11, 18, 50, isEmergency: true);
        var enabledSilentSettings = new AppSettings
        {
            Profiles = [Lviv11],
            OutageWarningEnabled = true,
            OutageWarningMinutes = 15,
            SoundAlertsEnabled = false
        };
        Assert.Equal(0, scheduler.EvaluateSnapshots([emergencySnap], enabledSilentSettings));

        // Outage warnings enabled, sound OFF -> silent Toast fires, SoundService NOT called.
        Assert.Equal(1, scheduler.EvaluateSnapshots([snap], enabledSilentSettings));
        var toast = Assert.Single(notifications.Items);
        Assert.True(toast.Silent);
        Assert.Empty(sound.PlayedPaths);
    }

    [Fact]
    public void HandleScheduleChanges_FiltersStrictlyToSelectedProfilesAndRespectsToggles()
    {
        var notifications = new RecordingNotificationService();
        var sound = new RecordingSoundService();
        var scheduler = new OutageAlertScheduler(notifications, sound);

        var dec11 = new DateOnly(2026, 12, 11);
        var dec12 = new DateOnly(2026, 12, 12);

        var addedInterval = new ScheduleInterval(
            new DateTime(2026, 12, 11, 19, 0, 0),
            new DateTime(2026, 12, 11, 21, 0, 0),
            SlotState.Outage);
        var tomorrowOutage = new ScheduleInterval(
            new DateTime(2026, 12, 12, 8, 0, 0),
            new DateTime(2026, 12, 12, 10, 0, 0),
            SlotState.Outage);

        var changes = new List<ScheduleChangeEvent>
        {
            new(Lviv11, "Львівська область", "Lviv Region",
                ScheduleChangeKind.TodayScheduleChanged,
                [dec11], [addedInterval], [], []),
            new(UnselectedKyiv, "Київ", "Kyiv",
                ScheduleChangeKind.TodayScheduleChanged | ScheduleChangeKind.EmergencyStarted,
                [dec11], [addedInterval], [], []),
            new(Lviv22, "Львівська область", "Lviv Region",
                ScheduleChangeKind.TomorrowSchedulePublished,
                [dec12], [], [], [tomorrowOutage])
        };

        var settings = new AppSettings
        {
            Profiles = [Lviv11, Lviv22],
            OutageWarningEnabled = false,
            ScheduleChangeAlertsEnabled = true,
            NotifyOnlyPrimaryLocation = true,
            SoundAlertsEnabled = true
        };
        settings.Normalize();

        // When NotifyOnlyPrimaryLocation == true -> ONLY primary Lviv 1.1 notifies (secondary Lviv 2.2 and unwatched Kyiv ignored).
        int primaryOnlyCount = scheduler.HandleScheduleChanges(changes, settings);
        Assert.Equal(1, primaryOnlyCount);
        Assert.Single(notifications.Items);
        Assert.Contains("Дім", notifications.Items[0].Title);
        Assert.Single(sound.PlayedPaths);

        // When NotifyOnlyPrimaryLocation == false -> both watched profiles (Lviv 1.1 & Lviv 2.2) notify; unwatched Kyiv 10.1 is ignored.
        settings.NotifyOnlyPrimaryLocation = false;
        int sentCount = scheduler.HandleScheduleChanges(changes, settings);
        Assert.Equal(2, sentCount);
        Assert.Equal(3, notifications.Items.Count);
        Assert.Contains("Дім", notifications.Items[1].Title);
        Assert.Contains("19:00 – 21:00", notifications.Items[1].Body);
        Assert.Contains("Офіс", notifications.Items[2].Title);
        Assert.Contains("08:00 – 10:00", notifications.Items[2].Body);
        Assert.DoesNotContain(notifications.Items, item => item.Title.Contains("Київ"));
        Assert.Equal(2, sound.PlayedPaths.Count);

        // When ScheduleChangeAlertsEnabled == false -> zero notifications and zero additional sounds.
        settings.ScheduleChangeAlertsEnabled = false;
        Assert.Equal(0, scheduler.HandleScheduleChanges(changes, settings));
        Assert.Equal(3, notifications.Items.Count);
        Assert.Equal(2, sound.PlayedPaths.Count);
    }

    [Fact]
    public void SendTestNotification_AndToastXmlBuilder_WorkWithSoundToggleAndEscaping()
    {
        var notifications = new RecordingNotificationService();
        var sound = new RecordingSoundService();
        var scheduler = new OutageAlertScheduler(notifications, sound);

        scheduler.SendTestNotification(soundEnabled: false, customSoundPath: @"C:\a.wav");
        Assert.Single(notifications.Items);
        Assert.Equal(UiStrings.NotificationTestTitle, notifications.Items[0].Title);
        Assert.Empty(sound.PlayedPaths);

        scheduler.SendTestNotification(soundEnabled: true, customSoundPath: @"C:\a.wav");
        Assert.Equal(2, notifications.Items.Count);
        Assert.Equal([@"C:\a.wav"], sound.PlayedPaths);

        // Verify Toast XML escaping, silent flag, and appLogoOverride URI.
        string tempLogo = Path.Combine(Path.GetTempPath(), $"SvitloBarLogo_{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(tempLogo, [1, 2, 3]);
            string xml = NotificationService.BuildToastXml("A & B <test>", "Body > 0", tempLogo, silent: true);

            Assert.Contains("A &amp; B &lt;test&gt;", xml);
            Assert.Contains("Body &gt; 0", xml);
            Assert.Contains("<audio silent=\"true\" />", xml);
            Assert.Contains("placement=\"appLogoOverride\"", xml);
            Assert.Contains("file:///", xml);
        }
        finally
        {
            if (File.Exists(tempLogo))
            {
                File.Delete(tempLogo);
            }
        }
    }

    [Fact]
    public void SoundService_IsSupportedSoundFile_ValidatesExtensionsAndExistence()
    {
        string tempWav = Path.Combine(Path.GetTempPath(), $"SvitloBarTest_{Guid.NewGuid():N}.wav");
        string tempMp3 = Path.Combine(Path.GetTempPath(), $"SvitloBarTest_{Guid.NewGuid():N}.mp3");
        string tempTxt = Path.Combine(Path.GetTempPath(), $"SvitloBarTest_{Guid.NewGuid():N}.txt");

        try
        {
            File.WriteAllBytes(tempWav, [0]);
            File.WriteAllBytes(tempMp3, [0]);
            File.WriteAllBytes(tempTxt, [0]);

            Assert.True(SoundService.IsSupportedSoundFile(tempWav));
            Assert.True(SoundService.IsSupportedSoundFile(tempMp3));
            Assert.False(SoundService.IsSupportedSoundFile(tempTxt));
            Assert.False(SoundService.IsSupportedSoundFile(@"C:\nonexistent\missing.wav"));
            Assert.False(SoundService.IsSupportedSoundFile("  "));
        }
        finally
        {
            foreach (string path in new[] { tempWav, tempMp3, tempTxt })
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public event EventHandler? NotificationActivated
        {
            add { }
            remove { }
        }

        public List<(string Title, string Body, bool Silent)> Items { get; } = [];

        public void Initialize()
        {
        }

        public bool Accept { get; set; } = true;

        public bool ShowNotification(string title, string body, bool silent = true)
        {
            Items.Add((title, body, silent));
            return Accept;
        }
    }

    private sealed class RecordingSoundService : ISoundService
    {
        public List<string?> PlayedPaths { get; } = [];

        public void PlayAlert(string? customSoundPath = null)
        {
            PlayedPaths.Add(customSoundPath);
        }

        public void Dispose()
        {
        }
    }
}
