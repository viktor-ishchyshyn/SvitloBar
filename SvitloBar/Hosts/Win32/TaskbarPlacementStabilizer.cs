namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Result of stabilizing a proposed taskbar widget position against transient rightward jumps.
/// </summary>
/// <param name="Bounds">Effective physical screen bounds to apply now.</param>
/// <param name="NeedsRecheckAfterDelay">
/// <c>true</c> while a rightward shift is intentionally deferred by hysteresis; caller should schedule
/// a follow-up shell recheck once the stabilization window elapses.
/// </param>
public readonly record struct StabilizedPlacementResult(PixelRect Bounds, bool NeedsRecheckAfterDelay);

/// <summary>
/// Prevents "dancing" and position-swapping with sibling taskbar widgets (such as <c>BatteryHub</c>)
/// during transient Windows 11 shell UI events (e.g., opening Quick Settings / Wi-Fi / Bluetooth / Volume).
/// Leftward collision avoidance, display/DPI changes, and own-width changes apply immediately,
/// while rightward moves into space recently occupied by a neighbor are held for a stabilization window
/// before committing.
/// </summary>
public sealed class TaskbarPlacementStabilizer
{
    /// <summary>Default stabilization delay before sliding right into a recently vacated neighbor slot.</summary>
    public static readonly TimeSpan DefaultRightShiftDelay = TimeSpan.FromMilliseconds(900);

    private const int RightShiftJitterTolerancePx = 2;

    private readonly TimeSpan _rightShiftDelay;

    private PixelRect? _committedBounds;
    private PixelRect _lastTaskbarRect;
    private DateTime? _pendingRightShiftSinceUtc;

    /// <summary>
    /// Initializes a new <see cref="TaskbarPlacementStabilizer"/> with an optional custom stabilization window.
    /// </summary>
    public TaskbarPlacementStabilizer(TimeSpan? rightShiftDelay = null)
    {
        _rightShiftDelay = rightShiftDelay ?? DefaultRightShiftDelay;
    }

    /// <summary>
    /// Resets tracked placement history (e.g., after <c>explorer.exe</c> restarts or widget detaches).
    /// </summary>
    public void Reset()
    {
        _committedBounds = null;
        _lastTaskbarRect = default;
        _pendingRightShiftSinceUtc = null;
    }

    /// <summary>
    /// Evaluates <paramref name="proposedBounds"/> against the last committed position and applies
    /// rightward-movement hysteresis so transient neighbor disappearances (or active Windows 11 Quick Settings /
    /// Start flyouts) never cause premature jumps.
    /// </summary>
    public StabilizedPlacementResult Stabilize(
        PixelRect proposedBounds,
        PixelRect taskbarRect,
        DateTime utcNow,
        int minLeftPaddingPx = 8,
        bool deferRightShiftWhileShellFlyoutOpen = false)
    {
        if (proposedBounds.IsEmpty)
        {
            return new StabilizedPlacementResult(proposedBounds, NeedsRecheckAfterDelay: false);
        }

        // First placement or display/DPI/taskbar geometry change commits immediately without hysteresis.
        if (_committedBounds is null || taskbarRect != _lastTaskbarRect)
        {
            _committedBounds = proposedBounds;
            _lastTaskbarRect = taskbarRect;
            _pendingRightShiftSinceUtc = null;
            return new StabilizedPlacementResult(proposedBounds, NeedsRecheckAfterDelay: false);
        }

        PixelRect committed = _committedBounds.Value;
        bool wantsMoveRight = proposedBounds.Right > committed.Right + RightShiftJitterTolerancePx;

        if (!wantsMoveRight)
        {
            // Staying put, resizing leftwards, or shifting left to avoid a growing/new neighbor: commit immediately.
            _pendingRightShiftSinceUtc = null;
            _committedBounds = proposedBounds;
            return new StabilizedPlacementResult(proposedBounds, NeedsRecheckAfterDelay: false);
        }

        // Rightward shift requested (e.g., a neighbor widget on our right disappeared or moved):
        // keep holding our current right edge while Quick Settings/Start is open or until the
        // stabilization window elapses continuously.
        if (deferRightShiftWhileShellFlyoutOpen)
        {
            _pendingRightShiftSinceUtc = utcNow;
        }
        else if (_pendingRightShiftSinceUtc is null)
        {
            _pendingRightShiftSinceUtc = utcNow;
        }
        else if ((utcNow - _pendingRightShiftSinceUtc.Value) >= _rightShiftDelay)
        {
            _pendingRightShiftSinceUtc = null;
            _committedBounds = proposedBounds;
            return new StabilizedPlacementResult(proposedBounds, NeedsRecheckAfterDelay: false);
        }

        int safeLeftMin = taskbarRect.Left + Math.Max(0, minLeftPaddingPx);
        int heldRight = Math.Min(committed.Right, taskbarRect.Right);
        int heldLeft = Math.Max(safeLeftMin, heldRight - proposedBounds.Width);
        var heldBounds = new PixelRect(
            heldLeft,
            proposedBounds.Top,
            heldLeft + proposedBounds.Width,
            proposedBounds.Bottom);

        return new StabilizedPlacementResult(heldBounds, NeedsRecheckAfterDelay: true);
    }
}
