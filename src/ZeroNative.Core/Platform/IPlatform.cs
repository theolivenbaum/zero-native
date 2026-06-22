using ZeroNative.Security;

namespace ZeroNative.Platform;

public class PlatformException : Exception
{
    public PlatformException(string message) : base(message) { }
    public PlatformException(string message, Exception inner) : base(message, inner) { }
}

public class UnsupportedServiceException : PlatformException
{
    public UnsupportedServiceException(string message = "Service not supported on this platform") : base(message) { }
}

public class WindowNotFoundException : PlatformException
{
    public WindowNotFoundException(string message = "Window not found") : base(message) { }
}

public class DuplicateWindowException : PlatformException
{
    public DuplicateWindowException(string message) : base(message) { }
}

public class WindowLimitReachedException : PlatformException
{
    public WindowLimitReachedException() : base("Maximum window count reached") { }
}

public class MissingWindowSourceException : PlatformException
{
    public MissingWindowSourceException() : base("Window source is missing") { }
}

public class WindowSourceTooLargeException : PlatformException
{
    public WindowSourceTooLargeException() : base("Window source is too large") { }
}

public class InvalidWindowOptionsException : PlatformException
{
    public InvalidWindowOptionsException() : base("Window options are invalid") { }
}

/// <summary>
/// Services callback bag for platform implementations.
/// Implementations override the methods their backend supports;
/// callers should be ready to receive UnsupportedServiceException.
/// </summary>
public interface IPlatformServices
{
    string ReadClipboard() => throw new UnsupportedServiceException();
    void WriteClipboard(string text) => throw new UnsupportedServiceException();

    /// <summary>Reads file URLs from the system pasteboard (e.g. a Finder/Explorer drag).</summary>
    IReadOnlyList<string> ReadClipboardFiles() => throw new UnsupportedServiceException();

    /// <summary>Writes one or more file URLs to the system pasteboard.</summary>
    void WriteClipboardFiles(IReadOnlyList<string> paths) => throw new UnsupportedServiceException();

    /// <summary>Reads raw image bytes (PNG-encoded when possible) from the system pasteboard.</summary>
    byte[] ReadClipboardImage() => throw new UnsupportedServiceException();

    /// <summary>Writes raw image bytes to the system pasteboard. The data should be a complete image (PNG, TIFF, etc).</summary>
    void WriteClipboardImage(ReadOnlySpan<byte> bytes) => throw new UnsupportedServiceException();

    void LoadWebView(WebViewSource source) => LoadWindowWebView(1, source);

    void LoadWindowWebView(ulong windowId, WebViewSource source)
        => throw new UnsupportedServiceException();

    void CompleteBridge(string response) => CompleteWindowBridge(1, response);

    void CompleteWindowBridge(ulong windowId, string response)
        => throw new UnsupportedServiceException();

    WindowInfo CreateWindow(WindowOptions options) => throw new UnsupportedServiceException();
    void FocusWindow(ulong windowId) => throw new UnsupportedServiceException();
    void CloseWindow(ulong windowId) => throw new UnsupportedServiceException();

    /// <summary>
    /// Moves and resizes an existing window. Platforms that don't support
    /// programmatic geometry changes should throw <see cref="UnsupportedServiceException"/>;
    /// the runtime swallows that to keep callers source-compatible.
    /// </summary>
    void SetWindowFrame(ulong windowId, Primitives.RectF frame) => throw new UnsupportedServiceException();

    // --- Deno BrowserWindow-style runtime window control ---

    /// <summary>Shows a hidden window.</summary>
    void ShowWindow(ulong windowId) => throw new UnsupportedServiceException();

    /// <summary>Hides a window without closing it.</summary>
    void HideWindow(ulong windowId) => throw new UnsupportedServiceException();

    /// <summary>Updates the window title.</summary>
    void SetWindowTitle(ulong windowId, string title) => throw new UnsupportedServiceException();

