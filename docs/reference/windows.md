---
order: 3
title: Windows
icon: window-maximize
tags: [reference]
---

# Windows

The runtime supports multiple windows. The main window is created
automatically from `AppInfo.MainWindow`; secondary windows can be created
from .NET via `Runtime.CreateWindow` or from JavaScript via
`window.zero.window.create`.

## Creating windows from .NET

```csharp
var info = runtime.CreateWindow(new WindowOptions
{
    Label        = "tools",
    Title        = "Tools",
    DefaultFrame = new RectF(80, 80, 420, 320),
});
runtime.FocusWindow(info.Id);
```

`WindowOptions` mirrors the Zig original:

| Field | Type | Description |
|---|---|---|
| `Id` | `int` | Numeric window id. Auto-assigned when `0`. |
| `Label` | `string` | Stable label for window-state persistence and the automation harness. |
| `Title` | `string` | OS window title. |
| `DefaultFrame` | `RectF` | Initial position and size in DIP units. |

## Creating windows from JavaScript

Enable the `JsWindowApi` flag and grant the `window` permission:

```csharp
var runtime = new Runtime(new RuntimeOptions
{
    Platform    = platform,
    Security    = new SecurityPolicy(
        Permissions: new[] { Permissions.Window },
        Navigation:  new NavigationPolicy(AllowedOrigins: new[] { "zero://app" })),
    JsWindowApi = true,
});
```

```javascript
const win = await window.zero.window.create({
    label:  "tools",
    title:  "Tools",
    width:  420,
    height: 320,
});

const all = await window.zero.window.list();
await window.zero.window.focus(win.id);
await window.zero.window.close(win.id);
```

Window calls are subject to the same origin and permission checks as any
other bridge command.

## Platform limits

| Constant | Value |
|---|---|
| `MaxWindows` | 16 |
| `MaxWindowLabelBytes` | 64 |
| `MaxWindowTitleBytes` | 128 |

## Window state persistence

`IWindowStateStore` persists window geometry between launches. The bundled
`JsonWindowStateStore` writes a JSON document to a configurable directory:

```csharp
var store = new JsonWindowStateStore(AppDirs.StateDirectory("dev.example.hello"));

var runtime = new Runtime(new RuntimeOptions
{
    Platform         = platform,
    WindowStateStore = store,
});
```

When the runtime is constructed:

1. The store is queried for a frame matching the main window's `Label`. If
   found, `AppInfo.MainWindow.DefaultFrame` is replaced and the live
   `HWND`/`NSWindow`/`GtkWindow` is resized via
   `IPlatformServices.SetWindowFrame`.
2. Each subsequent `WindowFrameChanged` event is forwarded to the store.

The persisted record contains:

| Field | Description |
|---|---|
| `Id` | Numeric window id. |
| `Label` | Used for merge matching across runs. |
| `Frame` | Position and size (x, y, width, height). |
| `Maximized` | Whether the window was maximized. |
| `Fullscreen` | Whether the window was fullscreen. |
| `Scale` | Display scale factor. |
| `Open` | Whether the window was open at the time of the snapshot. |
| `Focused` | Whether the window was the key window. |

The store merges by `Label` first and falls back to `Id`, so secondary
windows are preserved alongside the main window. Records with empty or
malformed labels are ignored on load and dropped from the next write.

For one-off restore at construction time use `WindowStateRestoration.Apply`:

```csharp
appInfo = WindowStateRestoration.Apply(appInfo, store);
var platform = WebViewPlatform.CreateForCurrentOs(appInfo);
```

## Window events

Each platform backend emits `WindowFrameChanged`, `SurfaceResized`, and
`WindowFocused` events. The runtime persists them through the configured
store and forwards them through your `OnEvent` callback.

## Raw rendering surface (WebGPU interop)

For GPU interop — handing a window's surface to WebGPU/`wgpu` — call
`Runtime.GetWindowSurface(windowId)`. Unlike the single main-window
`Runtime.Surface`, this resolves a surface for **any** window the runtime
tracks. It throws `WindowNotFoundException` for an unknown id and
`UnsupportedServiceException` when the backend cannot expose a usable handle
(e.g. an unrealized GTK4 window).

```csharp
var surface = runtime.GetWindowSurface(windowId);
// surface.NativeHandle  : the raw handle
// surface.HandleKind    : how to interpret it
// surface.DisplayHandle : companion display ptr on X11/Wayland (else IntPtr.Zero)
```

`Surface.HandleKind` tells a WebGPU surface descriptor which platform variant
to build:

| `HandleKind` | `NativeHandle` | `DisplayHandle` | WebGPU descriptor |
|---|---|---|---|
| `Win32Hwnd` | `HWND` | — | `SurfaceDescriptorFromWindowsHWND` (hwnd + hinstance) |
| `AppKitNSView` | `NSView*` (content view) | — | `SurfaceDescriptorFromMetalLayer` (attach a `CAMetalLayer` to the view) |
| `X11Window` | X11 window XID | X11 `Display*` | `SurfaceDescriptorFromXlibWindow` (display + window) |
| `Wayland` | `wl_surface*` | `wl_display*` | `SurfaceDescriptorFromWaylandSurface` (display + surface) |
| `CefWindow` | per-OS handle (`HWND` / `NSView*` / X11 window) | — | pick the descriptor matching the host OS |
| `Unknown` | — | — | handle not resolvable; do not use |

The Windows, macOS, X11, and CEF backends return live handles. The **GTK4**
backend throws `UnsupportedServiceException`: GTK4 replaced `GdkWindow` with
`GdkSurface` and dropped the public XID / `wl_surface` getters, so WebGPU
interop currently requires the GTK3 stack (WebKit2GTK 4.x). macOS hands back
the window's content view (`NSView*`); create a `CAMetalLayer`, set it as the
view's layer, and pass that to the Metal-layer descriptor.
