using SvitloBar.Core.Models;

namespace SvitloBar.Core.Storage;

/// <summary>
/// Represents a valid cached feed loaded from local disk storage.
/// </summary>
/// <param name="Feed">Parsed <see cref="ScheduleFeed"/> domain model.</param>
/// <param name="RawJson">Original raw JSON payload stored on disk.</param>
/// <param name="Metadata">Cache timestamp and HTTP validation metadata.</param>
public sealed record CachedFeedResult(
    ScheduleFeed Feed,
    string RawJson,
    FeedCacheMetadata Metadata);
