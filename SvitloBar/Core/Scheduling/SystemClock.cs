namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Default wall-clock implementation backed by <see cref="DateTimeOffset.UtcNow"/>.
/// </summary>
public sealed class SystemClock : IClock
{
    /// <summary>
    /// Shared singleton instance of <see cref="SystemClock"/>.
    /// </summary>
    public static SystemClock Instance { get; } = new();

    /// <inheritdoc />
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
