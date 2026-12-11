namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Physical pixel rectangle in Win32 screen or client coordinates.
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    /// <summary>Horizontal width in physical pixels.</summary>
    public int Width => Math.Max(0, Right - Left);

    /// <summary>Vertical height in physical pixels.</summary>
    public int Height => Math.Max(0, Bottom - Top);

    /// <summary>Indicates whether the rectangle has zero area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Computes the intersection of this rectangle with <paramref name="other"/>.</summary>
    public PixelRect Intersect(PixelRect other)
    {
        int left = Math.Max(Left, other.Left);
        int top = Math.Max(Top, other.Top);
        int right = Math.Min(Right, other.Right);
        int bottom = Math.Min(Bottom, other.Bottom);

        return right <= left || bottom <= top
            ? default
            : new PixelRect(left, top, right, bottom);
    }
}

/// <summary>
/// Windows 11 taskbar visual theme resolved from <c>SystemUsesLightTheme</c>.
/// </summary>
public enum TaskbarThemeMode
{
    /// <summary>Dark taskbar surface requiring light text and subtle white hover tint.</summary>
    Dark,

    /// <summary>Light taskbar surface requiring dark text and subtle light/translucent hover tint.</summary>
    Light
}

/// <summary>
/// Pure, platform-independent calculations for Windows 11 taskbar widget screen &amp; client coordinates,
/// sibling taskbar widget collision avoidance, auto-hide visibility, fullscreen monitor occlusion,
/// and taskbar light/dark theme detection.
/// </summary>
public static class TaskbarPlacementCalculator
{
    /// <summary>Minimum visible taskbar thickness (in physical pixels) to consider an auto-hidden taskbar expanded.</summary>
    public const int AutoHideVisibleThresholdPx = 6;

    /// <summary>
    /// Parses the <c>HKCU\...\Themes\Personalize\SystemUsesLightTheme</c> registry value into a <see cref="TaskbarThemeMode"/>.
    /// </summary>
    /// <param name="registryValue">Raw value returned by the Registry, or <c>null</c> if absent.</param>
    /// <returns><see cref="TaskbarThemeMode.Light"/> when value equals <c>1</c>; otherwise <see cref="TaskbarThemeMode.Dark"/>.</returns>
    public static TaskbarThemeMode ParseSystemUsesLightTheme(object? registryValue) => registryValue switch
    {
        int intVal => intVal == 1 ? TaskbarThemeMode.Light : TaskbarThemeMode.Dark,
        uint uintVal => uintVal == 1 ? TaskbarThemeMode.Light : TaskbarThemeMode.Dark,
        long longVal => longVal == 1 ? TaskbarThemeMode.Light : TaskbarThemeMode.Dark,
        bool boolVal => boolVal ? TaskbarThemeMode.Light : TaskbarThemeMode.Dark,
        _ => TaskbarThemeMode.Dark
    };

    /// <summary>
    /// Determines whether the taskbar is currently visible on its monitor (accounting for Windows auto-hide mode).
    /// </summary>
    public static bool IsTaskbarVisibleOnMonitor(
        PixelRect taskbarRect,
        PixelRect monitorRect,
        bool isAutoHide)
    {
        if (taskbarRect.IsEmpty || monitorRect.IsEmpty)
        {
            return false;
        }

        PixelRect visibleSlice = taskbarRect.Intersect(monitorRect);
        if (visibleSlice.IsEmpty)
        {
            return false;
        }

        if (!isAutoHide)
        {
            return true;
        }

        return visibleSlice.Width > AutoHideVisibleThresholdPx &&
               visibleSlice.Height > AutoHideVisibleThresholdPx;
    }

    /// <summary>
    /// Determines whether a foreground application window covers the entire target monitor (fullscreen video/game).
    /// </summary>
    public static bool IsRectCoveringMonitor(PixelRect windowRect, PixelRect monitorRect, int tolerancePx = 2)
    {
        if (windowRect.IsEmpty || monitorRect.IsEmpty)
        {
            return false;
        }

        return windowRect.Left <= monitorRect.Left + tolerancePx &&
               windowRect.Top <= monitorRect.Top + tolerancePx &&
               windowRect.Right >= monitorRect.Right - tolerancePx &&
               windowRect.Bottom >= monitorRect.Bottom - tolerancePx;
    }

