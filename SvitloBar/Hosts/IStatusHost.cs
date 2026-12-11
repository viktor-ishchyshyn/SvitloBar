using System.Windows;

namespace SvitloBar.Hosts;

/// <summary>
/// Abstracts taskbar/system-tray status presentation so Stage 1 (<see cref="TrayIconHost"/>)
/// and Stage 2 (<c>TaskbarWidgetHost</c>) can be swapped seamlessly without changing coordinator or flyout logic.
/// </summary>
public interface IStatusHost : IDisposable
{
    /// <summary>
    /// Raised when the user requests toggling or opening the flyout window.
    /// </summary>
    event EventHandler? FlyoutRequested;

    /// <summary>
    /// Raised when the user triggers an immediate manual schedule refresh.
    /// </summary>
    event EventHandler? RefreshRequested;

    /// <summary>
    /// Raised when the user requests opening the Settings window.
    /// </summary>
    event EventHandler? SettingsRequested;

    /// <summary>
    /// Raised when the user requests exiting the application.
    /// </summary>
    event EventHandler? ExitRequested;

    /// <summary>
    /// Initializes and displays the host UI on the Windows shell.
    /// </summary>
    void Initialize();

    /// <summary>
    /// Updates the rendered icon, badge, countdown text, and tooltip with the latest presentation data.
    /// </summary>
    /// <param name="presentation">Updated status presentation for the primary location.</param>
    void UpdateStatus(HostStatusPresentation presentation);

    /// <summary>
    /// Returns screen bounds (in WPF device-independent pixels) used to anchor the flyout window.
    /// </summary>
    /// <returns>Anchor rectangle above or near the host control.</returns>
    Rect GetAnchorBounds();
}
