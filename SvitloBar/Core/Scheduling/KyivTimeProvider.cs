namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Converts UTC timestamps to Kyiv local time (<c>Europe/Kyiv</c> / <c>FLE Standard Time</c>),
/// which all upstream Ukrainian power outage schedules use.
/// </summary>
public static class KyivTimeProvider
{
    private static readonly Lazy<TimeZoneInfo> CachedTimeZone = new(ResolveKyivTimeZone);

    /// <summary>
    /// Gets the resolved Kyiv <see cref="TimeZoneInfo"/>.
    /// </summary>
    public static TimeZoneInfo KyivTimeZone => CachedTimeZone.Value;

    /// <summary>
    /// Converts a timestamp to a <see cref="DateTimeOffset"/> in the Kyiv time zone.
    /// </summary>
    /// <param name="timestamp">Timestamp in UTC or any time zone.</param>
    /// <returns>The equivalent time expressed with Kyiv's active UTC offset.</returns>
    public static DateTimeOffset ToKyivTime(DateTimeOffset timestamp)
    {
        return TimeZoneInfo.ConvertTime(timestamp, KyivTimeZone);
    }

    /// <summary>
    /// Converts a timestamp to Kyiv wall-clock <see cref="DateTime"/> (<see cref="DateTimeKind.Unspecified"/>).
    /// </summary>
    /// <param name="timestamp">Timestamp in UTC or any time zone.</param>
    /// <returns>Kyiv local wall-clock date and time.</returns>
    public static DateTime GetKyivLocalDateTime(DateTimeOffset timestamp)
    {
        return ToKyivTime(timestamp).DateTime;
    }

    /// <summary>
    /// Returns the Kyiv calendar date for the specified timestamp.
    /// </summary>
    /// <param name="timestamp">Timestamp in UTC or any time zone.</param>
    /// <returns>Kyiv calendar date.</returns>
    public static DateOnly GetKyivDate(DateTimeOffset timestamp)
    {
        return DateOnly.FromDateTime(GetKyivLocalDateTime(timestamp));
    }

    private static TimeZoneInfo ResolveKyivTimeZone()
    {
        foreach (string id in new[] { "FLE Standard Time", "Europe/Kyiv", "Europe/Kiev" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Local;
    }
}
