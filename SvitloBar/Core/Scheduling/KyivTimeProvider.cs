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

    // The feed has one entry per wall-clock slot. Use the first occurrence of a
    // repeated hour and collapse skipped boundaries onto the first valid minute.
    internal static DateTimeOffset ResolveBoundary(DateTime local)
    {
        var zone = KyivTimeZone;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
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

        System.Diagnostics.Trace.TraceWarning("Kyiv time zone unavailable. Using Eastern European rules.");
        var spring = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 5, DayOfWeek.Sunday);
        var autumn = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 4, 0, 0), 10, 5, DayOfWeek.Sunday);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromHours(1), spring, autumn);
        return TimeZoneInfo.CreateCustomTimeZone("Kyiv fallback", TimeSpan.FromHours(2), "Kyiv", "EET", "EEST", [rule]);
    }
}
