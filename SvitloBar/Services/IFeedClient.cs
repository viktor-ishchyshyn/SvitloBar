namespace SvitloBar.Services;

/// <summary>
/// Fetches the upstream power outage JSON feed with conditional ETag support.
/// </summary>
public interface IFeedClient
{
    /// <summary>
    /// Requests the latest feed payload, sending <c>If-None-Match</c> when <paramref name="currentETag"/> is provided.
    /// </summary>
    /// <param name="currentETag">Previously cached HTTP ETag, if any.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured <see cref="FeedFetchResult"/> describing the response.</returns>
    Task<FeedFetchResult> FetchAsync(string? currentETag = null, CancellationToken cancellationToken = default);
}
