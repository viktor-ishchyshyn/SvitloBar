using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SvitloBar.Core.Models;
using SvitloBar.Core.Parsing;

namespace SvitloBar.Core.Storage;

/// <summary>
/// Atomically persists and loads the latest valid upstream JSON schedule feed for offline resilience.
/// </summary>
public sealed class FeedCacheStore
{
    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly AppDataPaths _paths;
    private readonly ScheduleFeedParser _parser;

    /// <summary>
    /// Initializes a new <see cref="FeedCacheStore"/>.
    /// </summary>
    /// <param name="paths">Storage path configuration.</param>
    /// <param name="parser">Feed parser used to validate payloads before persisting and when loading.</param>
    public FeedCacheStore(AppDataPaths paths, ScheduleFeedParser? parser = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _parser = parser ?? new ScheduleFeedParser();
    }

    internal static string ComputeHash(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    internal ScheduleFeed Validate(string rawJson, DateTimeOffset fetchedAtUtc)
    {
        var feed = _parser.Parse(rawJson, fetchedAtUtc);
        static bool HasData(DaySchedule? day) => day?.Slots.Any(slot => slot.State != SlotState.Unknown) == true;

        if (feed.DateToday == DateOnly.MaxValue || feed.DateTomorrow == DateOnly.MaxValue ||
            feed.DateTomorrow != feed.DateToday.AddDays(1) ||
            !feed.Regions.Values.Any(region => region.IsEmergency ||
                region.Groups.Values.Any(group => HasData(group.Today) || HasData(group.Tomorrow))))
        {
            throw new FormatException("Feed has inconsistent dates or no usable regional schedules.");
        }

        return feed;
    }

    /// <summary>
    /// Validates and atomically saves a raw JSON feed payload and its metadata to disk.
    /// Existing cached data is preserved untouched if <paramref name="rawJson"/> is invalid.
    /// </summary>
    /// <param name="rawJson">Raw JSON payload.</param>
    /// <param name="fetchedAtUtc">UTC timestamp when the feed was fetched.</param>
    /// <param name="eTag">Optional HTTP ETag header.</param>
    /// <returns>The validated <see cref="ScheduleFeed"/>.</returns>
    /// <exception cref="FormatException">Thrown when <paramref name="rawJson"/> fails parsing.</exception>
    public ScheduleFeed Save(string rawJson, DateTimeOffset fetchedAtUtc, string? eTag = null)
    {
        var parsed = Validate(rawJson, fetchedAtUtc);
        var metadata = new FeedCacheMetadata(fetchedAtUtc, eTag, ComputeHash(rawJson));
        string metadataJson = JsonSerializer.Serialize(metadata, MetadataJsonOptions);

        AtomicFileWriter.WriteText(_paths.FeedCacheFilePath, rawJson);
        AtomicFileWriter.WriteText(_paths.FeedMetadataFilePath, metadataJson);

        return parsed;
    }

    /// <summary>
    /// Asynchronously validates and atomically saves a raw JSON feed payload and its metadata to disk.
    /// </summary>
    /// <param name="rawJson">Raw JSON payload.</param>
    /// <param name="fetchedAtUtc">UTC timestamp when the feed was fetched.</param>
    /// <param name="eTag">Optional HTTP ETag header.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The validated <see cref="ScheduleFeed"/>.</returns>
    /// <exception cref="FormatException">Thrown when <paramref name="rawJson"/> fails parsing.</exception>
    public async Task<ScheduleFeed> SaveAsync(
        string rawJson,
        DateTimeOffset fetchedAtUtc,
        string? eTag = null,
        CancellationToken cancellationToken = default)
    {
        var parsed = Validate(rawJson, fetchedAtUtc);
        var metadata = new FeedCacheMetadata(fetchedAtUtc, eTag, ComputeHash(rawJson));
        await PersistValidatedAsync(rawJson, metadata, cancellationToken).ConfigureAwait(false);
        return parsed;
    }

    internal async Task PersistValidatedAsync(string rawJson, FeedCacheMetadata metadata, CancellationToken cancellationToken)
    {
        string metadataJson = JsonSerializer.Serialize(metadata, MetadataJsonOptions);

        await AtomicFileWriter.WriteTextAsync(_paths.FeedCacheFilePath, rawJson, cancellationToken)
            .ConfigureAwait(false);
        await AtomicFileWriter.WriteTextAsync(_paths.FeedMetadataFilePath, metadataJson, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Updates only the cache metadata (e.g. after receiving HTTP 304 Not Modified).
    /// </summary>
    /// <param name="metadata">Updated metadata record.</param>
    public void SaveMetadata(FeedCacheMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        string metadataJson = JsonSerializer.Serialize(metadata, MetadataJsonOptions);
        AtomicFileWriter.WriteText(_paths.FeedMetadataFilePath, metadataJson);
    }

    /// <summary>
    /// Attempts to load and parse the cached feed from disk, returning <c>null</c> if missing or corrupted.
    /// </summary>
    /// <returns>A <see cref="CachedFeedResult"/> when valid cache exists; otherwise <c>null</c>.</returns>
    public CachedFeedResult? TryLoad()
    {
        if (!File.Exists(_paths.FeedCacheFilePath))
        {
            return null;
        }

        try
        {
            string rawJson = File.ReadAllText(_paths.FeedCacheFilePath, Encoding.UTF8);
            string hash = ComputeHash(rawJson);
            var metadata = TryLoadMetadata();
            if (metadata?.ContentHash != hash)
            {
                // Legacy metadata or an interrupted two-file update: revalidate without an ETag.
                metadata = new FeedCacheMetadata(File.GetLastWriteTimeUtc(_paths.FeedCacheFilePath), null, hash);
            }

            var feed = Validate(rawJson, metadata.FetchedAtUtc);
            return new CachedFeedResult(feed, rawJson, metadata);
        }
        catch (Exception ex) when (ex is IOException or FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private FeedCacheMetadata? TryLoadMetadata()
    {
        if (!File.Exists(_paths.FeedMetadataFilePath))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(_paths.FeedMetadataFilePath, Encoding.UTF8);
            var metadata = JsonSerializer.Deserialize<FeedCacheMetadata>(json, MetadataJsonOptions);
            return metadata is not null && metadata.FetchedAtUtc != default ? metadata : null;
        }
        catch
        {
            return null;
        }
    }
}
