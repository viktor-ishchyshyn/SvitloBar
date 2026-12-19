using System.IO;
using SvitloBar.Core.Models;
using SvitloBar.Core.Storage;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Storage;

public sealed class StorageTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppDataPaths _paths;

    public StorageTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"SvitloBarTests_{Guid.NewGuid():N}");
        _paths = new AppDataPaths(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Shortcut_RoundTripsAndInvalidCombinationsDefaultToDisabled()
    {
        var store = new SettingsStore(_paths);
        var settings = AppSettings.CreateDefault();
        Assert.False(settings.Shortcut.Enabled);
        settings.Shortcut = new FlyoutShortcut { Enabled = true, Modifiers = FlyoutShortcut.ControlShift, Key = "Y" };
        store.Save(settings);
        Assert.Equal(settings.Shortcut, store.Load().Shortcut);
        settings.Shortcut = settings.Shortcut with { Modifiers = "" };
        store.Save(settings);
        Assert.False(store.Load().Shortcut.Enabled);
    }

    [Fact]
    public async Task FeedCacheStore_SaveAndTryLoad_RoundTripsAtomicallyAndPreservesCacheOnInvalidWrite()
    {
        var store = new FeedCacheStore(_paths);
        var today = new DateOnly(2026, 12, 11);
        var tomorrow = new DateOnly(2026, 12, 12);
        var fetchedAt = new DateTimeOffset(2026, 12, 11, 14, 15, 0, TimeSpan.Zero);

        var schedule = new Dictionary<string, Dictionary<string, Dictionary<string, object?>>>
        {
            ["1.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(1) }
        };

        string validJson = TestFeedBuilder.BuildFeedJson(
            today,
            tomorrow,
            TestFeedBuilder.BuildRegionObject("lvivska-oblast", "Львівська область", "Lviv Region", false, schedule));

        var saved = await store.SaveAsync(validJson, fetchedAt, eTag: "\"etag-1\"");
        Assert.Equal(today, saved.DateToday);

        var loaded = store.TryLoad();
        Assert.NotNull(loaded);
        Assert.Equal(validJson, loaded.RawJson);
        Assert.Equal(fetchedAt, loaded.Metadata.FetchedAtUtc);
        Assert.Equal("\"etag-1\"", loaded.Metadata.ETag);
        Assert.NotNull(loaded.Feed.GetRegion("lvivska-oblast"));

        // Ensure no stray .tmp files were left behind.
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        // Attempt to save invalid JSON -> must throw and leave prior valid cache untouched.
        await Assert.ThrowsAsync<FormatException>(() => store.SaveAsync("{broken", fetchedAt.AddMinutes(10)));

        string empty = TestFeedBuilder.BuildFeedJson(today, tomorrow);
        await Assert.ThrowsAsync<FormatException>(() => store.SaveAsync(empty, fetchedAt));
        var unknown = TestFeedBuilder.BuildFeedJson(today, tomorrow,
            TestFeedBuilder.BuildRegionObject("kyiv", "Kyiv", "Kyiv", false, new()
            {
                ["1.1"] = new() { ["2026-12-11"] = TestFeedBuilder.BuildSlotsMap(0) }
            }));
        Assert.Throws<FormatException>(() => store.Save(unknown, fetchedAt));
        Assert.Throws<FormatException>(() => store.Save(validJson.Replace("2026-12-12", "2026-12-13"), fetchedAt));
        Assert.Equal(validJson, File.ReadAllText(_paths.FeedCacheFilePath));

        var stillLoaded = store.TryLoad();
        Assert.NotNull(stillLoaded);
        Assert.Equal("\"etag-1\"", stillLoaded.Metadata.ETag);
    }

    [Fact]
    public void FeedCacheStore_CorruptedFiles_RecoversGracefully()
    {
        var store = new FeedCacheStore(_paths);

        // Missing file returns null.
        Assert.Null(store.TryLoad());

        // Corrupted last-feed.json returns null without throwing.
        _paths.EnsureDirectoryExists();
        File.WriteAllText(_paths.FeedCacheFilePath, "{corrupted");
        Assert.Null(store.TryLoad());

        // Malformed UTF-16 unpaired surrogate in JSON string returns null without throwing.
        File.WriteAllText(_paths.FeedCacheFilePath, """{"date_today":"2026-12-12","regions":[{"cpu":"x","name_ua":"\uD800","emergency":true}]}""");
        Assert.Null(store.TryLoad());

        // Valid feed with missing/corrupted metadata still loads via file timestamp fallback.
        var validJson = TestFeedBuilder.BuildFeedJson(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 12),
            TestFeedBuilder.BuildRegionObject("kyiv", "Kyiv", "Kyiv", true, null));
        File.WriteAllText(_paths.FeedCacheFilePath, validJson);
        File.WriteAllText(_paths.FeedMetadataFilePath, "{corrupted-meta");

        var loaded = store.TryLoad();
        Assert.NotNull(loaded);
        Assert.Null(loaded.Metadata.ETag);
        Assert.NotEqual(default, loaded.Metadata.FetchedAtUtc);

        store.Save(validJson, DateTimeOffset.UtcNow, "old");
        // Simulate losing power after replacing the JSON but before replacing its metadata.
        File.WriteAllText(_paths.FeedCacheFilePath, validJson.Replace("kyiv", "lviv"));
        var recovered = store.TryLoad();
        Assert.NotNull(recovered);
        Assert.NotNull(recovered.Feed.GetRegion("lviv"));
        Assert.Null(recovered.Metadata.ETag);
    }

    [Fact]
    public async Task SettingsStore_SaveLoadAndCorruptRecovery_MaintainsInvariants()
    {
        var store = new SettingsStore(_paths);

        // Missing settings file -> normalized defaults.
        var defaults = store.Load();
        Assert.True(defaults.AutostartEnabled);
        Assert.False(defaults.FirstRunCompleted);
        Assert.Equal(15, defaults.OutageWarningMinutes);
        Assert.Equal(StatusHostMode.TrayIcon, defaults.HostMode);
        Assert.Single(defaults.Profiles);
        Assert.True(defaults.Profiles[0].IsPrimary);

        // Save custom multi-location settings and verify round-trip.
        var custom = new AppSettings
        {
            Profiles =
            [
                new LocationProfile { Label = "Home", RegionId = "lvivska-oblast", GroupId = "1.1", IsPrimary = true },
                new LocationProfile { Label = "Friend", RegionId = "ternopilska-oblast", GroupId = "2.2", IsPrimary = false }
            ],
            SecondaryCardsExpanded = false,
            FlyoutPinned = true,
            OutageWarningEnabled = true,
            OutageWarningMinutes = 30,
            ScheduleChangeAlertsEnabled = false,
            SoundAlertsEnabled = true,
            CustomSoundPath = @"C:\Sounds\alert.mp3",
            AutostartEnabled = false,
            FirstRunCompleted = true,
            HostMode = StatusHostMode.TaskbarWidget,
            WidgetHoverOpensFlyout = true
        };

        await store.SaveAsync(custom);
        var loaded = store.Load();

        Assert.Equal(2, loaded.Profiles.Count);
        Assert.Equal("Home", loaded.Profiles[0].Label);
        Assert.True(loaded.Profiles[0].IsPrimary);
        Assert.Equal("ternopilska-oblast", loaded.Profiles[1].RegionId);
        Assert.False(loaded.Profiles[1].IsPrimary);
        Assert.False(loaded.SecondaryCardsExpanded);
        Assert.True(loaded.FlyoutPinned);
        Assert.Equal(30, loaded.OutageWarningMinutes);
        Assert.False(loaded.ScheduleChangeAlertsEnabled);
        Assert.Equal(@"C:\Sounds\alert.mp3", loaded.CustomSoundPath);
        Assert.False(loaded.AutostartEnabled);
        Assert.True(loaded.FirstRunCompleted);
        Assert.Equal(StatusHostMode.TaskbarWidget, loaded.HostMode);
        Assert.True(loaded.WidgetHoverOpensFlyout);

        // Corrupt settings.json -> recovers cleanly to defaults.
        File.WriteAllText(_paths.SettingsFilePath, "not-json!!!");
        var recovered = store.Load();
        Assert.True(recovered.FirstRunCompleted);
        Assert.Single(recovered.Profiles);
        Assert.Equal(15, recovered.OutageWarningMinutes);

        // Settings with only null/invalid profiles -> treated as recovery, not first run.
        File.WriteAllText(_paths.SettingsFilePath, """{"profiles":[null],"autostartEnabled":false}""");
        var recoveredInvalidProfiles = store.Load(out bool recoveredFlag);
        Assert.True(recoveredFlag);
        Assert.True(recoveredInvalidProfiles.FirstRunCompleted);
        Assert.Single(recoveredInvalidProfiles.Profiles);
    }

    [Fact]
    public void AppSettings_Normalize_EnforcesSinglePrimaryAndValidOptions()
    {
        var duplicateId = Guid.NewGuid();
        var settings = new AppSettings
        {
            OutageWarningMinutes = 999, // Out of 1..120 range -> resets to default 15.
            HostMode = (StatusHostMode)999,
            CustomSoundPath = "   ",
            Profiles =
            [
                new LocationProfile { Id = duplicateId, RegionId = "  ", GroupId = "1.1", IsPrimary = true }, // Invalid -> dropped.
                new LocationProfile { Id = duplicateId, RegionId = "lvivska-oblast", GroupId = "1.1", IsPrimary = true },
                new LocationProfile { Id = duplicateId, RegionId = "ternopilska-oblast", GroupId = "2.2", IsPrimary = true }
            ]
        };

        settings.Normalize();

        Assert.Equal(15, settings.OutageWarningMinutes);
        Assert.Equal(StatusHostMode.TrayIcon, settings.HostMode);
        Assert.Null(settings.CustomSoundPath);
        Assert.Equal(2, settings.Profiles.Count);
        Assert.NotEqual(settings.Profiles[0].Id, settings.Profiles[1].Id);
        Assert.Equal(1, settings.Profiles.Count(p => p.IsPrimary));
        Assert.True(settings.Profiles[0].IsPrimary);
        Assert.False(settings.Profiles[1].IsPrimary);

        // Custom warning lead time within 1..120 is preserved cleanly.
        settings.OutageWarningMinutes = 45;
        settings.Normalize();
        Assert.Equal(45, settings.OutageWarningMinutes);
    }
}
