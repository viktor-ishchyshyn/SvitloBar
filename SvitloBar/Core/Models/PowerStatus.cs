namespace SvitloBar.Core.Models;

/// <summary>
/// Effective real-time power status for a location, incorporating regional emergency mode.
/// </summary>
public enum PowerStatus
{
    /// <summary>
    /// Current status cannot be determined (missing or stale schedule data).
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Power is currently scheduled to be available.
    /// </summary>
    PowerOn = 1,

    /// <summary>
    /// Location is currently in a scheduled power outage.
    /// </summary>
    Outage = 2,

    /// <summary>
    /// Location is in a possible/transitional power window.
    /// </summary>
    Possible = 3,

    /// <summary>
    /// Regional emergency shutdowns are active.
    /// </summary>
    Emergency = 4
}
