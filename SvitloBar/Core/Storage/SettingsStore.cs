using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SvitloBar.Core.Models;

namespace SvitloBar.Core.Storage;

/// <summary>
/// Loads and atomically persists <see cref="AppSettings"/> in <c>%LocalAppData%\SvitloBar\settings.json</c>.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AppDataPaths _paths;

    /// <summary>
    /// Initializes a new <see cref="SettingsStore"/>.
    /// </summary>
    /// <param name="paths">Storage path configuration.</param>
    public SettingsStore(AppDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _paths = paths;
    }

    /// <summary>
    /// Loads settings from disk, falling back cleanly to normalized defaults if the file is missing or corrupted.
    /// </summary>
    /// <returns>Normalized <see cref="AppSettings"/> instance.</returns>
    public AppSettings Load() => Load(out _);

    internal AppSettings Load(out bool recovered)
    {
        recovered = false;
        try
        {
            string json = File.ReadAllText(_paths.SettingsFilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings?.Profiles is null ||
                !settings.Profiles.Any(p => p is not null &&
                    !string.IsNullOrWhiteSpace(p.RegionId) &&
                    !string.IsNullOrWhiteSpace(p.GroupId)))
            {
                throw new JsonException("Missing settings or valid profiles.");
            }

            settings.Normalize();
            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return AppSettings.CreateDefault();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Trace.TraceWarning("Settings recovery: {0}", ex.Message);
            recovered = true;
            var defaults = AppSettings.CreateDefault();
            defaults.FirstRunCompleted = true;
            return defaults;
        }
    }

    public bool TrySave(AppSettings settings)
    {
        try
        {
            Save(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            System.Diagnostics.Trace.TraceWarning("Settings write failed: {0}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Normalizes and atomically persists <paramref name="settings"/> to disk.
    /// </summary>
    /// <param name="settings">Settings to persist.</param>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string json = JsonSerializer.Serialize(settings.NormalizedCopy(), JsonOptions);
        AtomicFileWriter.WriteText(_paths.SettingsFilePath, json);
    }

    /// <summary>
    /// Normalizes and asynchronously persists <paramref name="settings"/> atomically to disk.
    /// </summary>
    /// <param name="settings">Settings to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string json = JsonSerializer.Serialize(settings.NormalizedCopy(), JsonOptions);
        await AtomicFileWriter.WriteTextAsync(_paths.SettingsFilePath, json, cancellationToken)
            .ConfigureAwait(false);
    }
}
