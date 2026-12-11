using System.Globalization;
using System.Text.Json;
using SvitloBar.Core.Models;

namespace SvitloBar.Tests.TestHelpers;

/// <summary>
/// Helper builders for creating realistic <c>last-message.json</c> payloads and domain models in tests.
/// </summary>
internal static class TestFeedBuilder
{
    public static Dictionary<string, object?> BuildSlotsMap(
        int defaultCode = 1,
        params (int StartSlot, int EndSlotExclusive, object? Value)[] overrides)
    {
        var slots = new Dictionary<string, object?>(DaySchedule.SlotsPerDay);
        for (int i = 0; i < DaySchedule.SlotsPerDay; i++)
        {
            string key = $"{i / 2:00}:{(i % 2) * 30:00}";
            slots[key] = defaultCode;
        }

        foreach (var (start, end, value) in overrides)
        {
            for (int i = start; i < end; i++)
            {
                string key = $"{i / 2:00}:{(i % 2) * 30:00}";
                slots[key] = value;
            }
        }

        return slots;
    }

    public static DaySchedule BuildDaySchedule(
        DateOnly date,
        SlotState defaultState = SlotState.PowerOn,
        params (int StartSlot, int EndSlotExclusive, SlotState State)[] overrides)
    {
        var states = new SlotState[DaySchedule.SlotsPerDay];
        Array.Fill(states, defaultState);

        foreach (var (start, end, state) in overrides)
        {
            for (int i = start; i < end; i++)
            {
                states[i] = state;
            }
        }

        var slots = Enumerable.Range(0, DaySchedule.SlotsPerDay)
            .Select(i => HalfHourSlot.Create(i, states[i]))
            .ToArray();

        return new DaySchedule(date, slots);
    }

    public static string BuildFeedJson(
        DateOnly dateToday,
        DateOnly dateTomorrow,
        params object[] regions)
    {
        var payload = new Dictionary<string, object?>
        {
            ["date_today"] = dateToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["date_tomorrow"] = dateTomorrow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["regions"] = regions
        };

        return JsonSerializer.Serialize(payload);
    }

    public static Dictionary<string, object?> BuildRegionObject(
        string cpu,
        string nameUa,
        string nameEn,
        bool emergency,
        Dictionary<string, Dictionary<string, Dictionary<string, object?>>>? schedule)
    {
        return new Dictionary<string, object?>
        {
            ["cpu"] = cpu,
            ["name_ua"] = nameUa,
            ["name_en"] = nameEn,
            ["emergency"] = emergency,
            ["schedule"] = schedule
        };
    }

    public static int Slot(int hour, int minute = 0) => (hour * 2) + (minute >= 30 ? 1 : 0);
}
