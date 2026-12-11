namespace SvitloBar.Core.Models;

/// <summary>
/// Schedule and emergency metadata for a single Ukrainian region or city feed entry.
/// </summary>
/// <param name="RegionId">Canonical region slug (<c>cpu</c> in upstream JSON, e.g. <c>lvivska-oblast</c>).</param>
/// <param name="NameUa">Ukrainian display name of the region.</param>
/// <param name="NameEn">English display name of the region.</param>
/// <param name="IsEmergency">Whether regional emergency outages are currently active.</param>
/// <param name="Groups">Map of subgroup identifiers to their parsed schedules.</param>
/// <param name="AvailableGroups">Naturally sorted list of subgroup identifiers available in this region.</param>
public sealed record RegionSchedule(
    string RegionId,
    string NameUa,
    string NameEn,
    bool IsEmergency,
    IReadOnlyDictionary<string, GroupSchedule> Groups,
    IReadOnlyList<string> AvailableGroups)
{
    /// <summary>
    /// Resolves the preferred localized display name for this region with graceful fallbacks.
    /// </summary>
    /// <param name="preferEnglish">When <c>true</c>, prefers <see cref="NameEn"/> over <see cref="NameUa"/>.</param>
    /// <returns>A non-empty display name for the region.</returns>
    public string GetDisplayName(bool preferEnglish = false)
    {
        if (preferEnglish)
        {
            if (!string.IsNullOrWhiteSpace(NameEn))
            {
                return NameEn;
            }

            if (!string.IsNullOrWhiteSpace(NameUa))
            {
                return NameUa;
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(NameUa))
            {
                return NameUa;
            }

            if (!string.IsNullOrWhiteSpace(NameEn))
            {
                return NameEn;
            }
        }

        return RegionId;
    }

    /// <summary>
    /// Looks up a subgroup schedule by its identifier.
    /// </summary>
    /// <param name="groupId">Subgroup identifier (e.g. <c>1.1</c>).</param>
    /// <returns>The matching <see cref="GroupSchedule"/>, or <c>null</c> if not found.</returns>
    public GroupSchedule? GetGroup(string? groupId)
    {
        if (string.IsNullOrWhiteSpace(groupId))
        {
            return null;
        }

        return Groups.TryGetValue(groupId.Trim(), out var group) ? group : null;
    }
}
