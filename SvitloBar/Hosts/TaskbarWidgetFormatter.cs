using SvitloBar.Core.Models;
using SvitloBar.Resources;

namespace SvitloBar.Hosts;

/// <summary>
/// Formats concise taskbar pill labels for <see cref="TaskbarWidgetHost"/> from <see cref="HostStatusPresentation"/>.
/// </summary>
public static class TaskbarWidgetFormatter
{
    /// <summary>
    /// Produces a compact localized status or countdown label suitable for the Windows 11 taskbar strip
    /// (e.g., countdown duration, emergency tag, no-outages tag, or offline/no-data fallback).
    /// </summary>
    public static string FormatCompactText(HostStatusPresentation presentation)
    {
        ArgumentNullException.ThrowIfNull(presentation);

        if (presentation.Status == PowerStatus.Emergency)
        {
            return UiStrings.CompactEmergencyShort;
        }

        if (presentation.IsOffline && (presentation.Status == PowerStatus.Unknown || presentation.IsStale))
        {
            return UiStrings.WidgetStatusOffline;
        }

        if (!string.IsNullOrWhiteSpace(presentation.ShortCountdownText))
        {
            return presentation.ShortCountdownText.Trim();
        }

        if (presentation.Status == PowerStatus.PowerOn && !presentation.IsStale)
        {
            return UiStrings.WidgetStatusNoOutages;
        }

        if (presentation.IsOffline)
        {
            return UiStrings.WidgetStatusOffline;
        }

        return UiStrings.WidgetStatusNoData;
    }
}
