using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using SvitloBar.Core.Models;
using SvitloBar.Services;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.Tests.Services;

public sealed class GitHubReleaseTests : IDisposable
{
    private static readonly Version Installed = new(1, 2, 0);
    private static readonly byte[] Content = [1, 2, 3, 4];
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content));
    private readonly string _directory = Directory.CreateTempSubdirectory("SvitloBarUpdates-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string Release(string tag = "v1.10.0", bool draft = false, bool preview = false,
        string? url = null, string? digest = null, long size = 4)
    {
        return JsonSerializer.Serialize(new
        {
            tag_name = tag, draft, prerelease = preview,
            assets = new[] { "Setup", "Portable" }.Select(kind => new
            {
                state = "uploaded",
                name = $"SvitloBar-{kind}-{tag}.exe",
                size,
                digest = digest ?? "sha256:" + Hash,
                browser_download_url = url ??
                    $"https://github.com/viktor-ishchyshyn/SvitloBar/releases/download/{tag}/SvitloBar-{kind}-{tag}.exe"
            })
        });
    }

    private static GitHubReleaseClient Client(string json) => new(new Handler(req =>
    {
        Assert.Equal("https://api.github.com/repos/viktor-ishchyshyn/SvitloBar/releases/latest", req.RequestUri!.AbsoluteUri);
        Assert.NotEmpty(req.Headers.UserAgent);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
    }));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Latest_PicksCorrectPackageAndComparesNumericVersions(bool portable)
    {
        var kind = portable ? UpdateKind.Portable : UpdateKind.Setup;
        using var client = Client(Release());
        var asset = await client.CheckAsync(Installed, kind, default);
        Assert.NotNull(asset);
        Assert.Equal($"SvitloBar-{kind}-v1.10.0.exe", asset.FileName);
        Assert.Equal(Hash, asset.Sha256);
        Assert.Null(await client.CheckAsync(asset.Version, kind, default));
        Assert.Null(await client.CheckAsync(new Version(2, 0, 0), kind, default));
    }

    [Fact]
    public async Task Latest_RejectsInvalidChannelsAssetsAndDownloadLocations()
    {
        foreach (var json in new[]
        {
            Release(draft: true), Release(preview: true), Release("v2.0.0-beta"), Release("v2.0.0.1"),
            Release("v02.0.0"), Release("v2.0"), Release(url: "https://github.com/other/download.exe"),
            Release(digest: "sha256:" + new string('x', 64)), Release(size: 0), Release(size: long.MaxValue)
        })
        {
            using var client = Client(json);
            await Assert.ThrowsAsync<InvalidDataException>(() => client.CheckAsync(Installed, UpdateKind.Setup, default));
        }
    }

    [Fact]
    public async Task Download_RequiresVerifiedContentsAndDeletesUnconfirmedFile()
    {
        var asset = new ReleaseAsset(new Version(2, 0, 0), UpdateKind.Setup, 4, Hash);
        using var client = new GitHubReleaseClient(new Handler(request =>
        {
            if (request.RequestUri == asset.DownloadUri)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://release-assets.githubusercontent.com/asset");
                return redirect;
            }

            Assert.Equal("release-assets.githubusercontent.com", request.RequestUri!.Host);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) };
        }));
        using (await client.DownloadAsync(asset, _directory, new Progress<int>(), default))
        {
            var path = Assert.Single(Directory.GetFiles(_directory));
            Assert.Equal(Content, File.ReadAllBytes(path));
            Assert.Contains("ZoneId=3", File.ReadAllText(path + ":Zone.Identifier"));
            Assert.Throws<IOException>(() => File.WriteAllBytes(path, [0]));
        }
        Assert.Empty(Directory.GetFiles(_directory));
        foreach (var bad in new[] { asset with { Sha256 = new string('0', 64) }, asset with { Size = 5 }, asset with { Size = 3 } })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                client.DownloadAsync(bad, _directory, new Progress<int>(), default));
            Assert.Empty(Directory.GetFiles(_directory));
        }
    }

    [Theory]
    [InlineData("http://release-assets.githubusercontent.com/asset")]
    [InlineData("https://objects.githubusercontent.com.example.org/asset")]
    [InlineData("https://example.org/asset")]
    public async Task Download_RejectsUnexpectedRedirectBeforeFollowingIt(string location)
    {
        int requests = 0;
        using var client = new GitHubReleaseClient(new Handler(_ =>
        {
            requests++;
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri(location);
            return redirect;
        }));
        var asset = new ReleaseAsset(new Version(2, 0, 0), UpdateKind.Portable, 4, Hash);
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.DownloadAsync(asset, _directory, new Progress<int>(), default));
        Assert.Equal(1, requests);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void StagingCleanup_RemovesOnlyGeneratedDownloadsForThisChannel()
    {
        var prefix = Guid.NewGuid().ToString("N");
        var stale = Path.Combine(_directory, $"{prefix}-SvitloBar-Setup-v1.0.0.exe");
        File.WriteAllText(stale, "old");
        string[] keep = ["SvitloBar.exe.previous", "SvitloBar-Setup-v1.0.0.exe",
            $"{prefix}-SvitloBar-Portable-v1.0.0.exe", $"{prefix}-SvitloBar-Setup-vunknown.exe"];
        foreach (var name in keep) File.WriteAllText(Path.Combine(_directory, name), "keep");
        VerifiedUpdate.CleanStagingDirectory(_directory, UpdateKind.Setup);
        Assert.False(File.Exists(stale));
        foreach (var name in keep) Assert.True(File.Exists(Path.Combine(_directory, name)));
    }

    [Fact]
    public async Task Cancellation_RemovesPartiallyWrittenFile()
    {
        using var cancellation = new CancellationTokenSource();
        using var client = new GitHubReleaseClient(new Handler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) }));
        var asset = new ReleaseAsset(new Version(2, 0, 0), UpdateKind.Setup, 4, Hash);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.DownloadAsync(asset, _directory, new CancelOnProgress(cancellation), cancellation.Token));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    private sealed class CancelOnProgress(CancellationTokenSource cancellation) : IProgress<int>
    {
        public void Report(int value) => cancellation.Cancel();
    }

    [Fact]
    public void Portable_UsesExistingNameAndRestoresOldFileIfLauncherIsBlocked()
    {
        string target = Path.Combine(_directory, "My Portable App.exe");
        string download = Path.Combine(_directory, "verified.exe");
        File.WriteAllText(target, "old");
        File.WriteAllText(download, "new");
        Assert.Throws<InvalidOperationException>(() =>
            VerifiedUpdate.ReplacePortable(target, download, _ => throw new InvalidOperationException()));
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Equal("new", File.ReadAllText(download));
        VerifiedUpdate.ReplacePortable(target, download, path => Assert.Equal(target, path));
        Assert.Equal("new", File.ReadAllText(target));
        Assert.Equal("old", File.ReadAllText(target + ".previous"));
    }

    [Fact]
    public void AutomaticChecks_UseSavedPreferenceAndDoNotRegisterTheShortcut()
    {
        var settings = AppSettings.CreateDefault();
        Assert.True(settings.AutomaticUpdateChecks);
        var vm = new SettingsViewModel(settings, null, value => settings = value);
        vm.AutomaticUpdateChecks = false;
        Assert.True(vm.HasUnsavedChanges);
        Assert.True(vm.Save());
        Assert.False(settings.AutomaticUpdateChecks);
        Assert.False(settings.Shortcut.Enabled);
        Assert.False(vm.HasUnsavedChanges);
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
