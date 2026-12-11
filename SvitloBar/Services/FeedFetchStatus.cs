namespace SvitloBar.Services;

/// <summary>
/// Outcome of an HTTP fetch attempt against the upstream schedule feed.
/// </summary>
public enum FeedFetchStatus
{
    /// <summary>
    /// Fresh JSON content was retrieved (HTTP 200).
    /// </summary>
    Updated = 0,

    /// <summary>
    /// Server confirmed the cached ETag is still current (HTTP 304 Not Modified).
    /// </summary>
    NotModified = 1,

    /// <summary>
    /// Request failed due to network error, timeout, or non-success HTTP status.
    /// </summary>
    Failed = 2
}
