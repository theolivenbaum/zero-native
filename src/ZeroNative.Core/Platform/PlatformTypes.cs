using ZeroNative.Primitives;

namespace ZeroNative.Platform;

public enum WebEngine
{
    System,
    Chromium,
}

public enum WebViewSourceKind
{
    Html,
    Url,
    Assets,
}

public sealed record WebViewAssetSource(
    string RootPath,
    string Entry = "index.html",
    string Origin = "zero://app",
    bool SpaFallback = true);

public sealed record WebViewSource
{
    public required WebViewSourceKind Kind { get; init; }
    public required string Body { get; init; }
    public WebViewAssetSource? AssetOptions { get; init; }

    public static WebViewSource Html(string html) => new() { Kind = WebViewSourceKind.Html, Body = html };

    public static WebViewSource Url(string url) => new() { Kind = WebViewSourceKind.Url, Body = url };

    public static WebViewSource Assets(WebViewAssetSource options)
        => new() { Kind = WebViewSourceKind.Assets, Body = options.Origin, AssetOptions = options };
}

public static class PlatformLimits
{
    public const int MaxWindows = 16;
    public const int MaxWindowLabelBytes = 64;
    public const int MaxWindowTitleBytes = 128;
    public const int MaxWindowSourceBytes = 1024 * 1024;
    public const int MaxDialogPathBytes = 4096;
    public const int MaxDialogPathsBytes = 16 * 4096;
}

public enum WindowRestorePolicy
{
    ClampToVisibleScreen,
    CenterOnPrimary,
}

public sealed record WindowOptions
{
    public ulong Id { get; init; } = 1;
    public string Label { get; init; } = "main";
    public string Title { get; init; } = "";
    public RectF DefaultFrame { get; init; } = new(0, 0, 720, 480);
    public bool Resizable { get; init; } = true;
    public bool RestoreState { get; init; } = true;
    public WindowRestorePolicy RestorePolicy { get; init; } = WindowRestorePolicy.ClampToVisibleScreen;

    /// <summary>Removes the title bar / window chrome (Deno <c>frameless</c>).</summary>
    public bool Frameless { get; init; }

    /// <summary>Keeps the window above all others (Deno <c>alwaysOnTop</c>).</summary>
    public bool AlwaysOnTop { get; init; }

    /// <summary>Blends the title bar into the content (Deno <c>transparentTitlebar</c>).</summary>
    public bool TransparentTitlebar { get; init; }

    /// <summary>Creates a non-activating panel (Deno <c>noActivate</c>).</summary>
    public bool NoActivate { get; init; }

    /// <summary>Minimum content size in logical pixels, or null for no minimum.</summary>
    public SizeF? MinSize { get; init; }

    /// <summary>Maximum content size in logical pixels, or null for no maximum.</summary>
    public SizeF? MaxSize { get; init; }

    public string ResolvedTitle(string appName) => Title.Length > 0 ? Title : appName;
}

public sealed record WindowState
{
    public ulong Id { get; init; } = 1;
    public string Label { get; init; } = "main";
    public string Title { get; init; } = "";
    public RectF Frame { get; init; } = new(0, 0, 720, 480);
    public float ScaleFactor { get; init; } = 1;
    public bool Open { get; init; } = true;
    public bool Focused { get; init; } = true;
    public bool Maximized { get; init; } = false;
    public bool Fullscreen { get; init; } = false;
}

public sealed record WindowInfo
{
    public ulong Id { get; init; } = 1;
    public string Label { get; init; } = "main";
    public string Title { get; init; } = "";
    public RectF Frame { get; init; } = new(0, 0, 720, 480);
    public float ScaleFactor { get; init; } = 1;
    public bool Open { get; init; } = true;
    public bool Focused { get; init; } = false;

    public WindowState ToState() => new()
    {
        Id = Id,
        Label = Label,
        Title = Title,
        Frame = Frame,
        ScaleFactor = ScaleFactor,
        Open = Open,
        Focused = Focused,
    };
}

public sealed record WindowCreateOptions
{
    public ulong Id { get; init; } = 0;
    public string Label { get; init; } = "";
    public string Title { get; init; } = "";
    public RectF DefaultFrame { get; init; } = new(0, 0, 720, 480);
    public bool Resizable { get; init; } = true;
    public bool RestoreState { get; init; } = true;
    public WindowRestorePolicy RestorePolicy { get; init; } = WindowRestorePolicy.ClampToVisibleScreen;
    public bool Frameless { get; init; }
    public bool AlwaysOnTop { get; init; }
    public bool TransparentTitlebar { get; init; }
    public bool NoActivate { get; init; }
    public SizeF? MinSize { get; init; }
    public SizeF? MaxSize { get; init; }
    public WebViewSource? Source { get; init; }

