using System.Net;
using System.Net.Http;
using SvitloBar.Core.Scheduling;

namespace SvitloBar.Services;

/// <summary>
/// HTTP client wrapper for downloading <c>last-message.json</c> with <c>ETag</c> / <c>If-None-Match</c>
/// conditional requests and bounded timeouts.
/// </summary>
public sealed class FeedClient : IFeedClient
{
    /// <summary>
    /// Primary upstream JSON feed URL specified in <c>SPEC.md</c>.
    /// </summary>
    public static readonly Uri DefaultFeedUri =
        new("https://raw.githubusercontent.com/chaichuk/UA-power-outages-monitor/main/artifacts/last-message.json");

    /// <summary>
    /// Default per-request HTTP timeout.
    /// </summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly Uri _feedUri;
    private readonly IClock _clock;
    private readonly TimeSpan _requestTimeout;

    /// <summary>
    /// Initializes a new <see cref="FeedClient"/>.
    /// </summary>
    /// <param name="httpClient">Shared <see cref="HttpClient"/> instance.</param>
    /// <param name="feedUri">Optional custom feed URI (defaults to <see cref="DefaultFeedUri"/>).</param>
    /// <param name="clock">Optional clock for deterministic timestamps.</param>
    /// <param name="requestTimeout">Optional per-request timeout (defaults to 15 seconds).</param>
    public FeedClient(
        HttpClient httpClient,
        Uri? feedUri = null,
        IClock? clock = null,
        TimeSpan? requestTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);

        _httpClient = httpClient;
        _feedUri = feedUri ?? DefaultFeedUri;
        _clock = clock ?? SystemClock.Instance;
        _requestTimeout = requestTimeout ?? DefaultRequestTimeout;
    }

    /// <inheritdoc />
    public async Task<FeedFetchResult> FetchAsync(
        string? currentETag = null,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _feedUri);
        request.Headers.TryAddWithoutValidation("User-Agent", "SvitloBar/1.0");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        if (!string.IsNullOrWhiteSpace(currentETag))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", currentETag.Trim());
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_requestTimeout);

        try
        {
            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            DateTimeOffset checkedAtUtc = _clock.UtcNow;
            string? responseETag = response.Headers.ETag?.ToString();

            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                return FeedFetchResult.NotModified(responseETag ?? currentETag, checkedAtUtc);
            }

            if (!response.IsSuccessStatusCode)
            {
                return FeedFetchResult.Failed(
                    checkedAtUtc,
                    $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim());
            }

            string rawJson = await response.Content
                .ReadAsStringAsync(timeoutCts.Token)
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return FeedFetchResult.Failed(checkedAtUtc, "Upstream feed returned an empty body.");
            }

            return FeedFetchResult.Updated(rawJson, responseETag, checkedAtUtc);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return FeedFetchResult.Failed(_clock.UtcNow, "Feed request timed out.");
        }
        catch (HttpRequestException ex)
        {
            return FeedFetchResult.Failed(_clock.UtcNow, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return FeedFetchResult.Failed(_clock.UtcNow, ex.Message);
        }
    }
}
