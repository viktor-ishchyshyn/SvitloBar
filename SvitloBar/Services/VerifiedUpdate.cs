using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace SvitloBar.Services;

/// <summary>Keeps the verified file locked until the user confirms the restart or cancels.</summary>
internal sealed class VerifiedUpdate(ReleaseAsset asset, FileStream file) : IDisposable
{
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{7B6C3E18-9F42-4D5A-B3E1-8C4A2F9D10E7}_is1";
    private bool _consumed;

    internal static UpdateKind DetectKind()
    {
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return key?.GetValue("InstallLocation") is string directory &&
               string.Equals(Path.Combine(directory, "SvitloBar.exe"), Environment.ProcessPath,
                   StringComparison.OrdinalIgnoreCase)
            ? UpdateKind.Setup : UpdateKind.Portable;
    }

    internal static string StagingDirectory(UpdateKind kind) =>
        kind == UpdateKind.Setup
            ? Path.Combine(new Core.Storage.AppDataPaths().BaseDirectory, "updates")
            : Path.Combine(AppContext.BaseDirectory, ".svitlobar-updates");

    internal static void CleanStagingDirectory(string directory, UpdateKind kind)
    {
        // Only remove our GUID-prefixed downloads. Never touch the portable rollback copy.
        try
        {
            if (!Directory.Exists(directory) ||
                (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return;

            string prefix = $"-SvitloBar-{kind}-v";
            foreach (string path in Directory.EnumerateFiles(directory, $"*{prefix}*.exe"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length > 32 + prefix.Length && Guid.TryParseExact(name.AsSpan(0, 32), "N", out _) &&
                    name.AsSpan(32).StartsWith(prefix, StringComparison.Ordinal) &&
                    Version.TryParse(name.AsSpan(32 + prefix.Length), out _))
                {
                    TryDelete(path);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Cannot clean the staging directory: {0}", ex.Message);
        }
    }

    internal void Start()
    {
        if (asset.Kind == UpdateKind.Setup)
        {
            Launch(file.Name, "/SP- /SILENT /NORESTART /SVITLOBARUPDATE=1");
        }
        else
        {
            file.Dispose();
            ReplacePortable(Environment.ProcessPath!, file.Name, path =>
            {
                // Renaming requires closing the first handle. Verify the destination under a fresh lock.
                using var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (locked.Length != asset.Size ||
                    !Convert.ToHexString(SHA256.HashData(locked)).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Portable update changed before launch.");
                }
                Launch(path, "");
            });
        }

        _consumed = true;
    }

    private static void Launch(string path, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = true,
            Arguments = arguments
        }) ?? throw new InvalidOperationException("Unable to start the update.");
    }

    // Keep the user's exact portable path so startup shortcuts and the Run entry remain valid.
    internal static void ReplacePortable(string target, string download, Action<string> launch)
    {
        string backup = Path.Combine(Path.GetDirectoryName(download)!, Path.GetFileName(target) + ".previous");
        File.Move(target, backup, overwrite: true);
        bool moved = false;
        try
        {
            File.Move(download, target);
            moved = true;
            launch(target);
        }
        catch
        {
            if (moved) File.Move(target, download);
            File.Move(backup, target);
            throw;
        }
    }

    public void Dispose()
    {
        file.Dispose();
        if (!_consumed) TryDelete(file.Name);
    }

    internal static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not clean up an update file: {0}", ex.Message);
        }
    }
}