    public WindowOptions ToWindowOptions(ulong id, string label) => new()
    {
        Id = id,
        Label = label,
        Title = Title,
        DefaultFrame = DefaultFrame,
        Resizable = Resizable,
        RestoreState = RestoreState,
        RestorePolicy = RestorePolicy,
        Frameless = Frameless,
        AlwaysOnTop = AlwaysOnTop,
        TransparentTitlebar = TransparentTitlebar,
        NoActivate = NoActivate,
        MinSize = MinSize,
        MaxSize = MaxSize,
    };
}

public sealed record AppInfo
{
    public string AppName { get; init; } = "zero-native";
    public string WindowTitle { get; init; } = "";
    public string BundleId { get; init; } = "dev.zero_native.app";
    public string IconPath { get; init; } = "";
    public WindowOptions MainWindow { get; init; } = new();
    public IReadOnlyList<WindowOptions> Windows { get; init; } = Array.Empty<WindowOptions>();

    public string ResolvedWindowTitle()
        => WindowTitle.Length > 0 ? WindowTitle : MainWindow.ResolvedTitle(AppName);

    public WindowOptions ResolvedMainWindow()
    {
        var window = MainWindow;
        if (window.Title.Length == 0)
            window = window with { Title = ResolvedWindowTitle() };
        return window;
    }

    public int StartupWindowCount() => Windows.Count > 0 ? Windows.Count : 1;

    public WindowOptions ResolvedStartupWindow(int index)
    {
        var window = Windows.Count > 0 ? Windows[index] : MainWindow;
        if (window.Id == 0 || (Windows.Count > 0 && index > 0 && window.Id == 1))
        {
            window = window with { Id = (ulong)(index + 1) };
        }
        if (window.Label.Length == 0)
            window = window with { Label = index == 0 ? "main" : "window" };
        if (window.Title.Length == 0)
            window = window with { Title = ResolvedWindowTitle() };
        return window;
    }
}

/// <summary>
/// Identifies what kind of raw rendering handle a <see cref="Surface.NativeHandle"/>
/// carries, so a GPU consumer (e.g. WebGPU/wgpu) can build the right
/// platform-specific surface descriptor.
/// </summary>
public enum SurfaceHandleKind
{
    /// <summary>Handle kind is unspecified or not resolvable on this backend.</summary>
    Unknown = 0,

    /// <summary>Win32 top-level window handle (<c>HWND</c>).</summary>
    Win32Hwnd,

    /// <summary>AppKit content view pointer (<c>NSView*</c>).</summary>
    AppKitNSView,

    /// <summary>X11 window XID. <see cref="Surface.DisplayHandle"/> carries the X11 <c>Display*</c> when available.</summary>
    X11Window,

    /// <summary>Wayland <c>wl_surface*</c>. <see cref="Surface.DisplayHandle"/> carries the <c>wl_display*</c> when available.</summary>
    Wayland,

    /// <summary>CEF native window handle (per-OS: <c>HWND</c>, <c>NSView*</c>, or X11 window).</summary>
    CefWindow,
}

public sealed record Surface
{
    public ulong Id { get; init; } = 1;
    public SizeF Size { get; init; } = new(640, 360);
    public float ScaleFactor { get; init; } = 1;

    /// <summary>
    /// The raw rendering handle for this window's surface. Interpret it according to
    /// <see cref="HandleKind"/>. Hand this (plus <see cref="DisplayHandle"/> on X11/Wayland)
    /// into a WebGPU surface descriptor for GPU interop. <see cref="IntPtr.Zero"/> when
    /// the backend hasn't created a native window yet or doesn't expose one.
    /// </summary>
    public IntPtr NativeHandle { get; init; } = IntPtr.Zero;

    /// <summary>How <see cref="NativeHandle"/> should be interpreted.</summary>
    public SurfaceHandleKind HandleKind { get; init; } = SurfaceHandleKind.Unknown;

    /// <summary>
    /// Secondary handle required by some windowing systems to fully describe a surface:
    /// the X11 <c>Display*</c> for <see cref="SurfaceHandleKind.X11Window"/> or the
    /// <c>wl_display*</c> for <see cref="SurfaceHandleKind.Wayland"/>. <see cref="IntPtr.Zero"/>
    /// for handle kinds that need no companion (Win32, AppKit) or when not readily available.
    /// </summary>
    public IntPtr DisplayHandle { get; init; } = IntPtr.Zero;
}

public sealed record BridgeMessage(string Bytes, string Origin = "", ulong WindowId = 1);

public sealed record FileFilter(string Name, IReadOnlyList<string> Extensions);

public sealed record OpenDialogOptions(
    string Title = "",
    string DefaultPath = "",
    IReadOnlyList<FileFilter>? Filters = null,
    bool AllowDirectories = false,
    bool AllowMultiple = false)
{
    public IReadOnlyList<FileFilter> Filters { get; init; } = Filters ?? Array.Empty<FileFilter>();
}

