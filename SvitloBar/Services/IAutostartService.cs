namespace SvitloBar.Services;

/// <summary>
/// Manages Windows user-level startup registration without requiring administrator privileges.
/// </summary>
public interface IAutostartService
{
    /// <summary>
    /// Returns <c>true</c> if SvitloBar is currently registered to start automatically with Windows.
    /// </summary>
    bool IsEnabled();

    /// <summary>
    /// Enables or disables automatic startup in the Windows current-user Run registry key.
    /// </summary>
    /// <param name="enabled"><c>true</c> to register autostart; <c>false</c> to remove it.</param>
    void SetEnabled(bool enabled);
}
