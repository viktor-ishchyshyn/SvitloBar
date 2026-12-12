using System.Globalization;
using SvitloBar.Core.Models;

namespace SvitloBar.Core.Scheduling;

/// <summary>
/// Represents a contiguous block of adjacent half-hour slots sharing the same <see cref="SlotState"/>.
/// </summary>
/// <param name="StartKyiv">Inclusive interval start in Kyiv wall-clock time.</param>
/// <param name="EndKyiv">Exclusive interval end in Kyiv wall-clock time (may be 00:00 of the next date).</param>
/// <param name="State">Unified power availability state for the entire interval.</param>
public sealed record ScheduleInterval(DateTime StartKyiv, DateTime EndKyiv, SlotState State)
{
    /// <summary>
    /// Total duration of this contiguous interval.
    /// </summary>
    public TimeSpan Duration =>
        KyivTimeProvider.ResolveBoundary(EndKyiv) - KyivTimeProvider.ResolveBoundary(StartKyiv);

    /// <summary>
    /// Indicates whether the interval extends past midnight into the following calendar day.
    /// </summary>
    public bool SpansMidnight => EndKyiv.Date > StartKyiv.Date && EndKyiv.TimeOfDay > TimeSpan.Zero;

    /// <summary>
    /// Formats the interval range in <c>HH:mm – HH:mm</c> format, rendering same-day midnight end as <c>24:00</c>.
    /// </summary>
    /// <returns>Formatted time range string.</returns>
    public string FormatTimeRange()
    {
        string start = StartKyiv.ToString("HH:mm", CultureInfo.InvariantCulture);
        string end = EndKyiv.Date == StartKyiv.Date.AddDays(1) && EndKyiv.TimeOfDay == TimeSpan.Zero
            ? "24:00"
            : EndKyiv.ToString("HH:mm", CultureInfo.InvariantCulture);

        return $"{start} – {end}";
    }
}
