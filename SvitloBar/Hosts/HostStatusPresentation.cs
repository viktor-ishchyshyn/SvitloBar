using SvitloBar.Core.Models;

namespace SvitloBar.Hosts;

/// <summary>
/// Presentation payload delivered to an <see cref="IStatusHost"/> to render live taskbar or system tray UI.
/// </summary>
/// <param name="Status">Effective primary power status controlling icon color and badge.</param>
/// <param name="LocationTitle">Display title of the active primary location and subgroup.</param>
/// <param name="StatusText">Localized current status description.</param>
/// <param name="ShortCountdownText">Compact countdown text (e.g. <c>1h 20m</c> localized), or empty if none.</param>
/// <param name="TooltipText">Multi-line rich hover tooltip summary.</param>
/// <param name="IsOffline">Indicates whether the latest network refresh failed and cached data is shown.</param>
/// <param name="IsStale">Indicates whether the displayed schedule is missing or outdated.</param>
/// <param name="LastUpdatedUtc">UTC timestamp of the last successful fetch/validation, if available.</param>
public sealed record HostStatusPresentation(
    PowerStatus Status,
    string LocationTitle,
    string StatusText,
    string ShortCountdownText,
    string TooltipText,
    bool IsOffline,
    bool IsStale,
    DateTimeOffset? LastUpdatedUtc);
