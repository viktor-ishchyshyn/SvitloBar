using System.Diagnostics;
using System.Windows.Threading;
using SvitloBar.Resources;
using SvitloBar.Services;

namespace SvitloBar.UI.ViewModels;

/// <summary>Shares automatic and manual release checks between the flyout and Settings.</summary>
public sealed class UpdateViewModel : ObservableObject, IDisposable
{
    private readonly GitHubReleaseClient _client;
    private readonly Func<VerifiedUpdate, Version, bool> _confirmRestart;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.ApplicationIdle);
    private CancellationTokenSource? _operation;
    private ReleaseAsset? _available;
    private string _status = "UpdateIdle";
    private DateTimeOffset? _retryAt;
    private int _percent;
    private bool _disposed;

    public string VersionText => $"SvitloBar {GitHubReleaseClient.CurrentVersion}";
    public bool HasUpdate => _available is not null;
    public bool IsDownloading => _status == "UpdateDownloading";
    public string AvailableText => _available is { } asset
        ? UiStrings.Format("UpdateAvailable", asset.Version) : string.Empty;
    public string StatusText => _status switch
    {
        "UpdateAvailable" => AvailableText,
        "UpdateQuota" => UiStrings.Format(_status, _retryAt!.Value.ToLocalTime().ToString("HH:mm:ss")),
        "UpdateDownloading" => UiStrings.Format(_status, _percent),
        _ => UiStrings.Get(_status)
    };

    // A development build must never overwrite its apphost or the dotnet executable.
    public bool CanInstall
    {
        get
        {
#if SVITLOBAR_PACKAGE
            return HasUpdate && !IsDownloading;
#else
            return false;
#endif
        }
    }

    public AsyncRelayCommand CheckCommand { get; }
    public AsyncRelayCommand InstallCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ReleasesCommand { get; }

    internal UpdateViewModel(GitHubReleaseClient client, Func<VerifiedUpdate, Version, bool> confirmRestart)
    {
        _client = client;
        _confirmRestart = confirmRestart;
        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !_disposed && _operation is null);
        InstallCommand = new AsyncRelayCommand(InstallAsync, () => !_disposed && _operation is null && CanInstall);
        CancelCommand = new RelayCommand(CancelDownload);
        ReleasesCommand = new RelayCommand(OpenReleases);
        _timer.Tick += OnTimer;
        UiStrings.LanguageChanged += OnLanguageChanged;
    }

    internal void SetAutomaticChecks(bool enabled)
    {
        if (!enabled)
        {
            _timer.Stop();
        }
        else if (!_disposed && !_timer.IsEnabled)
        {
            _timer.Interval = _retryAt.HasValue ? RetryDelay() : TimeSpan.FromMinutes(1);
            _timer.Start();
        }
    }

    private void OnTimer(object? sender, EventArgs e)
    {
        _timer.Interval = TimeSpan.FromDays(1);
        if (CheckCommand.CanExecute(null)) CheckCommand.Execute(null);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AvailableText));
    }

    private void SetStatus(string key)
    {
        _status = key;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AvailableText));
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsDownloading));
        CheckCommand.RaiseCanExecuteChanged();
        InstallCommand.RaiseCanExecuteChanged();
    }

    private TimeSpan RetryDelay()
    {
        var delay = _retryAt.GetValueOrDefault() - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        return TimeSpan.FromSeconds(Math.Clamp(delay.TotalSeconds, 10, 86400));
    }

    private async Task CheckAsync()
    {
        using var operation = _operation = new CancellationTokenSource();
        _available = null;
        _retryAt = null;
        SetStatus("UpdateChecking");
        try
        {
            var kind = VerifiedUpdate.DetectKind();
            await Task.Run(() => VerifiedUpdate.CleanStagingDirectory(VerifiedUpdate.StagingDirectory(kind), kind),
                operation.Token);
            _available = await _client.CheckAsync(GitHubReleaseClient.CurrentVersion, kind, operation.Token);
            _status = HasUpdate ? "UpdateAvailable" : "UpdateCurrent";
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Release check failed: {0}", ex.Message);
            _status = ex switch
            {
                ReleaseLimitException limit => SetRetryTime(limit.RetryAt),
                OperationCanceledException => "UpdateTimeout",
                System.Net.Http.HttpRequestException { StatusCode: null } => "UpdateOffline",
                System.Net.Http.HttpRequestException => "UpdateHttpError",
                System.IO.InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException
                    or InvalidOperationException or FormatException => "UpdateInvalidMetadata",
                _ => "UpdateCheckFailed"
            };
        }
        finally
        {
            _operation = null;
            if (!_disposed)
            {
                if (_timer.IsEnabled)
                {
                    _timer.Interval = _status switch
                    {
                        "UpdateCurrent" or "UpdateAvailable" => TimeSpan.FromDays(1),
                        "UpdateQuota" => RetryDelay(),
                        _ => TimeSpan.FromMinutes(15)
                    };
                }
                SetStatus(_status);
            }
        }
    }

    private string SetRetryTime(DateTimeOffset time)
    {
        _retryAt = time;
        return "UpdateQuota";
    }

    private async Task InstallAsync()
    {
        if (_available is not { } asset) return;

        using var operation = _operation = new CancellationTokenSource();
        _percent = 0;
        SetStatus("UpdateDownloading");
        var progress = new Progress<int>(percent =>
        {
            if (_operation != operation || _disposed) return;
            _percent = percent;
            OnPropertyChanged(nameof(StatusText));
        });

        VerifiedUpdate? package = null;
        try
        {
            package = await _client.DownloadAsync(asset, VerifiedUpdate.StagingDirectory(asset.Kind),
                progress, operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            if (_confirmRestart(package, asset.Version))
            {
                // App.OnExit launches the installer after releasing the single-instance mutex.
                package = null;
            }
            _status = "UpdateAvailable";
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            _status = "UpdateAvailable";
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Update download failed: {0}", ex.Message);
            _status = "UpdateDownloadFailed";
        }
        finally
        {
            package?.Dispose();
            _operation = null;
            if (!_disposed) SetStatus(_status);
        }
    }

    internal void CancelDownload()
    {
        if (IsDownloading) _operation?.Cancel();
    }

    private void OpenReleases()
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(GitHubReleaseClient.ReleasesUrl)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Unable to open GitHub: {0}", ex.Message);
            if (_operation is null) SetStatus("UpdateBrowserFailed");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimer;
        UiStrings.LanguageChanged -= OnLanguageChanged;
        _operation?.Cancel();
        _client.Dispose();
    }
}
