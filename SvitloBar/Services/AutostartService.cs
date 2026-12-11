using System.IO;

namespace SvitloBar.Services;

/// <summary>
/// Controls SvitloBar's entry under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>,
/// enabling native Task Manager Startup visibility without UAC elevation or code signing.
/// </summary>
public sealed class AutostartService : IAutostartService
{
    /// <summary>
    /// Registry value name written under the current-user Run key.
    /// </summary>
    public const string ValueName = "SvitloBar";

    private readonly IRegistryRunStore _registryStore;
    private readonly Func<string?> _executablePathProvider;

    /// <summary>
    /// Initializes a new <see cref="AutostartService"/> targeting the real Windows Registry and current executable.
    /// </summary>
    public AutostartService()
        : this(new WindowsRegistryRunStore(), () => Environment.ProcessPath)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="AutostartService"/> with injectable Registry and executable path providers.
    /// </summary>
    /// <param name="registryStore">Registry Run-key store abstraction.</param>
    /// <param name="executablePathProvider">Delegate returning the executable path to register.</param>
    public AutostartService(IRegistryRunStore registryStore, Func<string?> executablePathProvider)
    {
        ArgumentNullException.ThrowIfNull(registryStore);
        ArgumentNullException.ThrowIfNull(executablePathProvider);

        _registryStore = registryStore;
        _executablePathProvider = executablePathProvider;
    }

    /// <inheritdoc />
    public bool IsEnabled()
    {
        string? existingValue = _registryStore.GetValue(ValueName);
        if (string.IsNullOrWhiteSpace(existingValue))
        {
            return false;
        }

        string? currentExecutablePath = _executablePathProvider();
        if (string.IsNullOrWhiteSpace(currentExecutablePath))
        {
            return true;
        }

        return MatchesExecutablePath(existingValue, currentExecutablePath);
    }

    /// <inheritdoc />
    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            _registryStore.DeleteValue(ValueName);
            return;
        }

        string? executablePath = _executablePathProvider();
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new InvalidOperationException("Unable to determine the current executable path for autostart registration.");
        }

        _registryStore.SetValue(ValueName, FormatCommandLine(executablePath));
    }

    /// <summary>
    /// Formats an executable path into a properly quoted Windows Run-key command string.
    /// </summary>
    /// <param name="executablePath">Full path to the application executable.</param>
    /// <returns>Quoted command string safe for paths containing spaces.</returns>
    public static string FormatCommandLine(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path cannot be empty.", nameof(executablePath));
        }

        string trimmed = executablePath.Trim().Trim('"');
        return $"\"{trimmed}\"";
    }

    /// <summary>
    /// Extracts the executable path component from a Windows Run-key command string.
    /// </summary>
    /// <param name="commandLine">Stored Registry value.</param>
    /// <returns>Extracted executable path, or empty string if invalid.</returns>
    public static string ExtractExecutablePath(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return string.Empty;
        }

        string trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            return closingQuote > 1
                ? trimmed[1..closingQuote].Trim()
                : trimmed.Trim('"').Trim();
        }

        int firstSpace = trimmed.IndexOf(' ');
        return firstSpace > 0 ? trimmed[..firstSpace].Trim() : trimmed;
    }

    /// <summary>
    /// Checks whether a stored Registry Run command line points to <paramref name="expectedExecutablePath"/>.
    /// </summary>
    /// <param name="registryValue">Stored Registry value.</param>
    /// <param name="expectedExecutablePath">Expected executable path.</param>
    /// <returns><c>true</c> if both refer to the same executable path; otherwise <c>false</c>.</returns>
    public static bool MatchesExecutablePath(string? registryValue, string expectedExecutablePath)
    {
        if (string.IsNullOrWhiteSpace(registryValue) || string.IsNullOrWhiteSpace(expectedExecutablePath))
        {
            return false;
        }

        string extracted = ExtractExecutablePath(registryValue);
        if (string.IsNullOrWhiteSpace(extracted))
        {
            return false;
        }

        try
        {
            string normalizedStored = Path.GetFullPath(extracted);
            string normalizedExpected = Path.GetFullPath(expectedExecutablePath.Trim().Trim('"'));
            return string.Equals(normalizedStored, normalizedExpected, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return string.Equals(extracted, expectedExecutablePath.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
        }
    }
}
