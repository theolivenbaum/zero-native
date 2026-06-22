using System.Runtime.InteropServices;
using ZeroNative.Platform;
using ZeroNative.Primitives;

namespace ZeroNative.Cef;

/// <summary>
/// Bridges CefBrowserHost.GetWindowHandle to the OS-native window so callers
/// can drive programmatic geometry changes against CEF browsers.
///
/// <para>
/// CEF does not expose a portable "set bounds" API for popup-style hosting:
/// <c>CefWindowInfo.SetAsPopup</c> hands the toplevel to Chromium and the
/// CEF C API only lets us read the embedded browser's native handle back.
/// On each OS we translate that handle into the toplevel frame window and
/// drive geometry through the corresponding native API.
/// </para>
/// </summary>
internal static partial class CefNativeWindow
{
    /// <summary>
    /// Sets the frame of the toplevel that hosts the given CEF browser handle.
    /// Coordinates are interpreted per the platform's window-manager convention
    /// (top-left origin on Windows/Linux; macOS uses bottom-left screen coords
    /// — callers pass top-left frames and we translate here).
    /// </summary>
    public static void SetFrame(IntPtr handle, RectF frame)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("CEF browser has no window handle yet");

        if (OperatingSystem.IsWindows()) WindowsSetFrame(handle, frame);
        else if (OperatingSystem.IsMacOS()) MacSetFrame(handle, frame);
        else if (OperatingSystem.IsLinux()) LinuxSetFrame(handle, frame);
        else throw new PlatformNotSupportedException();
    }

    /// <summary>Shows or hides the toplevel that hosts the given CEF browser handle.</summary>
    public static void SetVisible(IntPtr handle, bool visible)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("CEF browser has no window handle yet");

        if (OperatingSystem.IsWindows()) WindowsSetVisible(handle, visible);
        else if (OperatingSystem.IsMacOS()) MacSetVisible(handle, visible);
        else if (OperatingSystem.IsLinux()) LinuxSetVisible(handle, visible);
        else throw new PlatformNotSupportedException();
    }

    /// <summary>Sets the title of the toplevel that hosts the given CEF browser handle.</summary>
    public static void SetTitle(IntPtr handle, string title)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("CEF browser has no window handle yet");

        if (OperatingSystem.IsWindows()) WindowsSetTitle(handle, title);
        else if (OperatingSystem.IsMacOS()) MacSetTitle(handle, title);
        else if (OperatingSystem.IsLinux()) LinuxSetTitle(handle, title);
        else throw new PlatformNotSupportedException();
    }

    /// <summary>Toggles whether the user can resize the toplevel hosting the given CEF browser handle.</summary>
    public static void SetResizable(IntPtr handle, bool resizable)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("CEF browser has no window handle yet");

        if (OperatingSystem.IsWindows()) WindowsSetResizable(handle, resizable);
        else if (OperatingSystem.IsMacOS()) MacSetResizable(handle, resizable);
        else if (OperatingSystem.IsLinux()) LinuxSetResizable(handle, resizable);
        else throw new PlatformNotSupportedException();
    }

    /// <summary>Toggles always-on-top for the toplevel hosting the given CEF browser handle.</summary>
    public static void SetAlwaysOnTop(IntPtr handle, bool alwaysOnTop)
    {
        if (handle == IntPtr.Zero) throw new InvalidOperationException("CEF browser has no window handle yet");

        if (OperatingSystem.IsWindows()) WindowsSetAlwaysOnTop(handle, alwaysOnTop);
        else if (OperatingSystem.IsMacOS()) MacSetAlwaysOnTop(handle, alwaysOnTop);
        else if (OperatingSystem.IsLinux()) LinuxSetAlwaysOnTop(handle, alwaysOnTop);
        else throw new PlatformNotSupportedException();
    }

    // --- Windows: HWND -> GetAncestor(GA_ROOT) -> SetWindowPos ---

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WindowsSetFrame(IntPtr hwnd, RectF frame)
    {
        var root = WinGetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        // SWP_NOZORDER | SWP_NOACTIVATE keeps Z-order and focus untouched.
        WinSetWindowPos(root, IntPtr.Zero, (int)frame.X, (int)frame.Y, (int)frame.Width, (int)frame.Height, 0x0004 | 0x0010);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WindowsSetVisible(IntPtr hwnd, bool visible)
    {
        var root = WinGetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        // SW_SHOW = 5, SW_HIDE = 0
        WinShowWindow(root, visible ? 5 : 0);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WindowsSetTitle(IntPtr hwnd, string title)
    {
        var root = WinGetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        WinSetWindowText(root, title);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WindowsSetResizable(IntPtr hwnd, bool resizable)
    {
        var root = WinGetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        var style = (long)WinGetWindowLongPtr(root, GWL_STYLE);
        // WS_THICKFRAME (0x00040000) governs the sizing border; WS_MAXIMIZEBOX (0x00010000) the maximize control.
        const long resizableBits = 0x00040000 | 0x00010000;
        style = resizable ? style | resizableBits : style & ~resizableBits;
        WinSetWindowLongPtr(root, GWL_STYLE, (IntPtr)style);
        // Force the frame to be recomputed: SWP_NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED|NOACTIVATE.
        WinSetWindowPos(root, IntPtr.Zero, 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0004 | 0x0020 | 0x0010);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void WindowsSetAlwaysOnTop(IntPtr hwnd, bool alwaysOnTop)
    {
        var root = WinGetAncestor(hwnd, GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;
        // HWND_TOPMOST = -1, HWND_NOTOPMOST = -2; SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE.
        WinSetWindowPos(root, alwaysOnTop ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0010);
    }

    private const uint GA_ROOT = 2;
    private const int GWL_STYLE = -16;

    [LibraryImport("user32.dll", EntryPoint = "GetAncestor")]
    private static partial IntPtr WinGetAncestor(IntPtr hwnd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowPos")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinSetWindowPos(IntPtr hwnd, IntPtr hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "ShowWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinShowWindow(IntPtr hwnd, int cmdShow);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinSetWindowText(IntPtr hwnd, string text);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr WinGetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr WinSetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    // --- macOS: NSView* -> [view window] -> setFrame:display: ---

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void MacSetFrame(IntPtr nsView, RectF frame)
    {
        var selWindow = MacSel("window");
        var window = MacMsgSend(nsView, selWindow);
        if (window == IntPtr.Zero)
            throw new InvalidOperationException("NSView is not attached to an NSWindow");

        // The runtime passes a top-left frame; macOS NSWindow.setFrame: wants
        // bottom-left screen coordinates. Translate against the primary screen
        // height (NSScreen mainScreen.frame.size.height).
        var screenH = MacScreenHeight();
        var cgFrame = new MacCGRect(frame.X, screenH - frame.Y - frame.Height, frame.Width, frame.Height);

        var selSetFrame = MacSel("setFrame:display:");
        MacMsgSend_Frame(window, selSetFrame, cgFrame, true);
    }

    private static double MacScreenHeight()
    {
        var nsScreen = MacGetClass("NSScreen");
        var selMain = MacSel("mainScreen");
        var screen = MacMsgSend(nsScreen, selMain);
        if (screen == IntPtr.Zero) return 0;
        var selFrame = MacSel("frame");
        var rect = MacMsgSend_RetRect(screen, selFrame);
        return rect.Height;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static IntPtr MacWindowFor(IntPtr nsView)
    {
        var window = MacMsgSend(nsView, MacSel("window"));
        if (window == IntPtr.Zero)
            throw new InvalidOperationException("NSView is not attached to an NSWindow");
        return window;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void MacSetVisible(IntPtr nsView, bool visible)
    {
        var window = MacWindowFor(nsView);
        if (visible)
            MacMsgSend_Ptr(window, MacSel("makeKeyAndOrderFront:"), IntPtr.Zero);
        else
            MacMsgSend_Ptr(window, MacSel("orderOut:"), IntPtr.Zero);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void MacSetTitle(IntPtr nsView, string title)
    {
        var window = MacWindowFor(nsView);
        var nsTitle = MacNSString(title);
        MacMsgSend_Ptr(window, MacSel("setTitle:"), nsTitle);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void MacSetResizable(IntPtr nsView, bool resizable)
    {
        var window = MacWindowFor(nsView);
        // NSWindowStyleMaskResizable = 1 << 3 (8).
        var mask = (ulong)MacMsgSend_RetUIntPtr(window, MacSel("styleMask"));
        const ulong resizableBit = 1UL << 3;
        mask = resizable ? mask | resizableBit : mask & ~resizableBit;
        MacMsgSend_UIntPtr(window, MacSel("setStyleMask:"), (UIntPtr)mask);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void MacSetAlwaysOnTop(IntPtr nsView, bool alwaysOnTop)
    {
        var window = MacWindowFor(nsView);
        // NSStatusWindowLevel = 25 keeps it above normal windows; NSNormalWindowLevel = 0.
        MacMsgSend_NInt(window, MacSel("setLevel:"), alwaysOnTop ? (IntPtr)25 : IntPtr.Zero);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static IntPtr MacNSString(string value)
    {
        var nsString = MacGetClass("NSString");
        return MacMsgSend_Str(nsString, MacSel("stringWithUTF8String:"), value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MacCGRect
    {
        public double X, Y, Width, Height;
        public MacCGRect(double x, double y, double w, double h) { X = x; Y = y; Width = w; Height = h; }
    }

    private const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjCLib, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr MacGetClass(string name);

    [LibraryImport(ObjCLib, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr MacSel(string name);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial IntPtr MacMsgSend(IntPtr target, IntPtr sel);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial IntPtr MacMsgSend_Frame(IntPtr target, IntPtr sel, MacCGRect frame, [MarshalAs(UnmanagedType.U1)] bool display);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial MacCGRect MacMsgSend_RetRect(IntPtr target, IntPtr sel);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial IntPtr MacMsgSend_Ptr(IntPtr target, IntPtr sel, IntPtr arg);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial IntPtr MacMsgSend_NInt(IntPtr target, IntPtr sel, IntPtr arg);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial IntPtr MacMsgSend_UIntPtr(IntPtr target, IntPtr sel, UIntPtr arg);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend")]
    private static partial UIntPtr MacMsgSend_RetUIntPtr(IntPtr target, IntPtr sel);

    [LibraryImport(ObjCLib, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr MacMsgSend_Str(IntPtr target, IntPtr sel, string arg);

    // --- Linux: X11 XID -> walk to toplevel -> XMoveResizeWindow ---

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void LinuxSetFrame(IntPtr xid, RectF frame)
    {
        var display = X11OpenDisplay(IntPtr.Zero);
        if (display == IntPtr.Zero)
            throw new InvalidOperationException("Could not open X11 display");

        try
        {
            var toplevel = WalkToToplevel(display, xid);
            X11MoveResizeWindow(display, toplevel, (int)frame.X, (int)frame.Y, (uint)frame.Width, (uint)frame.Height);
            X11Flush(display);
        }
        finally
        {
            X11CloseDisplay(display);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void LinuxSetVisible(IntPtr xid, bool visible)
    {
        WithToplevel(xid, (display, toplevel) =>
        {
            if (visible) X11MapWindow(display, toplevel);
            else X11UnmapWindow(display, toplevel);
        });
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void LinuxSetTitle(IntPtr xid, string title)
    {
        WithToplevel(xid, (display, toplevel) =>
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(title);
            X11StoreName(display, toplevel, title);
            // Also set _NET_WM_NAME (UTF8_STRING) for modern WMs.
            var netWmName = X11InternAtom(display, "_NET_WM_NAME", false);
            var utf8 = X11InternAtom(display, "UTF8_STRING", false);
            if (netWmName != IntPtr.Zero && utf8 != IntPtr.Zero)
                X11ChangeProperty(display, toplevel, netWmName, utf8, 8, PropModeReplace, bytes, bytes.Length);
        });
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void LinuxSetResizable(IntPtr xid, bool resizable)
    {
        // Constraining resize on X11 requires writing WM_NORMAL_HINTS (XSizeHints)
        // with min == max sizes, which in turn means querying the current geometry
        // and round-tripping a non-trivial struct. CEF's popup toplevel is owned by
        // Chromium's own GTK/X11 widget which overwrites these hints, so the effect
        // is unreliable across window managers. Surface this honestly rather than
        // silently no-op'ing.
        throw new UnsupportedServiceException(
            "SetWindowResizable is not supported for CEF popup windows on Linux/X11");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void LinuxSetAlwaysOnTop(IntPtr xid, bool alwaysOnTop)
    {
        WithToplevel(xid, (display, toplevel) =>
        {
            var netWmState = X11InternAtom(display, "_NET_WM_STATE", false);
            var above = X11InternAtom(display, "_NET_WM_STATE_ABOVE", false);
            if (netWmState == IntPtr.Zero || above == IntPtr.Zero)
                throw new UnsupportedServiceException("Window manager does not expose _NET_WM_STATE_ABOVE");

            var root = X11DefaultRootWindow(display);
            var ev = new X11ClientMessageEvent
            {
                type = 33, // ClientMessage
                serial = UIntPtr.Zero,
                send_event = 1,
                display = display,
                window = toplevel,
                message_type = netWmState,
                format = 32,
                data0 = (IntPtr)(alwaysOnTop ? 1 : 0), // _NET_WM_STATE_ADD / _REMOVE
                data1 = above,
                data2 = IntPtr.Zero,
                data3 = (IntPtr)1, // source indication: application
                data4 = IntPtr.Zero,
            };
            // SubstructureRedirectMask (1<<20) | SubstructureNotifyMask (1<<19)
            X11SendEvent(display, root, 0, (1L << 20) | (1L << 19), ref ev);
        });
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static void WithToplevel(IntPtr xid, Action<IntPtr, IntPtr> action)
    {
        var display = X11OpenDisplay(IntPtr.Zero);
        if (display == IntPtr.Zero)
            throw new InvalidOperationException("Could not open X11 display");
        try
        {
            var toplevel = WalkToToplevel(display, xid);
            action(display, toplevel);
            X11Flush(display);
        }
        finally
        {
            X11CloseDisplay(display);
        }
    }

    private const int PropModeReplace = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct X11ClientMessageEvent
    {
        public int type;
        public UIntPtr serial;
        public int send_event;
        public IntPtr display;
        public IntPtr window;
        public IntPtr message_type;
        public int format;
        public IntPtr data0, data1, data2, data3, data4;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static IntPtr WalkToToplevel(IntPtr display, IntPtr window)
    {
        var current = window;
        // X11 hierarchy: root > toplevel(s) > children. CEF's SetAsPopup creates
        // a toplevel; GetWindowHandle returns the embedded browser window. Walk
        // up until parent == root.
        for (var i = 0; i < 16; i++)
        {
            if (X11QueryTree(display, current, out var root, out var parent, out var children, out _) == 0)
                break;
            if (children != IntPtr.Zero) X11Free(children);
            if (parent == IntPtr.Zero || parent == root) return current;
            current = parent;
        }
        return current;
    }

    private const string X11Lib = "libX11.so.6";

    [LibraryImport(X11Lib, EntryPoint = "XOpenDisplay")]
    private static partial IntPtr X11OpenDisplay(IntPtr name);

    [LibraryImport(X11Lib, EntryPoint = "XCloseDisplay")]
    private static partial int X11CloseDisplay(IntPtr display);

    [LibraryImport(X11Lib, EntryPoint = "XMoveResizeWindow")]
    private static partial int X11MoveResizeWindow(IntPtr display, IntPtr window, int x, int y, uint width, uint height);

    [LibraryImport(X11Lib, EntryPoint = "XQueryTree")]
    private static partial int X11QueryTree(IntPtr display, IntPtr window, out IntPtr rootReturn, out IntPtr parentReturn, out IntPtr childrenReturn, out uint nChildrenReturn);

    [LibraryImport(X11Lib, EntryPoint = "XFree")]
    private static partial int X11Free(IntPtr data);

    [LibraryImport(X11Lib, EntryPoint = "XFlush")]
    private static partial int X11Flush(IntPtr display);

    [LibraryImport(X11Lib, EntryPoint = "XMapWindow")]
    private static partial int X11MapWindow(IntPtr display, IntPtr window);

    [LibraryImport(X11Lib, EntryPoint = "XUnmapWindow")]
    private static partial int X11UnmapWindow(IntPtr display, IntPtr window);

    [LibraryImport(X11Lib, EntryPoint = "XStoreName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int X11StoreName(IntPtr display, IntPtr window, string name);

    [LibraryImport(X11Lib, EntryPoint = "XInternAtom", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr X11InternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport(X11Lib, EntryPoint = "XChangeProperty")]
    private static partial int X11ChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type, int format, int mode, byte[] data, int nElements);

    [LibraryImport(X11Lib, EntryPoint = "XDefaultRootWindow")]
    private static partial IntPtr X11DefaultRootWindow(IntPtr display);

    [LibraryImport(X11Lib, EntryPoint = "XSendEvent")]
    private static partial int X11SendEvent(IntPtr display, IntPtr window, int propagate, long eventMask, ref X11ClientMessageEvent ev);
}
