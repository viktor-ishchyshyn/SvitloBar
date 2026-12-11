namespace SvitloBar.Core.Models;

/// <summary>
/// Selects the application UI color theme (Flyout, Settings window, dialogs, and context menu).
/// </summary>
public enum AppThemeMode
{
    /// <summary>Follow the Windows app theme (<c>AppsUseLightTheme</c>) automatically.</summary>
    System = 0,

    /// <summary>Always use the Windows 11 Fluent Light theme.</summary>
    Light = 1,

    /// <summary>Always use the Windows 11 Fluent Dark theme.</summary>
    Dark = 2
}