    /// <summary>Toggles whether the user can resize the window.</summary>
    void SetWindowResizable(ulong windowId, bool resizable) => throw new UnsupportedServiceException();

    /// <summary>Toggles always-on-top.</summary>
    void SetWindowAlwaysOnTop(ulong windowId, bool alwaysOnTop) => throw new UnsupportedServiceException();

    /// <summary>Reloads the window's web content.</summary>
    void ReloadWindow(ulong windowId) => throw new UnsupportedServiceException();

    /// <summary>Navigates the window to a new URL (subject to the navigation policy).</summary>
    void NavigateWindow(ulong windowId, string url) => throw new UnsupportedServiceException();

    /// <summary>Runs arbitrary JavaScript in the window's web context.</summary>
    void ExecuteJavaScript(ulong windowId, string script) => throw new UnsupportedServiceException();

    /// <summary>Opens the developer tools for a window.</summary>
    void OpenDevTools(ulong windowId) => throw new UnsupportedServiceException();

    /// <summary>Closes the developer tools for a window.</summary>
    void CloseDevTools(ulong windowId) => throw new UnsupportedServiceException();

    // --- Native notifications ---

    /// <summary>Shows a native OS notification and returns its handle id.</summary>
    uint ShowNotification(NotificationOptions options) => throw new UnsupportedServiceException();

    /// <summary>Dismisses a previously shown notification.</summary>
    void CloseNotification(uint notificationId) => throw new UnsupportedServiceException();

    // --- Native menus ---

    /// <summary>Installs the application menu (menu bar / app menu).</summary>
    void SetApplicationMenu(MenuTemplate menu) => throw new UnsupportedServiceException();

    /// <summary>Pops up a context menu at screen coordinates over a window.</summary>
    void ShowContextMenu(ulong windowId, MenuTemplate menu, int x, int y) => throw new UnsupportedServiceException();

    OpenDialogResult ShowOpenDialog(OpenDialogOptions options) => throw new UnsupportedServiceException();
    string? ShowSaveDialog(SaveDialogOptions options) => throw new UnsupportedServiceException();
    MessageDialogResult ShowMessageDialog(MessageDialogOptions options) => throw new UnsupportedServiceException();

    void CreateTray(TrayOptions options) => throw new UnsupportedServiceException();
    void UpdateTrayMenu(IReadOnlyList<TrayMenuItem> items) => throw new UnsupportedServiceException();
    void RemoveTray() => throw new UnsupportedServiceException();

    void ConfigureSecurityPolicy(SecurityPolicy policy) { }

    void EmitWindowEvent(ulong windowId, string eventName, string detailJson)
        => throw new UnsupportedServiceException();

    /// <summary>
    /// Returns the raw rendering surface for <paramref name="windowId"/> for WebGPU
    /// (or other GPU) interop. The returned <see cref="Surface.NativeHandle"/> +
    /// <see cref="Surface.HandleKind"/> (plus <see cref="Surface.DisplayHandle"/> on
    /// X11/Wayland) describe the per-window native handle that a WebGPU surface
    /// descriptor consumes. Implementations throw <see cref="WindowNotFoundException"/>
    /// for unknown ids and <see cref="UnsupportedServiceException"/> when the backend
    /// cannot expose a usable handle (e.g. an off-screen or not-yet-created window).
    /// </summary>
    Surface GetWindowSurface(ulong windowId) => throw new UnsupportedServiceException();
}

/// <summary>
/// A complete platform integration: identity, services, and an event loop.
/// </summary>
public interface IPlatform
{
    string Name { get; }
    Surface Surface { get; }
    AppInfo AppInfo { get; }
    IPlatformServices Services { get; }

    /// <summary>
    /// Runs the platform event loop, invoking the handler for each event.
    /// The handler returns false to stop the loop.
    /// </summary>
    void Run(Action<PlatformEvent> handler);
}
