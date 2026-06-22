#if ZERO_NATIVE_HAS_WEBVIEW2
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace ZeroNative.Windows;

/// <summary>
/// Minimal Win32 host: register a window class, create top-level windows,
/// run a GetMessage/DispatchMessage loop.
/// Supports multiple windows, DPI awareness, and forwards size / move / focus
/// events back to a shared listener.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class Win32
{
    private const string User32 = "user32.dll";
    private const string Kernel32 = "kernel32.dll";
    private const string Shcore = "Shcore.dll";

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public IntPtr lpszMenuName;
        public IntPtr lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX, ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_SIZE = 0x0005;
    private const uint WM_MOVE = 0x0003;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_ACTIVATE = 0x0006;
    private const uint WM_DPICHANGED = 0x02E0;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_GETMINMAXINFO = 0x0024;
    public const uint WM_TRAYICON = 0x0400 + 1;
    public const uint WM_NOTIFICATION = 0x0400 + 2;
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);
    private const int SW_NORMAL = 1;
    private const int SW_HIDE = 0;

    [LibraryImport(Kernel32, EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr GetModuleHandleW(string? name);

    [DllImport(User32, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEX wcex);

    [DllImport(User32, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport(User32)]
    private static extern int ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport(User32)]
    private static extern int UpdateWindow(IntPtr hWnd);

    [DllImport(User32)]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint min, uint max);

    [DllImport(User32)]
    private static extern int TranslateMessage(ref MSG lpMsg);

    [DllImport(User32)]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport(User32)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport(User32)]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport(User32, EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // Application-defined wake message used to nudge the message loop when work
    // is queued on its synchronization context. WndProc ignores it (falls through
    // to DefWindowProc); its only purpose is to return from a blocking GetMessage.
    private const uint WM_ZERO_WAKE = 0x8000; // WM_APP

    [DllImport(User32)]
    private static extern int DestroyWindow(IntPtr hWnd);

    [DllImport(User32)]
    private static extern int GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport(User32)]
    private static extern int GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport(User32)]
    private static extern int SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private const int GWL_STYLE = -16;
    private const int WS_THICKFRAME = 0x00040000;
    private const int WS_MAXIMIZEBOX = 0x00010000;
    private const int SW_SHOW = 5;

    [DllImport(User32, SetLastError = true)]
    private static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport(User32, SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport(User32)]
    private static extern int SetForegroundWindow(IntPtr hWnd);

    [DllImport(User32, CharSet = CharSet.Unicode)]
    private static extern int SetWindowTextW(IntPtr hWnd, string text);

    [DllImport(User32)]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    // --- Native menu interop (mirrors Win32Tray's menu machinery) ---

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_GRAYED = 0x00000001;
    private const uint MF_POPUP = 0x00000010;
    private const uint MF_CHECKED = 0x00000008;
    private const uint TPM_LEFTALIGN = 0x0000;
    private const uint TPM_TOPALIGN = 0x0000;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;

    [DllImport(User32)]
    private static extern IntPtr CreateMenu();

    [DllImport(User32)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport(User32, CharSet = CharSet.Unicode)]
    private static extern int AppendMenuW(IntPtr hMenu, uint uFlags, IntPtr uIDNewItem, string? lpNewItem);

    [DllImport(User32)]
    private static extern int DestroyMenu(IntPtr hMenu);

    [DllImport(User32)]
    private static extern IntPtr GetMenu(IntPtr hWnd);

    [DllImport(User32)]
    private static extern int SetMenu(IntPtr hWnd, IntPtr hMenu);

    [DllImport(User32)]
    private static extern int DrawMenuBar(IntPtr hWnd);

    [DllImport(User32)]
    private static extern int TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    // --- DWM (best-effort transparent / extended-frame title bar) ---

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS margins);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS { public int Left, Right, Top, Bottom; }

    [DllImport(Shcore, PreserveSig = true)]
    private static extern int SetProcessDpiAwareness(int value);

    [DllImport(User32)]
    private static extern int SetProcessDpiAwarenessContext(IntPtr context);

    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public sealed record WindowCallbacks(
        Action<int, int>? OnResize = null,
        Action<int, int>? OnMove = null,
        Action<bool>? OnActivate = null,
        Action<uint>? OnDpiChanged = null,
        Action? OnClose = null,
        Action<uint>? OnTrayMessage = null,
        Action<uint>? OnMenuCommand = null,
        Action<uint>? OnNotificationMessage = null);

    private static readonly Dictionary<IntPtr, WindowCallbacks> _callbacks = new();

    /// <summary>
    /// Per-window minimum/maximum tracking sizes in physical pixels, enforced via
    /// <c>WM_GETMINMAXINFO</c>. A zero value means "no constraint".
    /// </summary>
    private static readonly Dictionary<IntPtr, (int minW, int minH, int maxW, int maxH)> _sizeConstraints = new();
    private static IntPtr _wndProcPtr;
    private static bool _classRegistered;
    private static readonly string ClassName = "ZeroNativeWindow";
    // Marshal.GetFunctionPointerForDelegate rejects generic delegate types
    // (Func<>), so the WndProc callback uses a dedicated non-generic delegate
    // with the Win32 (stdcall) calling convention.
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static readonly WndProcDelegate _wndProcDelegate = WndProc;
    private static IntPtr _primaryHwnd;
    private static int _openWindows;
    private static bool _dpiInitialized;

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_callbacks.TryGetValue(hWnd, out var cb))
        {
            switch (msg)
            {
                case WM_SIZE:
                {
                    var w = (int)(lParam.ToInt64() & 0xFFFF);
                    var h = (int)((lParam.ToInt64() >> 16) & 0xFFFF);
                    cb.OnResize?.Invoke(w, h);
                    break;
                }
                case WM_MOVE:
                {
                    // The packed coordinates are signed shorts; sign-extend manually.
                    var lp = lParam.ToInt64();
                    var x = (short)(lp & 0xFFFF);
                    var y = (short)((lp >> 16) & 0xFFFF);
                    cb.OnMove?.Invoke(x, y);
                    break;
                }
                case WM_ACTIVATE:
                {
                    var activated = (wParam.ToInt64() & 0xFFFF) != 0;
                    cb.OnActivate?.Invoke(activated);
                    break;
                }
                case WM_DPICHANGED:
                {
                    var dpi = (uint)(wParam.ToInt64() & 0xFFFF);
                    cb.OnDpiChanged?.Invoke(dpi);
                    break;
                }
                case WM_CLOSE:
                    cb.OnClose?.Invoke();
                    DestroyWindow(hWnd);
                    return IntPtr.Zero;
                case WM_COMMAND:
                {
                    // Menu commands arrive with the high word of wParam == 0.
                    var notifyCode = (int)((wParam.ToInt64() >> 16) & 0xFFFF);
                    var cmdId = (uint)(wParam.ToInt64() & 0xFFFF);
                    if (notifyCode == 0 && cmdId != 0 && cb.OnMenuCommand is not null)
                    {
                        cb.OnMenuCommand(cmdId);
                        return IntPtr.Zero;
                    }
                    break;
                }
            }

            if (msg == WM_TRAYICON && cb.OnTrayMessage is not null)
            {
                cb.OnTrayMessage((uint)(lParam.ToInt64() & 0xFFFFFFFF));
                return IntPtr.Zero;
            }

            if (msg == WM_NOTIFICATION && cb.OnNotificationMessage is not null)
            {
                cb.OnNotificationMessage((uint)(lParam.ToInt64() & 0xFFFFFFFF));
                return IntPtr.Zero;
            }
        }

        if (msg == WM_GETMINMAXINFO && _sizeConstraints.TryGetValue(hWnd, out var c))
        {
            var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            if (c.minW > 0) info.ptMinTrackSize.X = c.minW;
            if (c.minH > 0) info.ptMinTrackSize.Y = c.minH;
            if (c.maxW > 0) info.ptMaxTrackSize.X = c.maxW;
            if (c.maxH > 0) info.ptMaxTrackSize.Y = c.maxH;
            Marshal.StructureToPtr(info, lParam, false);
            return IntPtr.Zero;
        }

        if (msg == WM_DESTROY)
        {
            _sizeConstraints.Remove(hWnd);
            if (_callbacks.Remove(hWnd) && hWnd != IntPtr.Zero)
                _openWindows--;
            if (hWnd == _primaryHwnd || _openWindows <= 0)
                PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static void EnsureDpiAwareness()
    {
        if (_dpiInitialized) return;
        try { SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); }
        catch
        {
            try { SetProcessDpiAwareness(2 /* PROCESS_PER_MONITOR_DPI_AWARE */); }
            catch { /* best-effort: older Windows lacks Shcore */ }
        }
        _dpiInitialized = true;
    }

    private static void EnsureClassRegistered()
    {
        if (_classRegistered) return;
        _wndProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);
        var wcex = new WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            style = 0x0020 | 0x0002 | 0x0001,
            lpfnWndProc = _wndProcPtr,
            hInstance = GetModuleHandleW(null),
            lpszClassName = Marshal.StringToHGlobalUni(ClassName),
            hbrBackground = (IntPtr)6, // COLOR_WINDOW+1
        };
        RegisterClassExW(ref wcex);
        _classRegistered = true;
    }

    /// <summary>Chrome flags honored at window-creation time.</summary>
    public readonly record struct WindowChrome(
        bool Resizable = true,
        bool Frameless = false,
        bool AlwaysOnTop = false,
        bool NoActivate = false,
        bool TransparentTitlebar = false,
        int MinWidth = 0,
        int MinHeight = 0,
        int MaxWidth = 0,
        int MaxHeight = 0);

    public static IntPtr CreateTopLevelWindow(string title, int width, int height, int x = CW_USEDEFAULT, int y = CW_USEDEFAULT, bool primary = true)
        => CreateTopLevelWindow(title, width, height, x, y, primary, default);

    public static IntPtr CreateTopLevelWindow(
        string title, int width, int height, int x, int y, bool primary, WindowChrome chrome)
    {
        EnsureDpiAwareness();
        EnsureClassRegistered();

        // Default windows keep the original WS_OVERLAPPEDWINDOW behavior; only
        // diverge when a chrome flag is set so unflagged windows are unchanged.
        uint style;
        if (chrome.Frameless)
        {
            // WS_POPUP loses the caption/border; keep WS_THICKFRAME so a frameless
            // window can still be resized when the caller asked for it.
            style = WS_POPUP;
            if (chrome.Resizable) style |= (uint)WS_THICKFRAME;
        }
        else
        {
            style = WS_OVERLAPPEDWINDOW;
            if (!chrome.Resizable) style &= ~(uint)(WS_THICKFRAME | WS_MAXIMIZEBOX);
        }

        uint exStyle = 0;
        if (chrome.NoActivate) exStyle |= WS_EX_NOACTIVATE;

        var hwnd = CreateWindowExW(
            exStyle,
            ClassName,
            title,
            style,
            x, y, width, height,
            IntPtr.Zero, IntPtr.Zero,
            GetModuleHandleW(null), IntPtr.Zero);

        if (chrome.MinWidth > 0 || chrome.MinHeight > 0 || chrome.MaxWidth > 0 || chrome.MaxHeight > 0)
            _sizeConstraints[hwnd] = (chrome.MinWidth, chrome.MinHeight, chrome.MaxWidth, chrome.MaxHeight);

        if (chrome.TransparentTitlebar)
        {
            // Best-effort: extend the DWM frame into the client area so the title
            // bar blends with content. Real "transparent titlebar" parity would
            // need custom non-client painting (WM_NCCALCSIZE); that is out of scope.
            try
            {
                var m = new MARGINS { Left = 0, Right = 0, Top = 1, Bottom = 0 };
                DwmExtendFrameIntoClientArea(hwnd, ref m);
            }
            catch { /* dwmapi may be unavailable; ignore */ }
        }

        // NoActivate windows should appear without stealing focus.
        ShowWindow(hwnd, chrome.NoActivate ? 8 /* SW_SHOWNA */ : SW_NORMAL);
        UpdateWindow(hwnd);

        if (chrome.AlwaysOnTop)
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        if (primary && _primaryHwnd == IntPtr.Zero) _primaryHwnd = hwnd;
        _openWindows++;
        return hwnd;
    }

    public static void RegisterCallbacks(IntPtr hwnd, WindowCallbacks callbacks)
    {
        _callbacks[hwnd] = callbacks;
    }

    /// <summary>
    /// Runs the GetMessage/DispatchMessage loop until WM_QUIT. <paramref name="onPump"/>
    /// runs after every dispatched message so queued continuations (e.g. the
    /// WebView2 synchronization context) execute on this thread.
    /// </summary>
    public static void RunMessageLoop(Action? onPump = null)
    {
        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
            onPump?.Invoke();
        }
        onPump?.Invoke();
    }

    /// <summary>
    /// Pumps the message loop until <paramref name="task"/> completes, running
    /// <paramref name="onPump"/> after each message. WebView2 creation must be
    /// awaited this way: it is an STA COM operation whose completion is delivered
    /// through this thread's message pump, so the pump has to keep running while
    /// we wait rather than blocking the thread.
    /// </summary>
    public static void PumpUntilCompleted(Task task, Action onPump)
    {
        while (!task.IsCompleted && GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
            onPump();
        }
        onPump();
    }

    /// <summary>Posts a wake message so a blocking <see cref="RunMessageLoop"/> returns.</summary>
    public static void WakeMessageLoop(IntPtr hwnd) =>
        PostMessageW(hwnd, WM_ZERO_WAKE, IntPtr.Zero, IntPtr.Zero);

    public static (int width, int height) GetClientSize(IntPtr hwnd)
    {
        GetClientRect(hwnd, out var r);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    public static (int x, int y, int width, int height) GetWindowFrame(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var r);
        return (r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    public static float GetWindowScaleFactor(IntPtr hwnd)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            return dpi == 0 ? 1f : dpi / 96f;
        }
        catch { return 1f; }
    }

    public static void CloseWindow(IntPtr hwnd) => DestroyWindow(hwnd);

    public static void FocusWindow(IntPtr hwnd) => SetForegroundWindow(hwnd);

    public static void SetWindowFrame(IntPtr hwnd, int x, int y, int width, int height)
        => SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, SWP_NOZORDER | SWP_NOACTIVATE);

    public static void SetTitle(IntPtr hwnd, string title) => SetWindowTextW(hwnd, title);

    public static void ShowWindowVisible(IntPtr hwnd) => ShowWindow(hwnd, SW_SHOW);

    public static void HideWindowVisible(IntPtr hwnd) => ShowWindow(hwnd, SW_HIDE);

    public static void SetAlwaysOnTop(IntPtr hwnd, bool alwaysOnTop)
        => SetWindowPos(
            hwnd,
            alwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST,
            0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    public static void SetResizable(IntPtr hwnd, bool resizable)
    {
        var style = GetWindowLongPtrW(hwnd, GWL_STYLE).ToInt64();
        if (resizable) style |= WS_THICKFRAME | WS_MAXIMIZEBOX;
        else style &= ~((long)(WS_THICKFRAME | WS_MAXIMIZEBOX));
        SetWindowLongPtrW(hwnd, GWL_STYLE, new IntPtr(style));
        // Force the frame to recompute so the change takes effect immediately.
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    // --- Native menus ---

    /// <summary>
    /// Describes a single appendable leaf/submenu entry, already lowered from the
    /// Core <c>MenuItemTemplate</c> tree so this file stays Core-type agnostic.
    /// </summary>
    public sealed record MenuNode(
        string CommandId,
        string Label,
        bool IsSeparator,
        bool IsSubmenu,
        bool Enabled,
        bool Checked,
        IReadOnlyList<MenuNode> Children);

    /// <summary>
    /// Builds an HMENU from <paramref name="nodes"/>. <paramref name="topLevel"/>
    /// chooses <c>CreateMenu</c> (menu bar) vs <c>CreatePopupMenu</c> (context).
    /// Each clickable leaf is assigned a fresh numeric command id mapped back to
    /// its string id in <paramref name="commandMap"/>; menu commands route through
    /// the shared WndProc as <c>WM_COMMAND</c>.
    /// </summary>
    private static IntPtr BuildMenu(
        IReadOnlyList<MenuNode> nodes,
        bool topLevel,
        Dictionary<uint, string> commandMap,
        ref uint nextCommandId)
    {
        var hMenu = topLevel ? CreateMenu() : CreatePopupMenu();
        foreach (var node in nodes)
        {
            if (node.IsSeparator)
            {
                AppendMenuW(hMenu, MF_SEPARATOR, IntPtr.Zero, null);
                continue;
            }

            if (node.IsSubmenu && node.Children.Count > 0)
            {
                var sub = BuildMenu(node.Children, topLevel: false, commandMap, ref nextCommandId);
                var subFlags = MF_POPUP | MF_STRING | (node.Enabled ? 0u : MF_GRAYED);
                AppendMenuW(hMenu, subFlags, sub, node.Label);
                continue;
            }

            var cmdId = nextCommandId++;
            commandMap[cmdId] = node.CommandId;
            var flags = MF_STRING
                | (node.Enabled ? 0u : MF_GRAYED)
                | (node.Checked ? MF_CHECKED : 0u);
            AppendMenuW(hMenu, flags, (IntPtr)cmdId, node.Label);
        }
        return hMenu;
    }

    /// <summary>
    /// Installs <paramref name="nodes"/> as the window's menu bar. Returns the
    /// commandId-&gt;string-id map for routing <c>WM_COMMAND</c>.
    /// </summary>
    public static Dictionary<uint, string> SetApplicationMenu(IntPtr hwnd, IReadOnlyList<MenuNode> nodes)
    {
        // Replace any previously installed menu so repeated calls don't leak.
        var existing = GetMenu(hwnd);
        if (existing != IntPtr.Zero) { SetMenu(hwnd, IntPtr.Zero); DestroyMenu(existing); }

        var commandMap = new Dictionary<uint, string>();
        uint next = 1; // command id 0 is reserved (treated as "no command").
        var hMenu = BuildMenu(nodes, topLevel: true, commandMap, ref next);
        SetMenu(hwnd, hMenu);
        DrawMenuBar(hwnd);
        return commandMap;
    }

    /// <summary>
    /// Pops up a context menu at the given screen coordinates and returns the
    /// commandId-&gt;string-id map. The selected command arrives synchronously and
    /// is returned directly (TPM_RETURNCMD), so the caller maps it without WM_COMMAND.
    /// </summary>
    public static (Dictionary<uint, string> map, uint selectedCommand) TrackContextMenu(
        IntPtr hwnd, IReadOnlyList<MenuNode> nodes, int x, int y)
    {
        var commandMap = new Dictionary<uint, string>();
        uint next = 1;
        var hMenu = BuildMenu(nodes, topLevel: false, commandMap, ref next);
        try
        {
            // Foreground + TPM_RETURNCMD is the documented pattern for a modal
            // context menu (also used by Win32Tray).
            SetForegroundWindow(hwnd);
            var cmd = TrackPopupMenu(
                hMenu,
                TPM_LEFTALIGN | TPM_TOPALIGN | TPM_RIGHTBUTTON | TPM_RETURNCMD,
                x, y, 0, hwnd, IntPtr.Zero);
            return (commandMap, (uint)cmd);
        }
        finally
        {
            DestroyMenu(hMenu);
        }
    }
}
#endif
