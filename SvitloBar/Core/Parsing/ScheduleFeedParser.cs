using System.Globalization;
using System.Text.Json;
using SvitloBar.Core.Models;

namespace SvitloBar.Core.Parsing;

/// <summary>
/// Parses and normalizes the upstream <c>last-message.json</c> power outage feed into immutable domain models.
/// </summary>
public sealed class ScheduleFeedParser
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Attempts to parse a raw JSON payload into a <see cref="ScheduleFeed"/> without throwing on malformed input.
    /// </summary>
    /// <param name="json">Raw JSON payload from the upstream feed or offline cache.</param>
    /// <param name="fetchedAtUtc">UTC timestamp associated with this payload.</param>
    /// <param name="feed">Parsed <see cref="ScheduleFeed"/> when successful; otherwise <c>null</c>.</param>
    /// <param name="error">Diagnostic error message when parsing fails; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> if parsing succeeded; otherwise <c>false</c>.</returns>
    public bool TryParse(
        string? json,
        DateTimeOffset fetchedAtUtc,
        out ScheduleFeed? feed,
        out string? error)
    {
        feed = null;
        error = null;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "Feed JSON payload is empty.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Feed JSON root must be an object.";
                return false;
            }

            if (!TryReadDate(root, "date_today", out var dateToday) || dateToday == DateOnly.MaxValue)
            {
                error = "Feed JSON is missing a valid 'date_today' field (expected yyyy-MM-dd).";
                return false;
            }

            if (!TryReadDate(root, "date_tomorrow", out var dateTomorrow))
            {
                if (root.TryGetProperty("date_tomorrow", out var supplied) && supplied.ValueKind != JsonValueKind.Null)
                {
                    error = "Invalid date_tomorrow value.";
                    return false;
                }

                dateTomorrow = dateToday.AddDays(1);
            }

            if (!root.TryGetProperty("regions", out var regionsElement) ||
                regionsElement.ValueKind != JsonValueKind.Array)
            {
                error = "Feed JSON is missing a valid 'regions' array.";
                return false;
            }

            string todayKey = dateToday.ToString(DateFormat, CultureInfo.InvariantCulture);
            string tomorrowKey = dateTomorrow.ToString(DateFormat, CultureInfo.InvariantCulture);

            var regions = new Dictionary<string, RegionSchedule>(StringComparer.OrdinalIgnoreCase);

            foreach (var regionElement in regionsElement.EnumerateArray())
            {
                var region = ParseRegion(regionElement, dateToday, todayKey, dateTomorrow, tomorrowKey);
                if (region is not null)
                {
                    regions[region.RegionId] = region;
                }
            }

            feed = new ScheduleFeed(
                dateToday,
                dateTomorrow,
                fetchedAtUtc,
                regions);

            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            error = $"Malformed JSON payload: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Parses a raw JSON payload into a <see cref="ScheduleFeed"/>, throwing <see cref="FormatException"/> on failure.
    /// </summary>
    /// <param name="json">Raw JSON payload.</param>
    /// <param name="fetchedAtUtc">UTC timestamp associated with this payload.</param>
    /// <returns>The parsed <see cref="ScheduleFeed"/>.</returns>
    /// <exception cref="FormatException">Thrown when the JSON payload is invalid or missing required root fields.</exception>
    public ScheduleFeed Parse(string json, DateTimeOffset fetchedAtUtc)
    {
        if (!TryParse(json, fetchedAtUtc, out var feed, out var error) || feed is null)
        {
            throw new FormatException(error ?? "Failed to parse schedule feed.");
        }

        return feed;
    }

    /// <summary>
    /// Normalizes a raw upstream JSON slot value (integer or string) into a unified <see cref="SlotState"/>.
    /// </summary>
    /// <param name="element">JSON value representing the slot status.</param>
    /// <returns>Normalized <see cref="SlotState"/>.</returns>
    public static SlotState NormalizeSlotState(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Number when element.TryGetInt32(out int code):
                return code switch
                {
                    1 => SlotState.PowerOn,
                    2 => SlotState.Outage,
                    3 => SlotState.Possible,
                    _ => SlotState.Unknown
                };

            case JsonValueKind.String:
                var text = element.GetString()?.Trim().ToLowerInvariant();
                return text switch
                {
                    "1" or "yes" or "on" or "power" or "poweron" or "power_on" => SlotState.PowerOn,
                    "2" or "no" or "off" or "outage" or "definite" or "first" or "second" => SlotState.Outage,
                    "3" or "maybe" or "possible" or "semi" or "transitional" or "mfirst" or "msecond" => SlotState.Possible,
                    _ => SlotState.Unknown
                };

            default:
                return SlotState.Unknown;
        }
    }

    private static RegionSchedule? ParseRegion(
        JsonElement regionElement,
        DateOnly dateToday,
        string todayKey,
        DateOnly dateTomorrow,
        string tomorrowKey)
    {
        if (regionElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? cpu = ReadOptionalString(regionElement, "cpu")?.Trim();
        if (string.IsNullOrWhiteSpace(cpu))
        {
            return null;
        }

        string nameUa = ReadOptionalString(regionElement, "name_ua")?.Trim() ?? string.Empty;
        string nameEn = ReadOptionalString(regionElement, "name_en")?.Trim() ?? string.Empty;
        bool isEmergency = ReadOptionalBoolean(regionElement, "emergency");

        var groups = new Dictionary<string, GroupSchedule>(StringComparer.OrdinalIgnoreCase);

        if (regionElement.TryGetProperty("schedule", out var scheduleElement) &&
            scheduleElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var groupProperty in scheduleElement.EnumerateObject())
            {
                string groupId = groupProperty.Name.Trim();
                if (string.IsNullOrWhiteSpace(groupId) || groupProperty.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var today = ParseDayScheduleIfPresent(groupProperty.Value, todayKey, dateToday);
                var tomorrow = ParseDayScheduleIfPresent(groupProperty.Value, tomorrowKey, dateTomorrow);

                groups[groupId] = new GroupSchedule(groupId, today, tomorrow);
            }
        }

        var availableGroups = groups.Keys
            .OrderBy(key => key, GroupIdComparer.Instance)
            .ToArray();

        return new RegionSchedule(
            cpu,
            nameUa,
            nameEn,
            isEmergency,
            groups,
            availableGroups);
    }

    private static DaySchedule? ParseDayScheduleIfPresent(
        JsonElement groupElement,
        string dateKey,
        DateOnly date)
    {
        if (!groupElement.TryGetProperty(dateKey, out var dayElement) ||
            dayElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var states = new SlotState[DaySchedule.SlotsPerDay];
        int validSlotCount = 0;

        foreach (var slotProperty in dayElement.EnumerateObject())
        {
            if (!TryParseSlotIndex(slotProperty.Name, out int index))
            {
                continue;
            }

            states[index] = NormalizeSlotState(slotProperty.Value);
            validSlotCount++;
        }

        if (validSlotCount == 0)
        {
            return null;
        }

        var slots = new HalfHourSlot[DaySchedule.SlotsPerDay];
        for (int i = 0; i < DaySchedule.SlotsPerDay; i++)
        {
            slots[i] = HalfHourSlot.Create(i, states[i]);
        }

        return new DaySchedule(date, slots);
    }

    private static bool TryParseSlotIndex(string key, out int index)
    {
        index = -1;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        int colonIndex = trimmed.IndexOf(':');
        if (colonIndex <= 0 || colonIndex == trimmed.Length - 1)
        {
            return false;
        }

        if (!int.TryParse(trimmed.AsSpan(0, colonIndex), NumberStyles.None, CultureInfo.InvariantCulture, out int hour) ||
            !int.TryParse(trimmed.AsSpan(colonIndex + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int minute))
        {
            return false;
        }

        if (hour is < 0 or > 23 || (minute != 0 && minute != 30))
        {
            return false;
        }

        index = (hour * 2) + (minute == 30 ? 1 : 0);
        return true;
    }

    private static bool TryReadDate(JsonElement obj, string propertyName, out DateOnly date)
    {
        date = default;
        if (!obj.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return DateOnly.TryParseExact(
            element.GetString()?.Trim(),
            DateFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static string? ReadOptionalString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return element.GetString();
    }

    private static bool ReadOptionalBoolean(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var element))
        {
            return false;
        }

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when element.TryGetInt32(out int num) => num != 0,
            JsonValueKind.String => string.Equals(element.GetString()?.Trim(), "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(element.GetString()?.Trim(), "1", StringComparison.Ordinal),
            _ => false
        };
    }
}
