using System.Drawing;
using System.Runtime.InteropServices;
using SvitloBar.Core.Models;

namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Pure native Win32 child layered window (<c>WS_CHILD | WS_CLIPSIBLINGS</c>,
/// <c>WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW</c>) parented directly inside
/// Windows 11's <c>Shell_TrayWnd</c> and painted on-demand via <c>UpdateLayeredWindow</c>.
/// Eliminates any permanently resident WPF window on the taskbar, inherits taskbar Z-order,
/// virtual desktop switching, auto-hide, and fullscreen hiding natively without flicker,
/// and performs zero redraws while idle.
/// </summary>
internal sealed class NativeTaskbarWidgetWindow : IDisposable
{
    private const int GwlStyle = -16;

    private const uint WsChild = 0x40000000;
    private const uint WsPopup = 0x80000000;
    private const uint WsClipSiblings = 0x04000000;

    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExNoActivate = 0x08000000;

    private const uint WmDestroy = 0x0002;
    private const uint WmCancelMode = 0x001F;
    private const uint WmSetCursor = 0x0020;
    private const uint WmMouseActivate = 0x0021;
    private const uint WmContextMenu = 0x007B;
    private const uint WmNcHitTest = 0x0084;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonDown = 0x0204;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmMouseLeave = 0x02A3;

    private const int HtClient = 1;
    private const int MaNoActivate = 3;
    private const int IdcHand = 32649;

    private const uint TmeLeave = 0x00000002;
    private const uint UlwAlpha = 0x00000002;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint GwHwndPrev = 3;

    private static readonly IntPtr HwndTop = IntPtr.Zero;
    private static readonly TimeSpan ClickDebounce = TimeSpan.FromMilliseconds(220);

    private static int _classSequence;

    private readonly System.Windows.Threading.Dispatcher _owner = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private readonly string _className;
    private readonly IntPtr _hInstance;
    private readonly IntPtr _handCursor;
    private readonly WndProcDelegate _wndProcDelegate; // Rooted for full lifetime of the Win32 window class.

    private IntPtr _hwnd;
    private IntPtr _parentTaskbarHwnd;
    private bool _classRegistered;
    private bool _isHovered;
    private bool _isPressed;
    private bool _hasRendered;
    private bool _hasPositioned;
    private RenderStateKey _lastRenderKey;
    private PixelRect _lastClientBounds;
    private DateTime _lastLeftClickUtc = DateTime.MinValue;
    private bool _disposed;
    private readonly DispatcherCleanup _cleanup;

    // Cached current visual inputs so mouse hover/press transitions can repaint immediately without re-querying shell.
    private PowerStatus _currentStatus = PowerStatus.Unknown;
    private string _currentText = string.Empty;
    private bool _currentOffline;
    private TaskbarThemeMode _currentTheme = TaskbarThemeMode.Dark;
    private double _currentDpiScale = 1.0;

    /// <summary>Win32 window handle of this native child widget, or <see cref="IntPtr.Zero"/> if detached/destroyed.</summary>
    public IntPtr Handle => _hwnd;

    /// <summary>Current <c>Shell_TrayWnd</c> handle this child widget is attached to.</summary>
    public IntPtr ParentTaskbarHandle => _parentTaskbarHwnd;

    /// <summary>Indicates whether the native child HWND is still valid and parented to <c>Shell_TrayWnd</c>.</summary>
    public bool IsAttached =>
        !_disposed &&
        _hwnd != IntPtr.Zero &&
        _parentTaskbarHwnd != IntPtr.Zero &&
        TaskbarInterop.IsWindowHandleValid(_hwnd) &&
        GetParent(_hwnd) == _parentTaskbarHwnd;

    /// <summary>Raised when the pointer enters the widget pill.</summary>
    public event EventHandler? HoverEntered;

    /// <summary>Raised when the pointer leaves the widget pill.</summary>
    public event EventHandler? HoverLeft;

    /// <summary>Raised on debounced left mouse click.</summary>
    public event EventHandler? LeftClicked;

    /// <summary>Raised on right mouse click.</summary>
    public event EventHandler? RightClicked;

    public NativeTaskbarWidgetWindow()
    {
        _className = $"SvitloBar_TaskbarWidget_{Interlocked.Increment(ref _classSequence)}";
        _hInstance = GetModuleHandle(null);
        _handCursor = LoadCursor(IntPtr.Zero, new IntPtr(IdcHand));
        _wndProcDelegate = WndProc;
        _cleanup = new DispatcherCleanup(_owner, DisposeCore);
    }

    /// <summary>
    /// Registers the Win32 window class and creates a <c>WS_CHILD | WS_CLIPSIBLINGS</c> +
    /// <c>WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW</c> child window attached directly to
    /// <paramref name="shellTrayWnd"/>, verifying <c>GetParent(hwnd) == shellTrayWnd</c>.
    /// Throws <see cref="InvalidOperationException"/> if attachment fails so caller can fall back safely.
    /// </summary>
    public void AttachToTaskbar(IntPtr shellTrayWnd, PixelRect initialClientBounds)
    {
        _owner.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (shellTrayWnd == IntPtr.Zero || !TaskbarInterop.IsWindowHandleValid(shellTrayWnd))
        {
            throw new InvalidOperationException("Target Shell_TrayWnd handle is invalid.");
        }

        DestroyChildWindowOnly();
        EnsureClassRegistered();

        int width = Math.Max(16, initialClientBounds.Width);
        int height = Math.Max(16, initialClientBounds.Height);

        IntPtr hwnd = CreateWindowEx(
            dwExStyle: WsExLayered | WsExNoActivate | WsExToolWindow,
            lpClassName: _className,
            lpWindowName: string.Empty,
            dwStyle: WsChild | WsClipSiblings,
            x: initialClientBounds.Left,
            y: initialClientBounds.Top,
            nWidth: width,
            nHeight: height,
            hWndParent: shellTrayWnd,
            hMenu: IntPtr.Zero,
            hInstance: _hInstance,
            lpParam: IntPtr.Zero);

        if (hwnd == IntPtr.Zero)
        {
            // Fallback creation path: create WS_POPUP layered window, switch style to WS_CHILD, and SetParent.
            hwnd = CreateWindowEx(
                dwExStyle: WsExLayered | WsExNoActivate | WsExToolWindow,
                lpClassName: _className,
                lpWindowName: string.Empty,
                dwStyle: WsPopup | WsClipSiblings,
                x: 0,
                y: 0,
                nWidth: width,
                nHeight: height,
                hWndParent: IntPtr.Zero,
                hMenu: IntPtr.Zero,
                hInstance: _hInstance,
                lpParam: IntPtr.Zero);

            if (hwnd != IntPtr.Zero)
            {
                long style = GetWindowLongPtrCompat(hwnd, GwlStyle).ToInt64();
                long childStyle = (style & ~WsPopup) | WsChild | WsClipSiblings;
                _ = SetWindowLongPtrCompat(hwnd, GwlStyle, new IntPtr(childStyle));
                _ = SetParent(hwnd, shellTrayWnd);
            }
        }
        else if (GetParent(hwnd) != shellTrayWnd)
        {
            _ = SetParent(hwnd, shellTrayWnd);
        }

        if (hwnd == IntPtr.Zero || GetParent(hwnd) != shellTrayWnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                _ = SetParent(hwnd, IntPtr.Zero);
                if (!DestroyWindow(hwnd))
                {
                    System.Diagnostics.Trace.TraceWarning("Failed to destroy widget: {0}", Marshal.GetLastWin32Error());
                }
            }

            throw new InvalidOperationException("Failed to attach native WS_CHILD layered widget to Shell_TrayWnd.");
        }

        _hwnd = hwnd;
        _parentTaskbarHwnd = shellTrayWnd;
        _isHovered = false;
        _isPressed = false;
        _hasRendered = false;
        _hasPositioned = false;
        _lastClientBounds = initialClientBounds;
    }

    /// <summary>
    /// Updates the widget's content, theme, and position in <c>Shell_TrayWnd</c> client coordinates.
    /// Calls <c>UpdateLayeredWindow</c> strictly when visual inputs or dimensions actually changed (0 idle redraws).
    /// </summary>
    /// <returns><c>true</c> if the window is healthy and rendered; <c>false</c> if <c>UpdateLayeredWindow</c> failed.</returns>
    public bool RenderAndPosition(
        PowerStatus status,
        string compactText,
        bool isOffline,
        TaskbarThemeMode theme,
        PixelRect clientBounds,
        double dpiScale,
        bool forceRedraw = false)
    {
        if (!IsAttached || clientBounds.IsEmpty)
        {
            return false;
        }

        _currentStatus = status;
        _currentText = compactText ?? string.Empty;
        _currentOffline = isOffline;
        _currentTheme = theme;
        _currentDpiScale = dpiScale > 0 ? dpiScale : 1.0;

        bool boundsChanged = !_hasPositioned || clientBounds != _lastClientBounds;

        bool renderedOk = RenderCurrentStateIfChanged(clientBounds, forceRedraw);
        if (!renderedOk)
        {
            return false;
        }

        if (boundsChanged || forceRedraw)
        {
            _hasPositioned = SetWindowPos(
                _hwnd,
                HwndTop,
                clientBounds.Left,
                clientBounds.Top,
                clientBounds.Width,
                clientBounds.Height,
                SwpNoActivate | SwpShowWindow);
            if (!_hasPositioned)
            {
                return false;
            }

            _lastClientBounds = clientBounds;
        }
        else
        {
            return EnsureTopChildZOrder();
        }

        return true;
    }

    /// <summary>
    /// Ensures this child widget remains above <c>DesktopWindowContentBridge</c> among <c>Shell_TrayWnd</c>'s
    /// direct children without triggering any repaint or resize.
    /// </summary>
    private bool EnsureTopChildZOrder() =>
        IsAttached && (GetWindow(_hwnd, GwHwndPrev) == IntPtr.Zero ||
            SetWindowPos(_hwnd, HwndTop, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate));

    /// <summary>
    /// Returns the widget's live physical screen rectangle via <c>GetWindowRect</c>.
    /// </summary>
    public bool TryGetScreenRect(out PixelRect rect)
    {
        if (IsAttached)
        {
            return TaskbarInterop.TryGetWindowRect(_hwnd, out rect);
        }

        rect = default;
        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if the current pointer lies inside the widget's physical screen rectangle.
    /// </summary>
    public bool IsCursorInside() => IsAttached && TaskbarInterop.IsCursorInsideWindow(_hwnd);

    /// <inheritdoc />
    public void Dispose() => _cleanup.Dispose();

    private void DisposeCore()
    {
        _disposed = true;
        DestroyChildWindowOnly();

        if (_classRegistered)
        {
            _classRegistered = !UnregisterClass(_className, _hInstance);
            if (_classRegistered)
            {
                System.Diagnostics.Trace.TraceWarning("Failed to unregister widget class: {0}", Marshal.GetLastWin32Error());
            }
        }
    }

    private bool RenderCurrentStateIfChanged(PixelRect clientBounds, bool forceRedraw)
    {
        if (!IsAttached || clientBounds.IsEmpty)
        {
            return false;
        }

        var nextKey = new RenderStateKey(
            _currentStatus,
            _currentText,
            _currentOffline,
            _currentTheme,
            _isHovered,
            _isPressed,
            clientBounds.Width,
            clientBounds.Height,
            (int)Math.Round(_currentDpiScale * 1000.0));

        if (!forceRedraw && _hasRendered && nextKey == _lastRenderKey)
        {
            return true;
        }

        using Bitmap bitmap = TaskbarWidgetRenderer.RenderWidgetBitmap(
            _currentStatus,
            _currentText,
            _currentOffline,
            _currentTheme,
            _isHovered,
            _isPressed,
            clientBounds.Width,
            clientBounds.Height,
            _currentDpiScale);

        if (!PushLayeredBitmap(bitmap, clientBounds))
        {
            return false;
        }

        _lastRenderKey = nextKey;
        _hasRendered = true;
        return true;
    }

    private bool PushLayeredBitmap(Bitmap bitmap, PixelRect clientBounds)
    {
        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return false;
            }

            memDc = CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
            {
                return false;
            }

            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            if (hBitmap == IntPtr.Zero)
            {
                return false;
            }

            oldBitmap = SelectObject(memDc, hBitmap);
            if (oldBitmap == IntPtr.Zero)
            {
                return false;
            }

            var dstPoint = new NativePoint { X = clientBounds.Left, Y = clientBounds.Top };
            var size = new NativeSize { Cx = bitmap.Width, Cy = bitmap.Height };
            var srcPoint = new NativePoint { X = 0, Y = 0 };
            var blend = new BlendFunction
            {
                BlendOp = AcSrcOver,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha
            };

            return UpdateLayeredWindow(
                _hwnd,
                screenDc,
                ref dstPoint,
                ref size,
                memDc,
                ref srcPoint,
                0,
                ref blend,
                UlwAlpha);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && SelectObject(memDc, oldBitmap) == IntPtr.Zero)
            {
                System.Diagnostics.Trace.TraceWarning("Failed to restore the original DC bitmap.");
            }

            // Deleting the memory DC first also releases its selection on restoration failure.
            if (memDc != IntPtr.Zero && !DeleteDC(memDc))
            {
                System.Diagnostics.Trace.TraceWarning("DeleteDC failed.");
            }

            if (hBitmap != IntPtr.Zero && !DeleteObject(hBitmap))
            {
                System.Diagnostics.Trace.TraceWarning("DeleteObject failed for the widget bitmap.");
            }

            if (screenDc != IntPtr.Zero)
            {
                _ = ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    private void EnsureClassRegistered()
    {
        if (_classRegistered)
        {
            return;
        }

        var wndClass = new WndClassEx
        {
            CbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            Style = 0,
            LpfnWndProc = _wndProcDelegate,
            CbClsExtra = 0,
            CbWndExtra = 0,
            HInstance = _hInstance,
            HIcon = IntPtr.Zero,
            HCursor = _handCursor,
            HbrBackground = IntPtr.Zero,
            LpszMenuName = null,
            LpszClassName = _className,
            HIconSm = IntPtr.Zero
        };

        ushort atom = RegisterClassEx(ref wndClass);
        if (atom == 0)
        {
            int err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"RegisterClassEx failed for native taskbar widget (Win32 error {err}).");
        }

        _classRegistered = true;
    }

    private void DestroyChildWindowOnly()
    {
        IntPtr hwnd = _hwnd;
        _hwnd = IntPtr.Zero;
        _parentTaskbarHwnd = IntPtr.Zero;
        _hasRendered = false;
        _hasPositioned = false;
        _isHovered = false;
        _isPressed = false;

        if (hwnd != IntPtr.Zero && TaskbarInterop.IsWindowHandleValid(hwnd))
        {
            _ = SetParent(hwnd, IntPtr.Zero);
            if (!DestroyWindow(hwnd))
            {
                System.Diagnostics.Trace.TraceWarning("Failed to destroy widget: {0}", Marshal.GetLastWin32Error());
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WmNcHitTest:
                    // Treat the entire pill rectangle (including transparent padding) as client hit area
                    // so hover tracking never jitters between icon and text pixels.
                    return new IntPtr(HtClient);

                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);

                case WmSetCursor:
                    if (_handCursor != IntPtr.Zero)
                    {
                        _ = SetCursor(_handCursor);
                        return new IntPtr(1);
                    }
                    break;

                case WmMouseMove:
                    if (!_isHovered)
                    {
                        _isHovered = true;
                        RequestMouseLeaveTracking(hwnd);
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                        HoverEntered?.Invoke(this, EventArgs.Empty);
                    }
                    return IntPtr.Zero;

                case WmMouseLeave:
                    if (_isHovered || _isPressed)
                    {
                        _isHovered = false;
                        _isPressed = false;
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                        HoverLeft?.Invoke(this, EventArgs.Empty);
                    }
                    return IntPtr.Zero;

                case WmContextMenu:
                    // Swallow WM_CONTEXTMENU so it never bubbles up to Shell_TrayWnd (which would
                    // activate the Windows taskbar and immediately dismiss our own WPF ContextMenu).
                    return IntPtr.Zero;

                case WmCancelMode:
                    if (_isPressed)
                    {
                        _isPressed = false;
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                    }
                    return IntPtr.Zero;

                case WmLButtonDown:
                    if (!_isPressed)
                    {
                        _isPressed = true;
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                    }
                    return IntPtr.Zero;

                case WmLButtonUp:
                    if (_isPressed)
                    {
                        _isPressed = false;
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                    }

                    DateTime now = DateTime.UtcNow;
                    if ((now - _lastLeftClickUtc) >= ClickDebounce)
                    {
                        _lastLeftClickUtc = now;
                        LeftClicked?.Invoke(this, EventArgs.Empty);
                    }
                    return IntPtr.Zero;

                case WmRButtonDown:
                    // Swallow WM_RBUTTONDOWN so DefWindowProc does not forward it to Shell_TrayWnd.
                    return IntPtr.Zero;

                case WmRButtonUp:
                    if (_isPressed)
                    {
                        _isPressed = false;
                        _ = RenderCurrentStateIfChanged(_lastClientBounds, forceRedraw: false);
                    }

                    RightClicked?.Invoke(this, EventArgs.Empty);
                    return IntPtr.Zero;

                case WmDestroy:
                    if (_hwnd == hwnd)
                    {
                        _hwnd = IntPtr.Zero;
                        _parentTaskbarHwnd = IntPtr.Zero;
                        _hasRendered = false;
                        _hasPositioned = false;
                    }
                    break;
            }
        }
        catch
        {
            // Never let a managed exception unwind across a native Win32 WndProc callback boundary.
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static void RequestMouseLeaveTracking(IntPtr hwnd)
    {
        var tme = new TrackMouseEventStruct
        {
            CbSize = (uint)Marshal.SizeOf<TrackMouseEventStruct>(),
            DwFlags = TmeLeave,
            HwndTrack = hwnd,
            DwHoverTime = 0
        };
        _ = TrackMouseEvent(ref tme);
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hwnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, nIndex) : new IntPtr(GetWindowLong32(hwnd, nIndex));

    private static IntPtr SetWindowLongPtrCompat(IntPtr hwnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hwnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hwnd, nIndex, dwNewLong.ToInt32()));

    private readonly record struct RenderStateKey(
        PowerStatus Status,
        string CompactText,
        bool IsOffline,
        TaskbarThemeMode Theme,
        bool IsHovered,
        bool IsPressed,
        int Width,
        int Height,
        int DpiMilli);

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint CbSize;
        public uint Style;
        public WndProcDelegate LpfnWndProc;
        public int CbClsExtra;
        public int CbWndExtra;
        public IntPtr HInstance;
        public IntPtr HIcon;
        public IntPtr HCursor;
        public IntPtr HbrBackground;
        public string? LpszMenuName;
        public string LpszClassName;
        public IntPtr HIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Cx;
        public int Cy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackMouseEventStruct
    {
        public uint CbSize;
        public uint DwFlags;
        public IntPtr HwndTrack;
        public uint DwHoverTime;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref NativePoint pptDst,
        ref NativeSize psize,
        IntPtr hdcSrc,
        ref NativePoint pptSrc,
        uint crKey,
        ref BlendFunction pblend,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCursor(IntPtr hCursor);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref TrackMouseEventStruct lpEventTrack);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
