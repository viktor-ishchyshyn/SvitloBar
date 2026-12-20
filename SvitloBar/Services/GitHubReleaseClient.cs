using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace SvitloBar.Services;

internal sealed class ReleaseLimitException(DateTimeOffset retryAt) : Exception("GitHub API rate limit reached.")
{
    public DateTimeOffset RetryAt { get; } = retryAt;
}

internal enum UpdateKind { Setup, Portable }

internal sealed record ReleaseAsset(Version Version, UpdateKind Kind, long Size, string Sha256)
{
    public string FileName => $"SvitloBar-{Kind}-v{Version}.exe";
    public Uri DownloadUri => new($"{GitHubReleaseClient.ReleasesUrl}/download/v{Version}/{FileName}");
}

/// <summary>Only stable, versioned Windows assets from the upstream repository are eligible.</summary>
internal sealed class GitHubReleaseClient : IDisposable
{
    private const string Repository = "viktor-ishchyshyn/SvitloBar";
    internal const string ReleasesUrl = $"https://github.com/{Repository}/releases";
    private const string Latest = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const long MaxAssetSize = 256 * 1024 * 1024;
    private readonly HttpClient _client;

    public GitHubReleaseClient(HttpMessageHandler? handler = null)
    {
        _client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
            MaxResponseContentBufferSize = 1024 * 1024
        };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("SvitloBar/" + CurrentVersion);
    }

    public static Version CurrentVersion { get; } =
        Version.Parse(typeof(GitHubReleaseClient).Assembly.GetName().Version!.ToString(3));

    internal async Task<ReleaseAsset?> CheckAsync(Version current, UpdateKind kind, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        Version? latest = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, ReleasesUrl + "/latest");
            using var redirect = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                timeout.Token).ConfigureAwait(false);
            if (redirect.StatusCode is HttpStatusCode.Found or HttpStatusCode.MovedPermanently
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                const string prefix = ReleasesUrl + "/tag/";
                string? location = redirect.Headers.Location?.OriginalString;
                if (location is null || !location.StartsWith(prefix, StringComparison.Ordinal))
                    throw new InvalidDataException("Unexpected release redirect.");

                latest = ParseTag(location[prefix.Length..]);
                if (latest <= current) return null;

                // Pin the manifest to the observed tag, even if another release is published mid-check.
                var manifest = new Uri($"{ReleasesUrl}/download/v{latest}/SvitloBar-update-v{latest}.json");
                using var file = await OpenDownloadAsync(manifest, timeout.Token).ConfigureAwait(false);
                await file.Content.LoadIntoBufferAsync(64 * 1024, timeout.Token).ConfigureAwait(false);
                using var json = JsonDocument.Parse(await file.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
                var root = json.RootElement;
                if (root.GetProperty("tag_name").GetString() != $"v{latest}")
                    throw new InvalidDataException("Release manifest version mismatch.");

                return ReadAsset(root, latest, kind, fromApi: false);
            }
        }
        catch (HttpRequestException)
        {
            // Older releases lack a manifest. Use the REST metadata only if the public route fails.
        }

        using var response = await _client.GetAsync(Latest, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            if (retry?.Delta is { } delay) throw new ReleaseLimitException(DateTimeOffset.UtcNow + delay);
            if (retry?.Date is { } date) throw new ReleaseLimitException(date);
            if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values) &&
                response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) &&
                remaining.FirstOrDefault() == "0" && long.TryParse(values.FirstOrDefault(), out var seconds)
                && seconds is > 0 and <= 253402300799)
                throw new ReleaseLimitException(DateTimeOffset.FromUnixTimeSeconds(seconds));
        }
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
        var release = document.RootElement;
        var version = ParseTag(release.GetProperty("tag_name").GetString());
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()
            || (latest is not null && latest != version))
        {
            throw new InvalidDataException("Unexpected release tag or channel.");
        }

        return version <= current ? null : ReadAsset(release, version, kind, fromApi: true);
    }

    private static Version ParseTag(string? tag)
    {
        if (tag is not ['v', ..] || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision != -1 || tag != $"v{version}")
            throw new InvalidDataException("Invalid stable version.");
        return version;
    }

    private static ReleaseAsset ReadAsset(JsonElement release, Version version, UpdateKind kind, bool fromApi)
    {
        var asset = new ReleaseAsset(version, kind, 0, "");
        var entry = release.GetProperty("assets").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == asset.FileName);
        long size = entry.GetProperty("size").GetInt64();
        string? digest = entry.GetProperty("digest").GetString();
        if ((fromApi && (entry.GetProperty("state").GetString() != "uploaded" ||
            entry.GetProperty("browser_download_url").GetString() != asset.DownloadUri.AbsoluteUri)) ||
            size is <= 0 or > MaxAssetSize || digest is not { Length: 71 } ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || !digest[7..].All(char.IsAsciiHexDigit))
        {
            throw new InvalidDataException("Unverified release asset.");
        }

        return asset with { Size = size, Sha256 = digest[7..] };
    }

    private async Task<HttpResponseMessage> OpenDownloadAsync(Uri uri, CancellationToken token)
    {
        for (int hop = 0; hop < 4; hop++)
        {
            var response = await _client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK) return response;

            using (response)
            {
                if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.MovedPermanently
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) ||
                    response.Headers.Location is not { IsAbsoluteUri: true } next ||
                    next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    next.IdnHost is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                {
                    throw new HttpRequestException("Unexpected GitHub download response.");
                }
                uri = next;
            }
        }

        throw new HttpRequestException("Too many download redirects.");
    }

    public async Task<VerifiedUpdate> DownloadAsync(ReleaseAsset asset, string directory,
        IProgress<int> progress, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var token = timeout.Token;
        using var response = await OpenDownloadAsync(asset.DownloadUri, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is long length && length != asset.Size)
        {
            throw new InvalidDataException("Incorrect asset size.");
        }

        Directory.CreateDirectory(directory);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The staging directory must not be a link.");
        }
        string path = Path.Combine(directory, $"{Guid.NewGuid():N}-{asset.FileName}");
        bool created = false;
        FileStream? verified = null;
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                byte[] buffer = new byte[81920];
                long total = 0;
                int percent = -1;
                int count;
                while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    total += count;
                    if (total > asset.Size) throw new InvalidDataException("Oversized download.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                    int next = (int)(100 * total / asset.Size);
                    if (next != percent) progress.Report(percent = next);
                }
                if (total != asset.Size) throw new InvalidDataException("Incomplete download.");
            }

            // Preserve Windows' Internet-zone checks when the user launches this download.
            await File.WriteAllTextAsync(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", token)
                .ConfigureAwait(false);
            verified = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            var sha256 = await SHA256.HashDataAsync(verified, token).ConfigureAwait(false);
            if (!Convert.ToHexString(sha256).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Release digest mismatch.");
            }

            return new VerifiedUpdate(asset, verified);
        }
        catch
        {
            verified?.Dispose();
            if (created) VerifiedUpdate.TryDelete(path);
            throw;
        }
    }

    public void Dispose() => _client.Dispose();
}
