using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Information about a visible third-party child widget discovered inside <c>Shell_TrayWnd</c> / <c>ReBarWindow32</c>.
/// </summary>
public readonly record struct ExternalTaskbarWidgetInfo(IntPtr Handle, uint ProcessId, PixelRect Rect);

/// <summary>
/// Snapshot of the Windows 11 primary taskbar shell state (handles, process IDs, geometry,
/// external child widgets, DPI scale, and light/dark theme).
/// </summary>
public sealed record TaskbarShellSnapshot(
    IntPtr TaskbarHandle,
    IntPtr TrayNotifyHandle,
    IntPtr RebarHandle,
    uint TaskbarProcessId,
    PixelRect TaskbarRect,
    PixelRect TrayNotifyRect,
    PixelRect MonitorRect,
    double DpiScale,
    TaskbarThemeMode Theme,
    IReadOnlyList<ExternalTaskbarWidgetInfo> ExternalWidgets)
{
    /// <summary>Physical screen rectangles of all discovered external taskbar child widgets.</summary>
    public IReadOnlyList<PixelRect> ExternalWidgetRects =>
        ExternalWidgets.Count == 0 ? Array.Empty<PixelRect>() : ExternalWidgets.Select(w => w.Rect).ToArray();

    /// <summary>Distinct owning process IDs of discovered external taskbar child widgets.</summary>
    public IReadOnlyList<uint> ExternalWidgetProcessIds =>
        ExternalWidgets.Count == 0
            ? Array.Empty<uint>()
            : ExternalWidgets.Select(w => w.ProcessId).Where(pid => pid != 0).Distinct().ToArray();
}

/// <summary>
/// Win32 shell interop helper for discovering the Windows 11 taskbar (<c>Shell_TrayWnd</c> / <c>TrayNotifyWnd</c>),
/// enumerating third-party taskbar child widgets and their PIDs, scoping <c>SetWinEventHook</c> strictly to
/// <c>explorer.exe</c> and detected neighbor widget processes, reading taskbar light/dark theme,
/// querying screen/cursor coordinates, and handling <c>explorer.exe</c> restarts (<c>TaskbarCreated</c>).
/// </summary>
public static class TaskbarInterop
{
    public const int WmSettingChange = 0x001A;
    public const int WmDisplayChange = 0x007E;
    public const int WmDpiChanged = 0x02E0;

    public const uint EventObjectCreate = 0x8000;
    public const uint EventObjectDestroy = 0x8001;
    public const uint EventObjectShow = 0x8002;
    public const uint EventObjectHide = 0x8003;
    public const uint EventObjectReorder = 0x8004;
    public const uint EventObjectLocationChange = 0x800B;
    public const uint EventObjectParentChange = 0x800F;

