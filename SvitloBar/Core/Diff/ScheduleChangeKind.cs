namespace SvitloBar.Core.Diff;

/// <summary>
/// Flags describing one or more types of schedule changes detected for a watched location profile.
/// </summary>
[Flags]
public enum ScheduleChangeKind
{
    /// <summary>
    /// No relevant changes were detected.
    /// </summary>
    None = 0,

    /// <summary>
    /// One or more half-hour slots changed in today's schedule.
    /// </summary>
    TodayScheduleChanged = 1 << 0,

    /// <summary>
    /// Tomorrow's schedule was newly published for the watched group.
    /// </summary>
    TomorrowSchedulePublished = 1 << 1,

    /// <summary>
    /// An already published schedule for tomorrow was modified (or retracted).
    /// </summary>
    TomorrowScheduleChanged = 1 << 2,

    /// <summary>
    /// Regional emergency shutdowns started.
    /// </summary>
    EmergencyStarted = 1 << 3,

    /// <summary>
    /// Regional emergency shutdowns ended.
    /// </summary>
    EmergencyEnded = 1 << 4
}
