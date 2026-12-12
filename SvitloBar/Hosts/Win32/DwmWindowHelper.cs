using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Applies native Windows 11 Desktop Window Manager (DWM) visual attributes — dark mode,
/// rounded corners (<c>DWMWCP_ROUND</c>), and Acrylic system backdrop (<c>DWMSBT_TRANSIENTWINDOW</c>) —
/// with safe fallback detection on unsupported OS builds.
/// </summary>
public static class DwmWindowHelper
{
    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;

    private const int DwmwcpRound = 2;
    private const int DwmsbtTransientWindow = 3; // Windows 11 Acrylic

    /// <summary>
    /// Indicates whether the current OS is Windows 11 (build 22000 or later).
    /// </summary>
    public static bool IsWindows11 =>
        Environment.OSVersion.Version.Major > 10 ||
        (Environment.OSVersion.Version.Major == 10 && Environment.OSVersion.Version.Build >= 22000);

    /// <summary>
    /// Attempts to configure dark/light mode, rounded corners, and Windows 11 Acrylic backdrop on <paramref name="window"/>.
    /// Must be invoked once the window handle has been created (e.g. in <see cref="Window.OnSourceInitialized"/>).
    /// </summary>
    /// <param name="window">Target WPF window.</param>
    /// <param name="isDarkTheme"><c>true</c> for Windows 11 Dark Acrylic; <c>false</c> for Windows 11 Light Acrylic.</param>
    /// <returns>
    /// <c>true</c> if Windows 11 Acrylic backdrop (<c>DWMSBT_TRANSIENTWINDOW</c>) was accepted by DWM;
    /// otherwise <c>false</c>, signaling the caller to use the opaque/translucent fallback surface brush.
    /// </returns>
    public static bool TryApplyAcrylicBackdrop(Window window, bool isDarkTheme = true)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        // Configure dark or light titlebar / DWM Acrylic chrome rendering.
        ApplyImmersiveDarkMode(hwnd, isDarkTheme);

        // Request native Windows 11 rounded corners + soft system drop shadow.
        int cornerPreference = DwmwcpRound;
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPreference, sizeof(int));

        // Extend DWM glass frame across the entire client area so system backdrop shows through transparent WPF areas.
        var margins = new Margins(-1);
        _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } compositionTarget)
        {
            compositionTarget.BackgroundColor = Colors.Transparent;
        }

        // Windows 11 22H2+ (build 22621+) supports DWMWA_SYSTEMBACKDROP_TYPE.
        if (Environment.OSVersion.Version.Build < 22621)
        {
            return false;
        }

        int backdropType = DwmsbtTransientWindow;
        int hr = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropType, sizeof(int));
        return hr == 0;
    }

    /// <summary>
    /// Updates <c>DWMWA_USE_IMMERSIVE_DARK_MODE</c> live on an already-initialized window so Windows 11
    /// Acrylic immediately transitions between Dark and Light glass without recreating the window.
    /// </summary>
    public static void ApplyImmersiveDarkMode(Window window, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(window);

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ApplyImmersiveDarkMode(hwnd, isDarkTheme);
        }
    }

    private static void ApplyImmersiveDarkMode(IntPtr hwnd, bool isDarkTheme)
    {
        int darkMode = isDarkTheme ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkMode, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref darkMode, sizeof(int));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins(int all)
    {
        public int Left = all;
        public int Right = all;
        public int Top = all;
        public int Bottom = all;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);
}
