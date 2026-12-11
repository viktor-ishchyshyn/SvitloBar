namespace SvitloBar.Core.Models;

/// <summary>
/// Selects which taskbar integration host renders the live status indicator.
/// </summary>
public enum StatusHostMode
{
    /// <summary>
    /// Stage 1: Dynamic colored system tray icon (<c>NotifyIcon</c>).
    /// </summary>
    TrayIcon = 0,

    /// <summary>
    /// Stage 2: Custom borderless WinAPI widget positioned on the Windows 11 taskbar.
    /// </summary>
    TaskbarWidget = 1
}
