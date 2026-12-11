using System.Globalization;

namespace SvitloBar.Core.Models;

/// <summary>
/// Represents a single 30-minute interval within a 24-hour day (slot index 0 through 47).
/// </summary>
/// <param name="Index">Zero-based slot index from 0 (00:00–00:30) to 47 (23:30–24:00).</param>
/// <param name="Start">Start wall-clock time of the slot.</param>
/// <param name="End">End wall-clock time of the slot (00:00 for index 47, representing 24:00).</param>
/// <param name="State">Normalized power availability state for this slot.</param>
public sealed record HalfHourSlot(int Index, TimeOnly Start, TimeOnly End, SlotState State)
{
    /// <summary>
    /// Formatted start time in 24-hour <c>HH:mm</c> format.
    /// </summary>
    public string StartDisplay => Start.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formatted end time in 24-hour <c>HH:mm</c> format, rendering midnight of the last slot as <c>24:00</c>.
    /// </summary>
    public string EndDisplay => Index == DaySchedule.SlotsPerDay - 1
        ? "24:00"
        : End.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Creates a validated <see cref="HalfHourSlot"/> from its zero-based slot index and state.
    /// </summary>
    /// <param name="index">Zero-based half-hour index in range [0, 47].</param>
    /// <param name="state">Normalized slot state.</param>
    /// <returns>A new <see cref="HalfHourSlot"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="index"/> is outside [0, 47].</exception>
    public static HalfHourSlot Create(int index, SlotState state)
    {
        if (index is < 0 or >= DaySchedule.SlotsPerDay)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Slot index must be between 0 and 47.");
        }

        var start = new TimeOnly(index / 2, (index % 2) * 30);
        var end = index == DaySchedule.SlotsPerDay - 1
            ? TimeOnly.MinValue
            : start.AddMinutes(30);

        return new HalfHourSlot(index, start, end, state);
    }
}
