using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Media;
using SvitloBar.Core.Storage;

namespace SvitloBar.Services;

/// <summary>
/// Plays notification sounds using <see cref="SoundPlayer"/> for <c>.wav</c> files (including the embedded
/// default chime extracted for Single-File Publish compatibility) and WPF <see cref="MediaPlayer"/> for <c>.mp3</c> files.
/// </summary>
public sealed class SoundService : ISoundService
{
    private static readonly Uri EmbeddedDefaultChimeUri =
        new("pack://application:,,,/Resources/Sounds/default-alert.wav", UriKind.Absolute);

    private readonly AppDataPaths _paths;
    private readonly Action<Action> _uiDispatcher;
    private readonly object _syncRoot = new();

    private SoundPlayer? _soundPlayer;
    private MediaPlayer? _mediaPlayer;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="SoundService"/>.
    /// </summary>
    /// <param name="paths">Application data paths used to cache the extracted default <c>.wav</c> chime.</param>
    /// <param name="uiDispatcher">Optional UI thread dispatcher used for WPF <see cref="MediaPlayer"/> playback.</param>
    public SoundService(AppDataPaths paths, Action<Action>? uiDispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
        _uiDispatcher = uiDispatcher ?? (static action => action());
    }

    /// <summary>
    /// Determines whether <paramref name="path"/> points to an existing supported audio file (<c>.wav</c> or <c>.mp3</c>).
    /// </summary>
    public static bool IsSupportedSoundFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        string extension = Path.GetExtension(trimmed);
        if (!extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return File.Exists(trimmed);
    }

    /// <inheritdoc />
    public void PlayAlert(string? customSoundPath = null)
    {
        if (_disposed)
        {
            return;
        }

        string? targetPath = ResolveEffectiveSoundPath(customSoundPath);
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            TryPlaySystemBeepFallback();
            return;
        }

        string extension = Path.GetExtension(targetPath);
        if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryPlayWav(targetPath))
            {
                string? defaultWav = EnsureDefaultChimeExtracted();
                if (!string.IsNullOrWhiteSpace(defaultWav) &&
                    !string.Equals(defaultWav, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    _ = TryPlayWav(defaultWav);
                }
            }
        }
        else if (extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase))
        {
            PlayWithMediaPlayer(targetPath);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        lock (_syncRoot)
        {
            _soundPlayer?.Dispose();
            _soundPlayer = null;
        }

        try
        {
            _uiDispatcher(() =>
            {
                if (_mediaPlayer is not null)
                {
                    _mediaPlayer.MediaFailed -= OnMediaPlayerFailed;
                    _mediaPlayer.Stop();
                    _mediaPlayer.Close();
                    _mediaPlayer = null;
                }
            });
        }
        catch
        {
            // Ignore shutdown disposal errors if UI dispatcher has already stopped.
        }
    }

    private string? ResolveEffectiveSoundPath(string? customSoundPath)
    {
        if (IsSupportedSoundFile(customSoundPath))
        {
            return customSoundPath!.Trim();
        }

        return EnsureDefaultChimeExtracted();
    }

    private string? EnsureDefaultChimeExtracted()
    {
        try
        {
            string targetFile = _paths.DefaultAlertSoundFilePath;
            if (File.Exists(targetFile) && new FileInfo(targetFile).Length > 44)
            {
                return targetFile;
            }

            if (Application.Current is null)
            {
                return null;
            }

            var resourceInfo = Application.GetResourceStream(EmbeddedDefaultChimeUri);
            if (resourceInfo?.Stream is null)
            {
                return null;
            }

            _paths.EnsureDirectoryExists();
            using var sourceStream = resourceInfo.Stream;
            using var fileStream = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.Read);
            sourceStream.CopyTo(fileStream);
            return targetFile;
        }
        catch
        {
            return null;
        }
    }

    private bool TryPlayWav(string filePath)
    {
        try
        {
            lock (_syncRoot)
            {
                if (_disposed)
                {
                    return false;
                }

                _soundPlayer?.Stop();
                _soundPlayer?.Dispose();
                _soundPlayer = new SoundPlayer(filePath);
                _soundPlayer.Play();
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    private void PlayWithMediaPlayer(string filePath)
    {
        try
        {
            _uiDispatcher(() =>
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    if (_mediaPlayer is null)
                    {
                        _mediaPlayer = new MediaPlayer();
                        _mediaPlayer.MediaFailed += OnMediaPlayerFailed;
                    }

                    _mediaPlayer.Stop();
                    _mediaPlayer.Close();
                    _mediaPlayer.Volume = 1.0;
                    _mediaPlayer.Open(new Uri(filePath, UriKind.Absolute));
                    _mediaPlayer.Play();
                }
                catch
                {
                    FallbackToDefaultChime();
                }
            });
        }
        catch
        {
            FallbackToDefaultChime();
        }
    }

    private void OnMediaPlayerFailed(object? sender, ExceptionEventArgs e)
    {
        FallbackToDefaultChime();
    }

    private void FallbackToDefaultChime()
    {
        string? defaultWav = EnsureDefaultChimeExtracted();
        if (!string.IsNullOrWhiteSpace(defaultWav))
        {
            _ = TryPlayWav(defaultWav);
        }
        else
        {
            TryPlaySystemBeepFallback();
        }
    }

    private static void TryPlaySystemBeepFallback()
    {
        try
        {
            SystemSounds.Asterisk.Play();
        }
        catch
        {
            // Ignore audio device errors.
        }
    }
}
