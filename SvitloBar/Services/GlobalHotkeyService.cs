using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using SvitloBar.Core.Models;

namespace SvitloBar.Services;

/// <summary>Owns one optional system hotkey on the UI thread, independent of the active taskbar host.</summary>
internal sealed class GlobalHotkeyService(Action toggleFlyout) : IDisposable
{
    private const int HotkeyId = 1;
    private const int WmHotkey = 0x0312;
    private const uint Alt = 1, Control = 2, Shift = 4, NoRepeat = 0x4000;
    private HwndSource? _source;
    private FlyoutShortcut? _active;

    internal bool IsRegistered => _source is not null;

    public bool TryApply(FlyoutShortcut shortcut)
    {
        if (!shortcut.Enabled)
        {
            Release();
            return true;
        }

        if (!shortcut.IsValid()) return false;
        if (_active == shortcut) return true;

        uint modifiers = shortcut.Modifiers switch
        {
            FlyoutShortcut.ControlAlt => Control | Alt,
            FlyoutShortcut.ControlShift => Control | Shift,
            FlyoutShortcut.ControlAltShift => Control | Alt | Shift,
            _ => throw new ArgumentOutOfRangeException(nameof(shortcut))
        };

        // Keep the saved shortcut alive until Windows accepts the replacement on a separate HWND.
        HwndSource? candidate = null;
        try
        {
            candidate = new HwndSource(new HwndSourceParameters("SvitloBar_Hotkey")
            {
                ParentWindow = new IntPtr(-3), // HWND_MESSAGE
                WindowStyle = 0
            });
            candidate.AddHook(OnMessage);
            if (!RegisterHotKey(candidate.Handle, HotkeyId, modifiers | NoRepeat, shortcut.Key[0]))
            {
                Trace.TraceWarning("RegisterHotKey failed: {0}", Marshal.GetLastWin32Error());
                return false;
            }

            Release();
            _source = candidate;
            _active = shortcut;
            candidate = null;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Trace.TraceWarning("Cannot register the global shortcut: {0}", ex.Message);
            return false;
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam == HotkeyId && _source?.Handle == hwnd)
        {
            handled = true;
            toggleFlyout();
        }

        return IntPtr.Zero;
    }

    private void Release()
    {
        if (_source is not { } source) return;
        _source = null;
        _active = null;
        source.RemoveHook(OnMessage);
        _ = UnregisterHotKey(source.Handle, HotkeyId);
        source.Dispose();
    }

    public void Dispose() => Release();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
