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

        // Valid feed with missing/corrupted metadata still loads via file timestamp fallback.
        var validJson = TestFeedBuilder.BuildFeedJson(new DateOnly(2026, 12, 11), new DateOnly(2026, 12, 12));
        File.WriteAllText(_paths.FeedCacheFilePath, validJson);
        File.WriteAllText(_paths.FeedMetadataFilePath, "{corrupted-meta");

        var loaded = store.TryLoad();
        Assert.NotNull(loaded);
        Assert.Null(loaded.Metadata.ETag);
        Assert.NotEqual(default, loaded.Metadata.FetchedAtUtc);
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
        Assert.Single(recovered.Profiles);
        Assert.Equal(15, recovered.OutageWarningMinutes);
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
