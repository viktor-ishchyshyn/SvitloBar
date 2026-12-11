using SvitloBar.Core.Diff;
using SvitloBar.Core.Models;

namespace SvitloBar.Services;

/// <summary>
/// Result of a complete polling/refresh cycle including cached feed fallback and detected schedule diffs.
/// </summary>
/// <param name="FetchStatus">Underlying HTTP fetch outcome.</param>
/// <param name="Feed">Active <see cref="ScheduleFeed"/> after the cycle (retains cached feed when offline).</param>
/// <param name="Changes">Detected schedule changes scoped to watched user profiles.</param>
/// <param name="IsOffline">Indicates whether the refresh failed and the app is running on cached offline data.</param>
/// <param name="CheckedAtUtc">UTC timestamp when the refresh cycle completed.</param>
/// <param name="ErrorMessage">Error message if the fetch or parse failed; otherwise <c>null</c>.</param>
public sealed record FeedRefreshOutcome(
    FeedFetchStatus FetchStatus,
    ScheduleFeed? Feed,
    IReadOnlyList<ScheduleChangeEvent> Changes,
    bool IsOffline,
    DateTimeOffset CheckedAtUtc,
    string? ErrorMessage);