    public const int ObjIdWindow = 0;

    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;
    private const uint MonitorDefaultToNearest = 2;

    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string SystemUsesLightThemeValueName = "SystemUsesLightTheme";

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static readonly HashSet<string> ShellFlyoutForegroundClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",
        "ControlCenter",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Xaml_WindowedPopupClass"
    };

    private static readonly HashSet<string> ShellFlyoutProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShellHost.exe",
        "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe",
        "SearchHost.exe"
    };

    private static readonly HashSet<string> StandardTaskbarSystemClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "TrayNotifyWnd",
        "ReBarWindow32",
        "MSTaskSwWClass",
        "MSTaskListWClass",
        "Start",
        "TaskbarFrame",
        "Taskbar.TaskListThumbnailWnd",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Windows.UI.Input.InputSite.WindowClass",
        "Windows.UI.Core.CoreWindow",
        "DesktopWindowXamlSource",
        "Xaml_WindowedPopupClass",
        "ControlCenter",
        "ApplicationFrameWindow",
        "Shell_InputSwitchTopLevelWindow",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "TaskListThumbnailWnd",
        "InputIndicatorButton",
        "TrayShowDesktopButtonWClass",
        "TrayClockWClass",
        "TrayButton",
        "ToolbarWindow32",
        "SysPager",
        "Button"
    };

    /// <summary>
    /// Delegate signature for Win32 <c>SetWinEventHook</c> callbacks.
    /// </summary>
    public delegate void WinEventProc(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    /// <summary>
    /// Registers the shell broadcast message sent whenever <c>explorer.exe</c> recreates the taskbar.
    /// </summary>
    public static int RegisterTaskbarCreatedMessage() => (int)RegisterWindowMessage("TaskbarCreated");

    /// <summary>
    /// Queries the current Windows 11 taskbar geometry, <c>explorer.exe</c> PID, external child widget bounds/PIDs,
    /// DPI scale, and theme. Returns <c>null</c> if <c>Shell_TrayWnd</c> is unavailable.
    /// </summary>
    /// <param name="excludeWidgetHwnd">Optional handle of SvitloBar's own widget window to exclude from external widget enumeration.</param>
    public static TaskbarShellSnapshot? TryCaptureShellSnapshot(IntPtr excludeWidgetHwnd = default)
    {
        IntPtr taskbarHwnd = FindWindow("Shell_TrayWnd", null);
        if (taskbarHwnd == IntPtr.Zero || !IsWindowVisible(taskbarHwnd))
        {
            return null;
        }

        if (!GetWindowRect(taskbarHwnd, out NativeRect rawTaskbarRect))
        {
            return null;
        }

        PixelRect taskbarRect = rawTaskbarRect.ToPixelRect();
        if (taskbarRect.IsEmpty)
        {
            return null;
        }

        if (GetWindowThreadProcessId(taskbarHwnd, out uint taskbarPid) == 0)
        {
            return null;
        }

        IntPtr trayNotifyHwnd = FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        PixelRect trayNotifyRect = trayNotifyHwnd != IntPtr.Zero && GetWindowRect(trayNotifyHwnd, out NativeRect rawTrayRect)
            ? rawTrayRect.ToPixelRect()
            : default;

        IntPtr rebarHwnd = FindWindowEx(taskbarHwnd, IntPtr.Zero, "ReBarWindow32", null);

        PixelRect monitorRect = GetMonitorBounds(taskbarHwnd);
        double dpiScale = GetWindowDpiScale(taskbarHwnd);
        TaskbarThemeMode theme = ReadTaskbarTheme();

        IReadOnlyList<ExternalTaskbarWidgetInfo> externalWidgets = EnumerateExternalTaskbarWidgets(
            taskbarHwnd,
            trayNotifyHwnd,
            rebarHwnd,
            taskbarRect,
            excludeWidgetHwnd);

        return new TaskbarShellSnapshot(
            taskbarHwnd,
            trayNotifyHwnd,
            rebarHwnd,
            taskbarPid,
            taskbarRect,
            trayNotifyRect,
            monitorRect,
            dpiScale,
            theme,
            externalWidgets);
    }

    /// <summary>
    /// Installs a process-scoped <c>SetWinEventHook</c> (never global across all processes) for
    /// <paramref name="processId"/> over the inclusive event range [<paramref name="eventMin"/>, <paramref name="eventMax"/>].
    /// </summary>
    public static IntPtr InstallProcessWinEventHook(
        uint eventMin,
        uint eventMax,
        uint processId,
        WinEventProc callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        if (processId == 0)
        {
            return IntPtr.Zero;
        }

        return SetWinEventHook(
            eventMin,
            eventMax,
            IntPtr.Zero,
            callback,
            processId,
            0,
            WinEventOutOfContext | WinEventSkipOwnProcess);
    }

    /// <summary>
    /// Safely removes a previously installed WinEvent hook handle.
    /// </summary>
    public static bool UninstallWinEventHook(IntPtr hookHandle) =>
        hookHandle == IntPtr.Zero || UnhookWinEvent(hookHandle);

    /// <summary>
    /// Returns <c>true</c> while a Windows 11 taskbar shell flyout (Quick Settings / Wi-Fi / Bluetooth,
    /// Notification Center, Start menu, Search, or tray overflow popup) is currently the foreground window,
    /// so rightward widget repositioning waits until the shell UI settles.
    /// </summary>
    public static bool IsShellFlyoutActive()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        string className = GetWindowClassName(fg);
        string processName = GetWindowProcessFileName(fg);
        return IsShellFlyoutWindow(className, processName);
    }

    /// <summary>
    /// Pure classification helper determining whether a foreground window class/process belongs to
    /// Windows 11 Quick Settings, Notification Center, Start, Search, or Tray Overflow.
    /// </summary>
    public static bool IsShellFlyoutWindow(string? className, string? processFileName)
    {
        if (!string.IsNullOrEmpty(className) && ShellFlyoutForegroundClasses.Contains(className))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(processFileName) && ShellFlyoutProcessNames.Contains(processFileName))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="hwnd"/> still exists as a valid child window of
    /// <paramref name="shellTrayWnd"/> or <paramref name="rebarWnd"/> (even while temporarily hidden).
    /// </summary>
    public static bool IsTaskbarChildStillAlive(IntPtr hwnd, IntPtr shellTrayWnd, IntPtr rebarWnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            return false;
        }

        IntPtr parent = GetParent(hwnd);
        return (shellTrayWnd != IntPtr.Zero && parent == shellTrayWnd) ||
               (rebarWnd != IntPtr.Zero && parent == rebarWnd);
    }

    /// <summary>
    /// Returns the parent window handle of <paramref name="hwnd"/>, or <see cref="IntPtr.Zero"/> if none.
    /// </summary>
    public static IntPtr GetParentWindow(IntPtr hwnd) =>
        hwnd == IntPtr.Zero ? IntPtr.Zero : GetParent(hwnd);

    /// <summary>
    /// Returns <c>true</c> if <paramref name="hwnd"/> is a currently valid Win32 window handle.
    /// </summary>
    public static bool IsWindowHandleValid(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && IsWindow(hwnd);

    /// <summary>
    /// Returns the screen bounding rectangle of <paramref name="hwnd"/> in physical pixels.
    /// </summary>
    public static bool TryGetWindowRect(IntPtr hwnd, out PixelRect rect)
    {
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out NativeRect nativeRect))
        {
            rect = nativeRect.ToPixelRect();
            return !rect.IsEmpty;
        }

        rect = default;
        return false;
    }

    /// <summary>
    /// Returns the current mouse cursor position in physical screen pixels.
    /// </summary>
    public static bool TryGetCursorPos(out int x, out int y)
    {
        if (GetCursorPos(out NativePoint pt))
        {
            x = pt.X;
            y = pt.Y;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if the current cursor position lies within the screen bounds of <paramref name="hwnd"/>.
    /// </summary>
    public static bool IsCursorInsideWindow(IntPtr hwnd)
    {
        if (!TryGetWindowRect(hwnd, out PixelRect rect) || !TryGetCursorPos(out int x, out int y))
        {
            return false;
        }

        return x >= rect.Left && x < rect.Right && y >= rect.Top && y < rect.Bottom;
    }

    /// <summary>
    /// Reads the Windows taskbar light/dark theme from <c>HKCU\...\Themes\Personalize\SystemUsesLightTheme</c>.
    /// </summary>
    public static TaskbarThemeMode ReadTaskbarTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath, writable: false);
            object? raw = key?.GetValue(SystemUsesLightThemeValueName);
            return TaskbarPlacementCalculator.ParseSystemUsesLightTheme(raw);
        }
        catch
        {
            return TaskbarThemeMode.Dark;
        }
    }

    /// <summary>
    /// Enumerates visible third-party child widgets directly attached to <c>Shell_TrayWnd</c> or <c>ReBarWindow32</c>,
    /// returning their HWND, owning process ID, and screen rectangle while excluding Windows 11 shell / Quick Settings overlays.
    /// </summary>
    public static IReadOnlyList<ExternalTaskbarWidgetInfo> EnumerateExternalTaskbarWidgets(
        IntPtr shellTrayWnd,
        IntPtr trayNotifyWnd,
        IntPtr rebarWnd,
        PixelRect taskbarRect,
        IntPtr excludeWidgetHwnd)
    {
        if (shellTrayWnd == IntPtr.Zero || taskbarRect.IsEmpty)
        {
            return Array.Empty<ExternalTaskbarWidgetInfo>();
        }

        var widgets = new List<ExternalTaskbarWidgetInfo>();
        int maxPlausibleWidgetWidth = (int)(taskbarRect.Width * 0.45);
        uint ownPid = (uint)Environment.ProcessId;

        bool Callback(IntPtr childHwnd, IntPtr lParam)
        {
            if (childHwnd == IntPtr.Zero || childHwnd == excludeWidgetHwnd)
            {
                return true;
            }

            if (!IsWindowVisible(childHwnd))
            {
                return true;
            }

            // Only direct children of Shell_TrayWnd or ReBarWindow32 represent sibling taskbar widgets;
            // nested sub-controls inside DesktopWindowContentBridge/TrayNotifyWnd are internal OS plumbing.
            IntPtr parent = GetParent(childHwnd);
            if (parent != shellTrayWnd && (rebarWnd == IntPtr.Zero || parent != rebarWnd))
            {
                return true;
            }

            if (trayNotifyWnd != IntPtr.Zero && childHwnd == trayNotifyWnd)
            {
                return true;
            }

            _ = GetWindowThreadProcessId(childHwnd, out uint childPid);
            if (childPid == ownPid)
            {
                return true;
            }

            string className = GetWindowClassName(childHwnd);
            if (StandardTaskbarSystemClasses.Contains(className))
            {
                return true;
            }

            if (GetWindowRect(childHwnd, out NativeRect nativeRect))
            {
                PixelRect rect = nativeRect.ToPixelRect();
                if (!rect.IsEmpty && rect.Width < maxPlausibleWidgetWidth)
                {
                    widgets.Add(new ExternalTaskbarWidgetInfo(childHwnd, childPid, rect));
                }
            }

            return true;
        }

        EnumChildProc proc = Callback;
        _ = EnumChildWindows(shellTrayWnd, proc, IntPtr.Zero);
        GC.KeepAlive(proc);

        return widgets;
    }

    private static PixelRect GetMonitorBounds(IntPtr hwnd)
    {
        IntPtr hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (hMonitor != IntPtr.Zero)
        {
            var info = new MonitorInfo { CbSize = (uint)Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                return info.RcMonitor.ToPixelRect();
            }
        }

        return default;
    }

    // Both status hosts report screen DIPs relative to the primary taskbar.
    internal static System.Windows.Forms.Screen ScreenFromAnchor(System.Windows.Rect? anchor)
    {
        if (anchor is not { Width: > 0 } bounds)
        {
            return System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        }

        double scale = GetWindowDpiScale(FindWindow("Shell_TrayWnd", null));
        var pixels = new System.Drawing.Rectangle(
            (int)Math.Round(bounds.Left * scale), (int)Math.Round(bounds.Top * scale),
            Math.Max(1, (int)Math.Round(bounds.Width * scale)), Math.Max(1, (int)Math.Round(bounds.Height * scale)));
        return System.Windows.Forms.Screen.FromRectangle(pixels);
    }

    private static double GetWindowDpiScale(IntPtr hwnd)
    {
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi >= 96)
            {
                return dpi / 96.0;
            }
        }
        catch
        {
            // Fall back to 100% scale if GetDpiForWindow is unavailable.
        }

        return 1.0;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    private static string GetWindowProcessFileName(IntPtr hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return string.Empty;
        }

        IntPtr hProcess = OpenProcess(ProcessQueryLimitedInformation, inheritHandle: false, pid);
        if (hProcess == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var buffer = new StringBuilder(260);
            int size = buffer.Capacity;
            if (QueryFullProcessImageName(hProcess, 0, buffer, ref size) && size > 0)
            {
                string fullPath = buffer.ToString(0, size);
                int lastSlash = fullPath.LastIndexOf('\\');
                return lastSlash >= 0 && lastSlash + 1 < fullPath.Length
                    ? fullPath[(lastSlash + 1)..]
                    : fullPath;
            }
        }
        catch
        {
            // Ignore restricted process queries.
        }
        finally
        {
            _ = CloseHandle(hProcess);
        }

        return string.Empty;
    }

    private delegate bool EnumChildProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public PixelRect ToPixelRect() => new(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint CbSize;
        public NativeRect RcMonitor;
        public NativeRect RcWork;
        public uint DwFlags;
    }

    // Consult this only after a failed render. A valid HWND may outlive an interactive desktop.
    internal static bool IsDesktopTemporarilyUnavailable() =>
        SHQueryUserNotificationState(out var state) == 0 &&
        state is UserNotificationState.NotPresent or UserNotificationState.Busy or UserNotificationState.FullscreenDirect3D;

    private enum UserNotificationState
    {
        NotPresent = 1,
        Busy = 2,
        FullscreenDirect3D = 3
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHQueryUserNotificationState(out UserNotificationState state);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventProc lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
}
