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
    public AppSettings Load()
    {
        if (!File.Exists(_paths.SettingsFilePath))
        {
            return AppSettings.CreateDefault();
        }

        try
        {
            string json = File.ReadAllText(_paths.SettingsFilePath, Encoding.UTF8);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
            {
                return AppSettings.CreateDefault();
            }

            settings.Normalize();
            return settings;
        }
        catch (JsonException)
        {
            return AppSettings.CreateDefault();
        }
        catch (IOException)
        {
            return AppSettings.CreateDefault();
        }
        catch (UnauthorizedAccessException)
        {
            return AppSettings.CreateDefault();
        }
    }

    /// <summary>
    /// Normalizes and atomically persists <paramref name="settings"/> to disk.
    /// </summary>
    /// <param name="settings">Settings to persist.</param>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();

        string json = JsonSerializer.Serialize(settings, JsonOptions);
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
        settings.Normalize();

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        await AtomicFileWriter.WriteTextAsync(_paths.SettingsFilePath, json, cancellationToken)
            .ConfigureAwait(false);
    }
}
