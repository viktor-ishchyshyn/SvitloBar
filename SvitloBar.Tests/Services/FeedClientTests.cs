using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using SvitloBar.Services;
using SvitloBar.Tests.TestHelpers;

namespace SvitloBar.Tests.Services;

public sealed class FeedClientTests
{
    private static readonly DateTimeOffset FixedUtc = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FetchAsync_Http200WithETag_ReturnsUpdatedAndSendsUserAgent()
    {
        HttpRequestMessage? capturedRequest = null;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedRequest = req;
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"date_today":"2026-12-11","regions":[]}""", Encoding.UTF8, "application/json")
            };
            response.Headers.ETag = new EntityTagHeaderValue("\"abc123\"");
            return Task.FromResult(response);
        });

        using var httpClient = new HttpClient(handler);
        var client = new FeedClient(httpClient, clock: new FakeClock(FixedUtc));

        var result = await client.FetchAsync();

        Assert.Equal(FeedFetchStatus.Updated, result.Status);
        Assert.Equal("\"abc123\"", result.ETag);
        Assert.Equal(FixedUtc, result.CheckedAtUtc);
        Assert.Contains("date_today", result.RawJson);
        Assert.Null(result.ErrorMessage);
        Assert.NotNull(capturedRequest);
        Assert.Contains("SvitloBar/1.0", capturedRequest.Headers.UserAgent.ToString());
        Assert.Empty(capturedRequest.Headers.IfNoneMatch);
    }

    [Fact]
    public async Task FetchAsync_WithWeakETagAndHttp304_SendsIfNoneMatchAndReturnsNotModified()
    {
        string? capturedIfNoneMatch = null;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            capturedIfNoneMatch = req.Headers.TryGetValues("If-None-Match", out var vals)
                ? string.Join(",", vals)
                : null;

            var response = new HttpResponseMessage(HttpStatusCode.NotModified);
            response.Headers.ETag = new EntityTagHeaderValue("\"weak-etag\"", isWeak: true);
            return Task.FromResult(response);
        });

        using var httpClient = new HttpClient(handler);
        var client = new FeedClient(httpClient, clock: new FakeClock(FixedUtc));

        var result = await client.FetchAsync("W/\"weak-etag\"");

        Assert.Equal("W/\"weak-etag\"", capturedIfNoneMatch);
        Assert.Equal(FeedFetchStatus.NotModified, result.Status);
        Assert.Null(result.RawJson);
        Assert.Equal("W/\"weak-etag\"", result.ETag);
        Assert.Equal(FixedUtc, result.CheckedAtUtc);
    }

    [Fact]
    public async Task FetchAsync_Http500OrNetworkErrorOrEmptyBody_ReturnsFailed()
    {
        using var serverErrorHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var http1 = new HttpClient(serverErrorHandler);
        var client1 = new FeedClient(http1, clock: new FakeClock(FixedUtc));

        var res500 = await client1.FetchAsync();
        Assert.Equal(FeedFetchStatus.Failed, res500.Status);
        Assert.Contains("500", res500.ErrorMessage);

        using var networkErrorHandler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("No internet connection"));
        using var http2 = new HttpClient(networkErrorHandler);
        var client2 = new FeedClient(http2, clock: new FakeClock(FixedUtc));

        var resNet = await client2.FetchAsync();
        Assert.Equal(FeedFetchStatus.Failed, resNet.Status);
        Assert.Contains("No internet connection", resNet.ErrorMessage);

        using var emptyHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("   ", Encoding.UTF8, "application/json")
            }));
        using var http3 = new HttpClient(emptyHandler);
        var client3 = new FeedClient(http3, clock: new FakeClock(FixedUtc));

        var resEmpty = await client3.FetchAsync();
        Assert.Equal(FeedFetchStatus.Failed, resEmpty.Status);

        using var unexpectedErrorHandler = new StubHttpMessageHandler((_, _) =>
            throw new System.IO.IOException("Socket closed unexpectedly"));
        using var http4 = new HttpClient(unexpectedErrorHandler);
        var client4 = new FeedClient(http4, clock: new FakeClock(FixedUtc));

        var resUnexpected = await client4.FetchAsync();
        Assert.Equal(FeedFetchStatus.Failed, resUnexpected.Status);
        Assert.Contains("Socket closed unexpectedly", resUnexpected.ErrorMessage);
    }

    [Fact]
    public async Task FetchAsync_RequestTimeoutReturnsFailed_CallerCancellationThrows()
    {
        using var slowHandler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(slowHandler);
        var client = new FeedClient(
            httpClient,
            clock: new FakeClock(FixedUtc),
            requestTimeout: TimeSpan.FromMilliseconds(50));

        var timedOut = await client.FetchAsync();
        Assert.Equal(FeedFetchStatus.Failed, timedOut.Status);
        Assert.Contains("timed out", timedOut.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        using var callerCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        var longTimeoutClient = new FeedClient(
            httpClient,
            clock: new FakeClock(FixedUtc),
            requestTimeout: TimeSpan.FromSeconds(10));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => longTimeoutClient.FetchAsync(cancellationToken: callerCts.Token));
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handler(request, cancellationToken);
    }
}
