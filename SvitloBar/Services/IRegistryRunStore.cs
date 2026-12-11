using Microsoft.Win32;

namespace SvitloBar.Services;

/// <summary>
/// Low-level abstraction over the Windows current-user startup Registry key
/// (<c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>) to enable isolated unit testing.
/// </summary>
public interface IRegistryRunStore
{
    /// <summary>Gets the string value stored under <paramref name="valueName"/>, or <c>null</c> if absent.</summary>
    string? GetValue(string valueName);

    /// <summary>Creates or updates the string value stored under <paramref name="valueName"/>.</summary>
    void SetValue(string valueName, string value);

    /// <summary>Deletes <paramref name="valueName"/> if it exists.</summary>
    void DeleteValue(string valueName);
}

/// <summary>
/// Windows Registry implementation backed by <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// </summary>
public sealed class WindowsRegistryRunStore : IRegistryRunStore
{
    /// <summary>
    /// Relative Registry key path under <see cref="Registry.CurrentUser"/>.
    /// </summary>
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <inheritdoc />
    public string? GetValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    /// <inheritdoc />
    public void SetValue(string valueName, string value)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        key?.SetValue(valueName, value, RegistryValueKind.String);
    }

    /// <inheritdoc />
    public void DeleteValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}