public sealed record OpenDialogResult(IReadOnlyList<string> Paths);

public sealed record SaveDialogOptions(
    string Title = "",
    string DefaultPath = "",
    string DefaultName = "",
    IReadOnlyList<FileFilter>? Filters = null)
{
    public IReadOnlyList<FileFilter> Filters { get; init; } = Filters ?? Array.Empty<FileFilter>();
}

public enum MessageDialogStyle
{
    Info = 0,
    Warning = 1,
    Critical = 2,
}

public enum MessageDialogResult
{
    Primary = 0,
    Secondary = 1,
    Tertiary = 2,
}

public sealed record MessageDialogOptions(
    MessageDialogStyle Style = MessageDialogStyle.Info,
    string Title = "",
    string Message = "",
    string InformativeText = "",
    string PrimaryButton = "OK",
    string SecondaryButton = "",
    string TertiaryButton = "");

public sealed record TrayMenuItem(uint Id = 0, string Label = "", bool Separator = false, bool Enabled = true);

public sealed record TrayOptions(
    string IconPath = "",
    string Tooltip = "",
    IReadOnlyList<TrayMenuItem>? Items = null)
{
    public IReadOnlyList<TrayMenuItem> Items { get; init; } = Items ?? Array.Empty<TrayMenuItem>();
}

public enum NotificationUrgency
{
    Low = 0,
    Normal = 1,
    Critical = 2,
}

/// <summary>A single actionable button on a notification.</summary>
public sealed record NotificationAction(string Id, string Label);

/// <summary>
/// Options for a native OS notification, mirroring the Web <c>Notification</c>
/// API surface that Deno Desktop exposes plus a small action set.
/// </summary>
public sealed record NotificationOptions(
    string Title,
    string Body = "",
    string IconPath = "",
    bool Silent = false,
    NotificationUrgency Urgency = NotificationUrgency.Normal,
    string Tag = "",
    IReadOnlyList<NotificationAction>? Actions = null)
{
    public IReadOnlyList<NotificationAction> Actions { get; init; } = Actions ?? Array.Empty<NotificationAction>();
}

public enum MenuItemType
{
    Normal = 0,
    Separator = 1,
    Checkbox = 2,
    Radio = 3,
    Submenu = 4,
}

/// <summary>
/// A node in a native menu tree (application menu or context menu). Mirrors
/// the Electron/Deno menu template so it can be authored from the WebView
/// and serialized across the bridge.
/// </summary>
public sealed record MenuItemTemplate
{
    /// <summary>Stable command id raised on click via <see cref="PlatformEvent.MenuAction"/>.</summary>
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
    public MenuItemType Type { get; init; } = MenuItemType.Normal;
    /// <summary>Standard role (e.g. <c>copy</c>, <c>paste</c>, <c>quit</c>, <c>reload</c>) or empty.</summary>
    public string Role { get; init; } = "";
    /// <summary>Accelerator string such as <c>"CommandOrControl+S"</c>.</summary>
    public string Accelerator { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public bool Visible { get; init; } = true;
    public bool Checked { get; init; }
    public IReadOnlyList<MenuItemTemplate> Submenu { get; init; } = Array.Empty<MenuItemTemplate>();
}

public sealed record MenuTemplate(IReadOnlyList<MenuItemTemplate>? Items = null)
{
    public IReadOnlyList<MenuItemTemplate> Items { get; init; } = Items ?? Array.Empty<MenuItemTemplate>();
}

public abstract record PlatformEvent
{
    public abstract string Name { get; }

    public sealed record AppStart : PlatformEvent { public override string Name => "app_start"; }
    public sealed record FrameRequested : PlatformEvent { public override string Name => "frame_requested"; }
    public sealed record AppShutdown : PlatformEvent { public override string Name => "app_shutdown"; }
    public sealed record SurfaceResized(Surface Surface) : PlatformEvent { public override string Name => "surface_resized"; }
    public sealed record WindowFrameChanged(WindowState State) : PlatformEvent { public override string Name => "window_frame_changed"; }
    public sealed record WindowFocused(ulong WindowId) : PlatformEvent { public override string Name => "window_focused"; }
    public sealed record BridgeReceived(BridgeMessage Message) : PlatformEvent { public override string Name => "bridge_message"; }
    public sealed record TrayAction(uint ItemId) : PlatformEvent { public override string Name => "tray_action"; }

    /// <summary>A native application/context menu item was activated.</summary>
    public sealed record MenuAction(string CommandId) : PlatformEvent { public override string Name => "menu_action"; }

    /// <summary>
    /// A native notification was clicked or one of its action buttons was
    /// pressed. <paramref name="ActionId"/> is empty for a body click.
    /// </summary>
    public sealed record NotificationActivated(uint NotificationId, string ActionId = "") : PlatformEvent { public override string Name => "notification_action"; }
}
