namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Abstraction over current UTC time to enable deterministic schedule calculations and unit tests.
/// </summary>
public interface IClock
{
    /// <summary>
    /// Gets the current UTC date and time.
    /// </summary>
    DateTimeOffset UtcNow { get; }
}
