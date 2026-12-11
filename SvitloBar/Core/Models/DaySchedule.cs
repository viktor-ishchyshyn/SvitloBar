namespace SvitloBar.Core.Models;

/// <summary>
/// Represents a full 24-hour schedule consisting of exactly 48 half-hour slots in Kyiv local time.
/// </summary>
public sealed class DaySchedule
{
    /// <summary>
    /// Total number of 30-minute slots in a 24-hour day.
    /// </summary>
    public const int SlotsPerDay = 48;

    /// <summary>
    /// Calendar date (Kyiv time) that this schedule applies to.
    /// </summary>
    public DateOnly Date { get; }

    /// <summary>
    /// Ordered list of exactly 48 half-hour slots covering 00:00 through 24:00.
    /// </summary>
    public IReadOnlyList<HalfHourSlot> Slots { get; }

    /// <summary>
    /// Initializes a new <see cref="DaySchedule"/> with 48 validated sequential half-hour slots.
    /// </summary>
    /// <param name="date">Calendar date in Kyiv time.</param>
    /// <param name="slots">Exactly 48 half-hour slots ordered by index 0..47.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="slots"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="slots"/> does not contain 48 sequentially indexed slots.</exception>
    public DaySchedule(DateOnly date, IReadOnlyList<HalfHourSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        if (slots.Count != SlotsPerDay)
        {
            throw new ArgumentException($"A day schedule must contain exactly {SlotsPerDay} half-hour slots.", nameof(slots));
        }

        var copy = new HalfHourSlot[SlotsPerDay];
        for (int i = 0; i < SlotsPerDay; i++)
        {
            var slot = slots[i];
            if (slot is null || slot.Index != i)
            {
                throw new ArgumentException($"Slot at position {i} must be non-null and have Index == {i}.", nameof(slots));
            }

            copy[i] = slot;
        }

        Date = date;
        Slots = Array.AsReadOnly(copy);
    }

    /// <summary>
    /// Returns the half-hour slot covering the specified wall-clock time.
    /// </summary>
    /// <param name="time">Wall-clock time within the day.</param>
    /// <returns>The matching <see cref="HalfHourSlot"/>.</returns>
    public HalfHourSlot GetSlotAt(TimeOnly time)
    {
        int index = (time.Hour * 2) + (time.Minute >= 30 ? 1 : 0);
        return Slots[index];
    }

    /// <summary>
    /// Determines whether another <see cref="DaySchedule"/> has identical slot states for all 48 intervals.
    /// </summary>
    /// <param name="other">Other day schedule to compare against.</param>
    /// <returns><c>true</c> if all 48 slot states match; otherwise <c>false</c>.</returns>
    public bool HasEquivalentSlots(DaySchedule? other)
    {
        if (other is null)
        {
            return false;
        }

        for (int i = 0; i < SlotsPerDay; i++)
        {
            if (Slots[i].State != other.Slots[i].State)
            {
                return false;
            }
        }

        return true;
    }
}
