namespace SvitloBar.Core.Storage;

/// <summary>
/// Metadata persisted alongside <c>last-feed.json</c> for offline freshness display and conditional HTTP requests.
/// </summary>
/// <param name="FetchedAtUtc">UTC timestamp when the cached feed was last fetched or confirmed unmodified.</param>
/// <param name="ETag">Optional HTTP ETag header returned by the upstream server.</param>
/// <param name="ContentHash">SHA-256 of the UTF-8 feed. Unverified validators are discarded.</param>
public sealed record FeedCacheMetadata(DateTimeOffset FetchedAtUtc, string? ETag = null, string? ContentHash = null);
