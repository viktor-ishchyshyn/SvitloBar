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

    /// <summary>Returns false when the shell is temporarily unavailable and rendering is deferred.</summary>
    bool TryUpdateStatus(HostStatusPresentation presentation)
    {
        UpdateStatus(presentation);
        return true;
    }

    /// <summary>
    /// Returns screen bounds (in WPF device-independent pixels) used to anchor the flyout window.
    /// </summary>
    /// <returns>Anchor rectangle above or near the host control.</returns>
    Rect GetAnchorBounds();
}

/// <summary>
/// Optional extension implemented by hosts that support opening and dismissing the flyout on hover
/// (e.g., <see cref="TaskbarWidgetHost"/> and <see cref="StatusHostManager"/>).
/// </summary>
public interface IHoverStatusHost : IStatusHost
{
    /// <summary>
    /// Raised immediately when the pointer enters the taskbar widget (cancels any in-flight flyout hover close).
    /// </summary>
    event EventHandler? FlyoutHoverEntered;

    /// <summary>
    /// Raised after the cursor hovers over the taskbar widget past the open delay threshold.
    /// </summary>
    event EventHandler? FlyoutHoverOpenRequested;

    /// <summary>
    /// Raised when the cursor leaves the taskbar widget so a hover-opened flyout can begin its close grace period.
    /// </summary>
    event EventHandler? FlyoutHoverLeaveRequested;

    /// <summary>
    /// Raised when the host requires the flyout to hide immediately (e.g., before opening a right-click context menu).
    /// </summary>
    event EventHandler? FlyoutDismissRequested;

    /// <summary>
    /// Returns <c>true</c> if the mouse cursor currently lies within the host widget's screen bounds.
    /// </summary>
    bool IsCursorOverHost();
}
