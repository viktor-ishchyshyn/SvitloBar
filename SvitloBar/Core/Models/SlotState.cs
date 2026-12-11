namespace SvitloBar.Core.Models;

/// <summary>
/// Normalized power availability state for a single 30-minute schedule slot.
/// </summary>
public enum SlotState
{
    /// <summary>
    /// Slot state is unknown, missing, or unrecognized.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// Power is scheduled to be available.
    /// </summary>
    PowerOn = 1,

    /// <summary>
    /// Scheduled power outage.
    /// </summary>
    Outage = 2,

    /// <summary>
    /// Transitional or possible power state.
    /// </summary>
    Possible = 3
}
