using System.IO;

namespace SvitloBar.Core.Storage;

/// <summary>
/// Resolves persistent storage paths under <c>%LocalAppData%\SvitloBar\</c> (or an injected directory for tests).
/// </summary>
public sealed class AppDataPaths
{
    /// <summary>
    /// Root directory where SvitloBar stores cached feeds and user settings.
    /// </summary>
    public string BaseDirectory { get; }

    /// <summary>
    /// Full path to the cached raw upstream JSON feed (<c>last-feed.json</c>).
    /// </summary>
    public string FeedCacheFilePath => Path.Combine(BaseDirectory, "last-feed.json");

    /// <summary>
    /// Full path to the feed cache metadata file (<c>last-feed.meta.json</c>).
    /// </summary>
    public string FeedMetadataFilePath => Path.Combine(BaseDirectory, "last-feed.meta.json");

    /// <summary>
    /// Full path to the persisted user settings file (<c>settings.json</c>).
    /// </summary>
    public string SettingsFilePath => Path.Combine(BaseDirectory, "settings.json");

    /// <summary>
    /// Full path to the extracted default alert chime audio file (<c>default-alert.wav</c>) for single-file execution.
    /// </summary>
    public string DefaultAlertSoundFilePath => Path.Combine(BaseDirectory, "default-alert.wav");

    /// <summary>
    /// Full path to the extracted PNG application logo (<c>toast-logo.png</c>) referenced by Windows Toast notifications.
    /// </summary>
    public string ToastLogoFilePath => Path.Combine(BaseDirectory, "toast-logo.png");

    /// <summary>
    /// Initializes a new <see cref="AppDataPaths"/> pointing to the default <c>%LocalAppData%\SvitloBar\</c> folder.
    /// </summary>
    public AppDataPaths()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SvitloBar"))
    {
    }

    /// <summary>
    /// Initializes a new <see cref="AppDataPaths"/> rooted at the specified directory.
    /// </summary>
    /// <param name="baseDirectory">Root directory for persisted files.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="baseDirectory"/> is null or whitespace.</exception>
    public AppDataPaths(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            throw new ArgumentException("Base directory path cannot be empty.", nameof(baseDirectory));
        }

        BaseDirectory = baseDirectory;
    }

    /// <summary>
    /// Ensures that <see cref="BaseDirectory"/> exists on disk.
    /// </summary>
    public void EnsureDirectoryExists()
    {
        Directory.CreateDirectory(BaseDirectory);
    }
}
