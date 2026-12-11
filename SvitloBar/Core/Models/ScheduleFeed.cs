namespace SvitloBar.Core.Models;

/// <summary>
/// Parsed snapshot of the upstream <c>last-message.json</c> power outage feed.
/// </summary>
/// <param name="DateToday">Date represented as "today" in the feed (Kyiv time).</param>
/// <param name="DateTomorrow">Date represented as "tomorrow" in the feed (Kyiv time).</param>
/// <param name="FetchedAtUtc">UTC timestamp when this feed payload was fetched or last cached.</param>
/// <param name="Regions">Regions indexed by their canonical <see cref="RegionSchedule.RegionId"/>.</param>
public sealed record ScheduleFeed(
    DateOnly DateToday,
    DateOnly DateTomorrow,
    DateTimeOffset FetchedAtUtc,
    IReadOnlyDictionary<string, RegionSchedule> Regions)
{
    /// <summary>
    /// Looks up a region by its canonical identifier (<c>cpu</c> slug).
    /// </summary>
    /// <param name="regionId">Canonical region slug.</param>
    /// <returns>The matching <see cref="RegionSchedule"/>, or <c>null</c> if not found.</returns>
    public RegionSchedule? GetRegion(string? regionId)
    {
        if (string.IsNullOrWhiteSpace(regionId))
        {
            return null;
        }

        return Regions.TryGetValue(regionId.Trim(), out var region) ? region : null;
    }

    /// <summary>
    /// Returns all regions sorted alphabetically by their display name.
    /// </summary>
    /// <param name="preferEnglish">Whether to sort using English names rather than Ukrainian names.</param>
    /// <returns>Sorted list of regions.</returns>
    public IReadOnlyList<RegionSchedule> GetOrderedRegions(bool preferEnglish = false)
    {
        return Regions.Values
            .OrderBy(r => r.GetDisplayName(preferEnglish), StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }
}
