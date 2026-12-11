namespace SvitloBar.Core.Models;

/// <summary>
/// Represents a user-configured location profile monitoring a specific region and subgroup.
/// </summary>
public sealed record LocationProfile
{
    /// <summary>
    /// Stable unique identifier for this profile.
    /// </summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Optional custom display label (e.g. "Home", "Friend").
    /// </summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// Canonical region slug (<c>cpu</c>), e.g. <c>lvivska-oblast</c>.
    /// </summary>
    public string RegionId { get; init; } = string.Empty;

    /// <summary>
    /// Subgroup identifier within the region, e.g. <c>1.1</c>.
    /// </summary>
    public string GroupId { get; init; } = string.Empty;

    /// <summary>
    /// Indicates whether this profile is the primary location displayed in full detail and on the taskbar host.
    /// </summary>
    public bool IsPrimary { get; init; }
}
