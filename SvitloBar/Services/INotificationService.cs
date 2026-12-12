namespace SvitloBar.Services;

/// <summary>
/// Displays native Windows 11 Toast notifications for outage warnings and schedule updates.
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// Raised when the user clicks a SvitloBar Toast notification.
    /// </summary>
    event EventHandler? NotificationActivated;

    /// <summary>
    /// Ensures unpackaged AUMID, Start Menu shortcut, and on-disk app logo assets are registered.
    /// </summary>
    void Initialize();

    /// <summary>
    /// Displays a Windows Toast notification with the specified title and body text.
    /// </summary>
    /// <param name="title">Bold Toast heading line.</param>
    /// <param name="body">Toast message body.</param>
    /// <param name="silent">When <c>true</c>, suppresses Windows' built-in Toast sound so custom/silent sound toggles apply cleanly.</param>
    /// <returns>True when Windows accepted the notification for delivery.</returns>
    bool ShowNotification(string title, string body, bool silent = true);
}
