namespace SvitloBar.Services;

/// <summary>
/// Structured result returned by <see cref="IFeedClient.FetchAsync"/>.
/// </summary>
/// <param name="Status">Fetch outcome category.</param>
/// <param name="RawJson">Raw JSON payload when <paramref name="Status"/> is <see cref="FeedFetchStatus.Updated"/>.</param>
/// <param name="ETag">ETag header value returned by the server (or retained on 304).</param>
/// <param name="CheckedAtUtc">UTC timestamp when the request completed.</param>
/// <param name="ErrorMessage">Diagnostic error description when <paramref name="Status"/> is <see cref="FeedFetchStatus.Failed"/>.</param>
public sealed record FeedFetchResult(
    FeedFetchStatus Status,
    string? RawJson,
    string? ETag,
    DateTimeOffset CheckedAtUtc,
    string? ErrorMessage)
{
    /// <summary>Creates a successful updated feed result.</summary>
    public static FeedFetchResult Updated(string rawJson, string? eTag, DateTimeOffset checkedAtUtc) =>
        new(FeedFetchStatus.Updated, rawJson, eTag, checkedAtUtc, ErrorMessage: null);

    /// <summary>Creates a 304 Not Modified result.</summary>
    public static FeedFetchResult NotModified(string? eTag, DateTimeOffset checkedAtUtc) =>
        new(FeedFetchStatus.NotModified, RawJson: null, eTag, checkedAtUtc, ErrorMessage: null);

    /// <summary>Creates a failed fetch result.</summary>
    public static FeedFetchResult Failed(DateTimeOffset checkedAtUtc, string errorMessage) =>
        new(FeedFetchStatus.Failed, RawJson: null, ETag: null, checkedAtUtc, errorMessage);
}