    /// <summary>
    /// Computes the exact physical screen pixel bounds for placing the widget pill cleanly to the left
    /// of <paramref name="trayNotifyRect"/> (adjacent to the Windows 11 tray chevron), shifting further left
    /// whenever third-party child widgets in <paramref name="occupiedWidgetRects"/> occupy the right-of-center zone,
    /// and vertically centered inside <paramref name="taskbarRect"/>.
    /// </summary>
    /// <param name="taskbarRect">Bounds of <c>Shell_TrayWnd</c> in physical screen pixels.</param>
    /// <param name="trayNotifyRect">Bounds of <c>TrayNotifyWnd</c> in physical screen pixels.</param>
    /// <param name="widgetWidthPx">Desired widget width in physical pixels.</param>
    /// <param name="widgetHeightPx">Desired widget height in physical pixels.</param>
    /// <param name="gapFromTrayPx">Horizontal gap between adjacent taskbar widgets / tray edge in physical pixels.</param>
    /// <param name="minLeftPaddingPx">Minimum left inset from the taskbar left edge in physical pixels.</param>
    /// <param name="occupiedWidgetRects">Optional screen rectangles of visible third-party child widgets inside <c>Shell_TrayWnd</c>.</param>
    /// <returns>Computed physical screen pixel bounds, or <c>null</c> if taskbar geometry is invalid.</returns>
    public static PixelRect? CalculateWidgetBounds(
        PixelRect taskbarRect,
        PixelRect trayNotifyRect,
        int widgetWidthPx,
        int widgetHeightPx,
        int gapFromTrayPx = 6,
        int minLeftPaddingPx = 8,
        IReadOnlyList<PixelRect>? occupiedWidgetRects = null)
    {
        if (taskbarRect.IsEmpty || widgetWidthPx <= 0 || widgetHeightPx <= 0)
        {
            return null;
        }

        // Only horizontal (bottom/top) taskbars are supported for left-of-tray placement.
        if (taskbarRect.Width < taskbarRect.Height)
        {
            return null;
        }

        int safeGap = Math.Max(0, gapFromTrayPx);
        int safeLeftMin = taskbarRect.Left + Math.Max(0, minLeftPaddingPx);

        int effectiveHeight = Math.Min(widgetHeightPx, Math.Max(1, taskbarRect.Height - 4));
        int top = taskbarRect.Top + ((taskbarRect.Height - effectiveHeight) / 2);

        int trayBoundaryLeft = !trayNotifyRect.IsEmpty && trayNotifyRect.Left > taskbarRect.Left
            ? trayNotifyRect.Left
            : taskbarRect.Right;

        int anchorRight = trayBoundaryLeft - safeGap;
        int effectiveWidth = Math.Min(widgetWidthPx, Math.Max(1, anchorRight - safeLeftMin));
        int candidateLeft = Math.Max(safeLeftMin, anchorRight - effectiveWidth);

        if (occupiedWidgetRects is { Count: > 0 })
        {
            int taskbarCenterX = taskbarRect.Left + (taskbarRect.Width / 2);

            // Consider visible third-party widgets positioned in the right-of-center zone to the left of TrayNotifyWnd.
            var rightZoneObstacles = occupiedWidgetRects
                .Where(r =>
                    !r.IsEmpty &&
                    r.Bottom > taskbarRect.Top &&
                    r.Top < taskbarRect.Bottom &&
                    r.Right > taskbarCenterX &&
                    r.Left < trayBoundaryLeft)
                .OrderByDescending(r => r.Right)
                .ToArray();

            bool shifted = true;
            int guard = rightZoneObstacles.Length + 2;

            while (shifted && guard-- > 0)
            {
                shifted = false;
                int candidateRight = candidateLeft + effectiveWidth;

                foreach (var obstacle in rightZoneObstacles)
                {
                    // Anti-leapfrog collision rule:
                    // Shift left ONLY if the obstacle genuinely overlaps our candidate bounds horizontally
                    // OR sits between our candidate's left edge and TrayNotifyWnd (blocking our right side).
                    // Never shift left because of a widget that already sits strictly to our left without overlapping.
                    bool actuallyOverlaps =
                        obstacle.Right > candidateLeft &&
                        obstacle.Left < candidateRight;

                    bool sitsBetweenCandidateAndTray =
                        obstacle.Left >= candidateLeft &&
                        obstacle.Left < trayBoundaryLeft;

                    if (actuallyOverlaps || sitsBetweenCandidateAndTray)
                    {
                        int nextAnchorRight = obstacle.Left - safeGap;
                        if (nextAnchorRight < anchorRight)
                        {
                            anchorRight = nextAnchorRight;
                            effectiveWidth = Math.Min(widgetWidthPx, Math.Max(1, anchorRight - safeLeftMin));
                            candidateLeft = Math.Max(safeLeftMin, anchorRight - effectiveWidth);
                            shifted = true;
                            break;
                        }
                    }
                }
            }
        }

        return new PixelRect(candidateLeft, top, candidateLeft + effectiveWidth, top + effectiveHeight);
    }

    /// <summary>
    /// Converts physical screen pixel bounds into client coordinates relative to <paramref name="parentScreenRect"/>
    /// (<c>Shell_TrayWnd</c>) for positioning a <c>WS_CHILD</c> window via <c>SetWindowPos</c>.
    /// </summary>
    public static PixelRect ToClientRect(PixelRect screenBounds, PixelRect parentScreenRect) =>
        new(
            screenBounds.Left - parentScreenRect.Left,
            screenBounds.Top - parentScreenRect.Top,
            screenBounds.Right - parentScreenRect.Left,
            screenBounds.Bottom - parentScreenRect.Top);

    /// <summary>
    /// Computes recommended widget pill height in WPF DIPs proportional to the taskbar's height in DIPs.
    /// </summary>
    public static double CalculateRecommendedPillHeightDips(double taskbarHeightDips)
    {
        if (taskbarHeightDips <= 0)
        {
            return 38.0;
        }

        return Math.Clamp(Math.Round(taskbarHeightDips - 8.0), 28.0, 40.0);
    }
}
