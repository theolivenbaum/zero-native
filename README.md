# zero-native (.NET 10 port)

Modern .NET 10 / C# port of the original Zig **zero-native** framework. Build
cross-platform native desktop apps with a web UI: choose between the system
WebView (WebView2 / WKWebView / WebKitGTK) and the Chromium Embedded
Framework, talk to .NET from JavaScript over a small JSON bridge, and ship
through `dotnet publish`.

The original Zig sources live in [`.reference/`](./.reference/) and remain
authoritative for behaviour. This branch ports the API surface to idiomatic
C# 12+ targeting `net10.0` (with `net10.0-windows10.0.19041.0` for the
WebView2 backend).

## Packages

| Package           | Purpose                                                                 | Platforms                                            |
| ----------------- | ----------------------------------------------------------------------- | ---------------------------------------------------- |
| `ZeroNative.Core` | Cross-platform abstractions: runtime, bridge, security, manifest types. | All `net10.0`                                        |
| `ZeroNative`      | Unified system-WebView host. Uses WebView2 / WKWebView / WebKitGTK.     | Windows x64+arm64, macOS x64+arm64, Linux x64+arm64  |
| `ZeroNative.Cef`  | CEF (Chromium Embedded Framework) host based on CefGlue.                | Windows x64+arm64, Linux x64+arm64, macOS x64        |

Install one host package — `ZeroNative` (system WebView) **or**
`ZeroNative.Cef`. `ZeroNative.Core` is a transitive dependency of both and
rarely referenced on its own (mainly for headless test suites that drive
`NullPlatform` directly).

```xml
<ItemGroup>
  <PackageReference Include="ZeroNative" Version="*" />
</ItemGroup>
```

## Table of contents

1. [Hello, zero-native](#hello-zero-native)
2. [Project scaffolding](#project-scaffolding)
3. [App identity (`AppInfo`)](#app-identity-appinfo)
4. [Building an `App`](#building-an-app)
5. [Loading content (`WebViewSource`)](#loading-content-webviewsource)
6. [Choosing a web engine](#choosing-a-web-engine)
7. [The bridge: calling .NET from JS](#the-bridge-calling-net-from-js)
8. [Security: origins, permissions, navigation](#security-origins-permissions-navigation)
9. [Built-in bridge commands](#built-in-bridge-commands)
10. [Multi-window apps](#multi-window-apps)
11. [Dialogs, tray, and clipboard](#dialogs-tray-and-clipboard)
12. [Window state persistence](#window-state-persistence)
13. [Tracing and panic capture](#tracing-and-panic-capture)
14. [Dev server / hot reload](#dev-server--hot-reload)
15. [In-process Kestrel data plane](#in-process-kestrel-data-plane)
16. [`app.json` manifest](#appjson-manifest)
17. [Automation harness](#automation-harness)
18. [Modules and extensions](#modules-and-extensions)
19. [Building, testing, and packing](#building-testing-and-packing)
20. [Publishing and distribution](#publishing-and-distribution)
21. [Solution layout](#solution-layout)
22. [Architecture](#architecture)

## Hello, zero-native

```csharp
using ZeroNative;
using ZeroNative.Platform;
using ZeroNative.Primitives;
using ZeroNative.Runtime;

var appInfo = new AppInfo
{
    AppName    = "Hello",
    BundleId   = "dev.example.hello",
    MainWindow = new WindowOptions
    {
        DefaultFrame = new RectF(0, 0, 960, 600),
    },
};

var platform = WebViewPlatform.CreateForCurrentOs(appInfo);
var runtime  = new Runtime(new RuntimeOptions { Platform = platform });
var app      = new AppBuilder()
    .Named("hello")
    .WithSource(WebViewSource.Html("<h1>Hello, zero-native</h1>"))
    .Build();

runtime.Run(app);   // blocks on the native event loop
```

That's a complete app: a native window with WebView2 / WKWebView / WebKitGTK
showing inline HTML, served at the `zero://inline` origin. `runtime.Run`
enters the OS event loop and returns when the last window closes.

## Project scaffolding

The fastest way to get going is the `dotnet new` template:

```bash
dotnet new install ZeroNative.Templates
dotnet new zero-native-app -n MyApp --BundleId dev.example.myapp
cd MyApp
dotnet run
```

The template scaffolds `Program.cs`, an `app.json` manifest, and a static
`wwwroot/index.html` served through the `zero://app/` scheme. Pass
`--UseCef` to scaffold against `ZeroNative.Cef` instead.

## App identity (`AppInfo`)

`AppInfo` is the once-and-done identity record consumed by the platform
constructor. It carries everything that has to be known *before* a native
window is created (bundle id for macOS, default window geometry, etc).

```csharp
var appInfo = new AppInfo
{
    AppName     = "Hello",
    WindowTitle = "Hello, world",
    BundleId    = "dev.example.hello",
    MainWindow  = new WindowOptions
    {
        Id           = 1,
        Label        = "main",
        Title        = "Hello",
        DefaultFrame = new RectF(0, 0, 960, 600),
    },
};
```

| Field         | Type            | Description                                                                 |
| ------------- | --------------- | --------------------------------------------------------------------------- |
| `AppName`     | `string`        | Logical app name. Surfaces in traces, automation snapshots, log paths.     |
| `WindowTitle` | `string`        | Default title for the primary window.                                       |
| `BundleId`    | `string`        | Reverse-DNS identifier; used by the macOS bundler and packaging.            |
| `MainWindow`  | `WindowOptions` | Id, label, title, and `DefaultFrame` for the primary window (DIP units).    |

The `Label` is what `JsonWindowStateStore` and the automation harness use
to identify the window across restarts — keep it stable.

## Building an `App`

`AppBuilder` is the canonical way to construct an `App`. Everything except
the source is optional:

```csharp
var app = new AppBuilder()
    .Named("hello")
    .WithSource(WebViewSource.Html("<h1>Hello</h1>"))
    .OnStart(rt    => Console.Error.WriteLine("started"))
    .OnEvent((rt, e) => Console.Error.WriteLine($"event: {e}"))
    .OnStop(rt     => Console.Error.WriteLine("stopped"))
    .Build();
```

Lifecycle hooks (`OnStart` / `OnEvent` / `OnStop`) are how the host
application sees runtime events — bridge traffic, window state changes,
shutdown — without depending on a particular UI framework.

## Loading content (`WebViewSource`)

Three constructors, each mapped to the same Zig original:

```csharp
WebViewSource.Html("<h1>Inline HTML</h1>");
WebViewSource.Url("http://127.0.0.1:5173");
WebViewSource.Assets(new WebViewAssetSource
{
    RootPath    = "wwwroot",
    Entry       = "index.html",
    Origin      = "zero://app",
    SpaFallback = true,
});
```

| Source             | Behaviour                                                                            |
| ------------------ | ------------------------------------------------------------------------------------ |
| `Html(content)`    | Inline HTML, served as `zero://inline`. Good for samples and built-in chrome.        |
| `Url(uri)`         | Loads a remote URL or `file://` path. Useful for dev servers.                        |
| `Assets(options)`  | Serves a local file tree through a custom origin via the shared `AssetServer`.       |

`Assets` is the production default for SPAs:

- `Origin` must be registered with the WebView so the scheme handler can
  resolve requests (`zero://app/` by default).
- `SpaFallback=true` returns `Entry` for any path that does not resolve
  to a file on disk — React Router, Next.js static export, and similar
  client-side routers keep working.
- The `AssetServer` rejects path traversal (`..` outside the root), sniffs
  content type by file extension, and is consumed by every backend's
  resource handler (WebView2, WKWebView, WebKitGTK, CEF).

## Choosing a web engine

```csharp
// System WebView (WebView2 / WKWebView / WebKitGTK)
using ZeroNative.Platform;
var platform = WebViewPlatform.CreateForCurrentOs(appInfo);

// CEF (Chromium Embedded Framework)
using ZeroNative.Cef;
var platform = CefPlatform.CreateForCurrentOs(appInfo, new CefPlatformOptions
{
    AssetScheme  = "zero",   // matches WebViewSource.Assets.Origin scheme
    CefDirectory = null,     // null → use CefGlue's per-RID binaries
});
```

The `AppBuilder`, `Runtime`, `BridgeDispatcher`, and `SecurityPolicy` are
identical regardless of engine. The factory line is the only thing that
changes.

| Consideration         | System WebView                              | CEF                                                     |
| --------------------- | ------------------------------------------- | ------------------------------------------------------- |
| Bundle size           | Minimal — uses the OS browser               | Large — CEF binaries are tens of MB per RID             |
| Rendering consistency | Varies by OS version                        | Consistent if you ship the same CEF build               |
| Startup time          | Fastest                                     | Slower because CEF initialises Chromium                 |
| Best fit              | Small apps, OS-native footprint             | Apps needing Chromium parity or tight rendering control |

CEF's per-RID binaries are pulled transitively via
`chromiumembeddedframework.runtime.*` / `cef.redist.*` for `win-x64`,
`win-arm64`, `linux-x64`, `linux-arm64`, and `osx-x64`. macOS arm64 is the
lone gap — run `tools/stage-cef-macos-arm64.sh` and point
`CefPlatformOptions.CefDirectory` at the staged folder.

## The bridge: calling .NET from JS

The bridge is a JSON request/response channel. JavaScript calls
`window.zero.invoke(command, payload)`; the runtime routes it to a
registered .NET handler under a per-command policy.

### Wire format

```jsonc
// request
{ "id": "<string>", "command": "<dotted.name>", "payload": <any-json> }

// response (success)
{ "id": "<id>", "ok": true, "result": <any-json> }

// response (error)
{ "id": "<id>", "ok": false, "error": { "code": "<code>", "message": "..." } }
```

`window.zero` is injected at document-create, before any page script runs,
by the shared `BridgeJavascript` shim.

### Registering handlers

`BridgeHandler` is the synchronous form; `AsyncBridgeHandler` is async.
The dispatcher prefers the async overload when both are registered.

```csharp
using ZeroNative.Bridge;
using ZeroNative.Primitives;

var registry = new BridgeRegistry()
    .Register(new BridgeHandler("native.ping", invocation =>
    {
        // invocation.Request.Payload is the raw JSON payload string.
        // Return any JSON-serializable value as a string.
        return $"{{\"pong\":true,\"echo\":{invocation.Request.Payload}}}";
    }))
    .Register(new BridgeHandler("native.greet", invocation =>
    {
        // JsonUtilities.StringField pulls a field out without a full parse,
        // and EncodeString safely quotes/escapes for return values.
        var name = JsonUtilities.StringField(invocation.Request.Payload, "name") ?? "world";
        return JsonUtilities.EncodeString($"hello, {name}");
    }))
    .Register(new AsyncBridgeHandler("native.slow", async (invocation, responder) =>
    {
        await Task.Delay(50);
        // Send the JSON-encoded result back through the responder. The runtime
        // routes it to the originating window via IPlatformServices.CompleteWindowBridge.
        await responder.Success(invocation.Request.Id, "{\"done\":true}");
    }));
```

Every handler receives a `BridgeInvocation`:

| Field               | Description                                                  |
| ------------------- | ------------------------------------------------------------ |
| `Request.Id`        | Caller-provided request id (max 64 bytes).                   |
| `Request.Command`   | Command name (max 128 bytes).                                |
| `Request.Payload`   | Raw JSON payload string.                                     |
| `Source.Origin`     | Origin of the requesting page (e.g. `zero://app`).           |
| `Source.WindowId`   | The window that issued the call.                             |

### Wiring the dispatcher

```csharp
var dispatcher = new BridgeDispatcher
{
    Policy = new BridgePolicy(
        Enabled: true,
        Commands: new[]
        {
            new BridgeCommandPolicy("native.ping",  Origins: new[] { "zero://app" }),
            new BridgeCommandPolicy("native.greet", Origins: new[] { "zero://app" }),
            new BridgeCommandPolicy("native.slow",  Origins: new[] { "zero://app" }),
        }),
    Registry = registry,
};

var runtime = new Runtime(new RuntimeOptions
{
    Platform         = platform,
    BridgeDispatcher = dispatcher,
});
```

Every command is default-deny: registering the handler is not enough — it
also has to appear in `Policy.Commands` with an allowed origin.

### Calling from JavaScript

```javascript
const result = await window.zero.invoke("native.greet", { name: "Aaron" });
// → "hello, Aaron"

try {
    await window.zero.invoke("nope.unknown", null);
} catch (err) {
    console.error(err.code, err.message); // → "unknown_command", "..."
}
```

### Size limits

| Constant            | Value  |
| ------------------- | ------ |
| `MaxMessageBytes`   | 16 KiB |
| `MaxResponseBytes`  | 16 KiB |
| `MaxResultBytes`    | 12 KiB |
| `MaxIdBytes`        | 64     |
| `MaxCommandBytes`   | 128    |

### Error codes

| Code                 | Cause                                          |
| -------------------- | ---------------------------------------------- |
| `invalid_request`    | Malformed JSON message.                        |
| `unknown_command`    | No handler registered for this name.           |
| `permission_denied`  | Origin or permission check failed.             |
| `handler_failed`     | Handler threw or returned non-JSON.            |
| `payload_too_large`  | Message exceeds `MaxMessageBytes`.             |
| `internal_error`     | Unexpected runtime error.                      |

## Security: origins, permissions, navigation

`SecurityPolicy` is the defense-in-depth layer. The WebView is untrusted
by default and every native power is opt-in.

```csharp
using ZeroNative.Security;

var security = new SecurityPolicy(
    Permissions: new[] { Permissions.Window, Permissions.Clipboard },
    Navigation:  new NavigationPolicy(
        AllowedOrigins: new[] { "zero://app" },
        ExternalLinks:  new ExternalLinkPolicy(
            Action:      ExternalLinkAction.OpenSystemBrowser,
            AllowedUrls: new[] { "https://example.com/docs/*" })));

var runtime = new Runtime(new RuntimeOptions
{
    Platform = platform,
    Security = security,
});
```

### Permissions

Permissions are runtime grants checked before native commands execute:

| Permission              | Grants                                            |
| ----------------------- | ------------------------------------------------- |
| `Permissions.Window`    | `window` — window create / focus / close          |
| `Permissions.Filesystem`| `filesystem` — file system access from bridge     |
| `Permissions.Clipboard` | `clipboard` — clipboard read / write              |
| `Permissions.Network`   | `network` — native HTTP / socket access           |

Custom permissions are plain strings using reverse-DNS names
(`"com.example.my-permission"`). Use the smallest set that covers the app.

### Navigation

Main-frame navigation is allowlisted. Packaged assets use `zero://app`,
inline HTML uses `zero://inline`, and a dev server should list its exact
origin. `SecurityPolicy.DecideNavigation(url)` returns one of:

- `NavigationDecision.AllowInline` — load the URL in the WebView.
- `NavigationDecision.OpenExternally` — cancel and hand off to the OS.
- `NavigationDecision.Block` — cancel outright.

Backends call `DecideNavigation` from their navigation-policy callbacks
(`NavigationStarting` / `NewWindowRequested` on WebView2,
`decide-policy` on WebKitGTK, `OnBeforeBrowse` on CEF).

External-link wildcards only match as a trailing `/*`. Keep prefixes tight.

### CSP

zero-native does **not** inject a Content Security Policy. Set one in your
HTML for packaged assets:

```html
<meta http-equiv="Content-Security-Policy"
      content="default-src 'self'; script-src 'self'; style-src 'self';
               img-src 'self' data:; connect-src 'self'">
```

## Built-in bridge commands

The runtime ships built-in commands under two namespaces:

- `zero-native.window.*` — `list`, `create`, `focus`, `close`
- `zero-native.dialog.*` — `openFile`, `saveFile`, `showMessage`

### Enabling the JS window API

The shortcut is `JsWindowApi = true`, which permits the built-in window
commands from any allowed origin with the `window` permission:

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

### Built-in dialog commands

Dialog commands are **always default-deny**. List each one explicitly via
`BuiltinBridge`:

```csharp
RuntimeOptions.BuiltinBridge = new BridgePolicy(
    Enabled: true,
    Commands: new[]
    {
        new BridgeCommandPolicy(
            Name: "zero-native.window.create",
            Permissions: new[] { Permissions.Window },
            Origins:     new[] { "zero://app" }),
        new BridgeCommandPolicy(
            Name:    "zero-native.dialog.openFile",
            Origins: new[] { "zero://app" }),
        new BridgeCommandPolicy(
            Name:    "zero-native.dialog.showMessage",
            Origins: new[] { "zero://app" }),
    });
```

```javascript
const path = await window.zero.invoke('zero-native.dialog.openFile', {
    title:   'Pick a file',
    filters: [{ name: 'Images', extensions: ['png', 'jpg'] }],
});
```

## Multi-window apps

```csharp
var info = runtime.CreateWindow(new WindowOptions
{
    Label        = "tools",
    Title        = "Tools",
    DefaultFrame = new RectF(80, 80, 420, 320),
});
runtime.FocusWindow(info.Id);

foreach (var window in runtime.ListWindows())
    Console.WriteLine($"{window.Id}: {window.Title}");

runtime.CloseWindow(info.Id);
```

Each backend creates a real OS window:

- **Windows** — Win32 `HWND` with its own `CoreWebView2Controller`.
- **macOS** — `NSWindow` with one WKWebView per window against the shared `WKWebViewConfiguration`.
- **Linux** — GTK toplevel + WebKitGTK widget (GTK3 or GTK4).
- **CEF** — `CefBrowserHost.CreateBrowser` per window against the shared context.

Bridge messages carry the originating window id, so multi-window responses
route correctly via `IPlatformServices.CompleteWindowBridge`.

### Platform limits

| Constant              | Value |
| --------------------- | ----- |
| `MaxWindows`          | 16    |
| `MaxWindowLabelBytes` | 64    |
| `MaxWindowTitleBytes` | 128   |

## Dialogs, tray, and clipboard

`IPlatformServices` exposes the OS shell affordances and is reachable via
`platform.Services` (or, more idiomatically, from a bridge handler that
captures `platform` in its closure).

### File and message dialogs

```csharp
var result = platform.Services.ShowOpenDialog(new OpenDialogOptions
{
    Title   = "Pick a file",
    Filters = new[]
    {
        new FileFilter("Images", new[] { "png", "jpg", "webp" }),
        new FileFilter("All",    new[] { "*" }),
    },
    AllowMultiple = true,
});

// An empty result.Paths means the user cancelled.
if (result.Paths.Count == 0) return;
foreach (var path in result.Paths) Console.WriteLine(path);

var saved = platform.Services.ShowSaveDialog(new SaveDialogOptions
{
    Title       = "Save as…",
    DefaultName = "report.pdf",
});

var clicked = platform.Services.ShowMessageDialog(new MessageDialogOptions
{
    Title         = "Heads up",
    Message       = "Saved successfully.",
    PrimaryButton = "OK",
});
// clicked is MessageDialogResult.Primary / Secondary / Tertiary
```

Per-OS implementation:

| OS      | Backend                                                                                                     |
| ------- | ----------------------------------------------------------------------------------------------------------- |
| Windows | Modern `IFileOpenDialog` / `IFileSaveDialog` Shell COM, with `GetOpenFileNameW` as a fallback. `MessageBoxW` for alerts. |
| macOS   | `NSOpenPanel` / `NSSavePanel` / `NSAlert`.                                                                  |
| Linux   | `GtkFileDialog` / `GtkAlertDialog` (GTK4) or `GtkFileChooserDialog` / `GtkMessageDialog` (GTK3).            |

### System tray

```csharp
platform.Services.CreateTray(new TrayOptions
{
    IconPath = "assets/tray.png",
    Tooltip  = "My App",
    Items = new[]
    {
        new TrayMenuItem(1, "Show window"),
        new TrayMenuItem(2, "Quit"),
    },
});

// Later, swap the menu without recreating the tray:
platform.Services.UpdateTrayMenu(new[]
{
    new TrayMenuItem(1, "Hide window"),
    new TrayMenuItem(0, Separator: true),
    new TrayMenuItem(2, "Quit"),
});
```

Tray clicks surface as `PlatformEvent.TrayAction(itemId)`, and the runtime
forwards them through your `OnEvent` callback. Per-OS:

| OS      | Backend                                                                                                |
| ------- | ------------------------------------------------------------------------------------------------------ |
| Windows | `Shell_NotifyIconW` + `CreatePopupMenu` / `TrackPopupMenu`.                                            |
| macOS   | `NSStatusBar` + `NSStatusItem` + `NSMenu`.                                                             |
| Linux   | `libayatana-appindicator3-1`. Probed at runtime; raises `UnsupportedServiceException` when missing.    |

### Clipboard

Text, file URIs, and image bytes round-trip on all three OSes:

```csharp
// Text
platform.Services.WriteClipboard("hello");
var text = platform.Services.ReadClipboard();

// Files
platform.Services.WriteClipboardFiles(new[] { "/Users/me/file.png" });
var files = platform.Services.ReadClipboardFiles();

// Images (PNG bytes)
platform.Services.WriteClipboardImage(pngBytes);
var image = platform.Services.ReadClipboardImage();
```

Per-OS:

| OS      | Backend                                                                              |
| ------- | ------------------------------------------------------------------------------------ |
| Windows | `OpenClipboard` + `CF_UNICODETEXT` / `CF_HDROP` / `CF_DIB`.                          |
| macOS   | `NSPasteboard` with `public.utf8-plain-text`, `public.file-url`, `public.png`.       |
| Linux   | `gtk_clipboard_*` (GTK3) or `gdk_clipboard_*` + content providers (GTK4).            |

## Window state persistence

`IWindowStateStore` persists window geometry between launches. The bundled
`JsonWindowStateStore` writes a JSON document to a configurable directory
(typically obtained from `AppDirs.GetStateDirectory`):

```csharp
var store = new JsonWindowStateStore(AppDirs.GetStateDirectory("dev.example.hello"));

var runtime = new Runtime(new RuntimeOptions
{
    Platform         = platform,
    WindowStateStore = store,
});
```

When the runtime is constructed:

1. The store is queried for a frame matching the main window's `Label`. If
   found, `AppInfo.MainWindow.DefaultFrame` is replaced and the live
   `HWND` / `NSWindow` / `GtkWindow` is resized via
   `IPlatformServices.SetWindowFrame`.
2. Each subsequent `WindowFrameChanged` event is forwarded to the store.

The store merges records by `Label` first and falls back to `Id`, so
secondary windows are preserved alongside the main window.

For one-off restore at construction time use `WindowStateRestoration.Apply`:

```csharp
appInfo = WindowStateRestoration.Apply(appInfo, store);
var platform = WebViewPlatform.CreateForCurrentOs(appInfo);
```

## Tracing and panic capture

Every lifecycle event flows through a trace sink. The `TraceSinks` helpers
cover the common shapes:

```csharp
using ZeroNative.Runtime;

var runtime = new Runtime(new RuntimeOptions
{
    Platform  = platform,
    TraceSink = TraceSinks.Tee(
        TraceSinks.Console,
        TraceSinks.JsonFile("logs/app.jsonl"),
        TraceSinks.WithMinLevel("warn", TraceSinks.Console)),
});
```

| Helper                                | Output                                                          |
| ------------------------------------- | --------------------------------------------------------------- |
| `TraceSinks.Console`                  | Plain text to stderr (a `static` property).                     |
| `TraceSinks.JsonFile(path)`           | ndjson — one record per line.                                   |
| `TraceSinks.Tee(a, b, …)`             | Fan-out to multiple sinks.                                      |
| `TraceSinks.WithMinLevel(lvl, inner)` | Drops records below `lvl` (`"info"`, `"warn"`, `"error"`, …).   |
| `TraceSinks.Null`                     | Discards everything (useful in tests).                          |
| `TraceSinks.FromLogger(emit)`         | Adapts `Microsoft.Extensions.Logging.ILogger` without a Core dep. |

### Crash artefacts

`PanicCapture.Install` subscribes to `AppDomain.UnhandledException` and
writes `last-panic.txt` + an ndjson trace line on the way out:

```csharp
using ZeroNative.Debug;

var paths = PanicCapture.Install(appInfo.AppName);
// → logs/dev.example.hello/last-panic.txt and zero-native.jsonl
```

`AppDirs.GetLogDirectory(appName)` honours `ZERO_NATIVE_LOG_DIR` plus the
per-OS standard locations (`%LOCALAPPDATA%`, `~/Library/Logs`,
`$XDG_STATE_HOME`).

## Dev server / hot reload

`ZeroNative.Tooling.DevServer` mirrors the Zig `tooling/dev.zig` helper.
It parses a dev URL, optionally spawns the dev command, polls until the
server answers a 2xx/3xx response, and returns a handle that owns the child
process.

```csharp
using ZeroNative.Tooling;

await using var dev = await DevServer.StartAsync(new DevServerOptions
{
    Url     = "http://127.0.0.1:5173",
    Command = "npm run dev",
    Cwd     = "frontend",
    Timeout = TimeSpan.FromSeconds(15),
});

var source = WebViewSource.Url(dev.ResolvedUrl);
```

The common pattern is to flip on an env var:

```csharp
var devUrl = Environment.GetEnvironmentVariable("ZERO_NATIVE_FRONTEND_URL");

WebViewSource source = devUrl is { Length: > 0 }
    ? WebViewSource.Url(devUrl)
    : WebViewSource.Assets(new WebViewAssetSource
      {
          RootPath = "wwwroot",
          Entry    = "index.html",
          Origin   = "zero://app",
      });
```

Don't forget to add the dev origin to `NavigationPolicy.AllowedOrigins`
during development (separately from the production policy).

## In-process Kestrel data plane

For apps that need a real ASP.NET back end inside the same process, see
[`samples/ZeroNative.Sample.Kestrel`](./samples/ZeroNative.Sample.Kestrel).
It boots a `WebApplication.CreateSlimBuilder` on `127.0.0.1:0`, narrows
`NavigationPolicy.AllowedOrigins` to the resolved origin, and points
`WebViewSource.Url(…)` at it. The frontend then calls `/api/echo` via
`fetch` while still using `window.zero.invoke(...)` for bridge commands.

## `app.json` manifest

`AppManifestJson.Load(path)` reads a JSON document that mirrors the Zig
`app.zon` schema (snake_case keys; version with pre-release/build; identity,
bridge commands, security policy, frontend dev config, windows, CEF, package,
updates). The template ships an example `app.json`.

The manifest is optional — every value can be supplied directly in code via
`AppInfo`, `WindowOptions`, `SecurityPolicy`, etc. The manifest is most
useful for the `dotnet new` template, the `doctor`-style smoke tests, and
for keeping non-code configuration out of `Program.cs`.

## Automation harness

`AutomationServer` mirrors the Zig `src/automation/` subsystem. It reads
text commands from a queue file (`reload` / `wait` / `bridge`) and writes
snapshots back to a configurable directory. It runs alongside the runtime
rather than as a `RuntimeOptions` field — typical use is a host loop that
pulls commands, drives the runtime, and publishes results.

```csharp
using ZeroNative.Automation;

var server = new AutomationServer("tmp/automation", appName: "MyApp");

// Drain queued commands and apply them to the runtime.
while (server.TakeCommand() is { } cmd)
{
    var parsed = AutomationProtocol.Parse(cmd);
    // parsed.Kind ∈ { Reload, Wait, Bridge }
    // dispatch into your runtime here…
}

// Publish a snapshot back for the test driver to read.
server.Publish(runtime.BuildAutomationInput());
```

`Runtime.BuildAutomationInput()` produces a window-list-plus-diagnostics
snapshot that the harness writes as `snapshot.txt`, `accessibility.txt`,
and `windows.txt` under the configured directory.

## Modules and extensions

`ZeroNative.Extensions` is an opt-in module registry. Modules expose
`OnStart` / `OnStop` / `OnCommand` hooks, get topologically ordered by their
declared `Dependencies`, and dispatch targeted or broadcast commands.
Like the automation server, the registry is independent of `RuntimeOptions`
— wire it up alongside the runtime:

```csharp
using ZeroNative.Extensions;

var analytics = new DelegateModule(new ModuleInfo
{
    Id           = 1,
    Name         = "analytics",
    Capabilities = new[] { Capability.Network() },
})
{
    OnStart = ctx => { /* connect */ },
    OnStop  = ctx => { /* flush + close */ },
    OnCommand = (ctx, cmd) =>
    {
        if (cmd.Name == "track") { /* … */ }
    },
};

var registry = new ModuleRegistry(new IModule[] { analytics });
registry.Validate();

var ctx = new ExtensionRuntimeContext(platform.Name);
registry.StartAll(ctx);

// dispatch a command to a single module by id (Target=1), or broadcast (no Target):
registry.DispatchCommand(ctx, new ExtensionCommand("track", Target: 1));

// before runtime exits:
registry.StopAll(ctx);
```

Errors thrown from a module's `OnStart` surface as `ModuleFailedException`
with the originating id attached.

## Building, testing, and packing

```bash
dotnet restore
dotnet build              # builds the entire solution
dotnet test               # runs the xUnit tests
dotnet pack -c Release src/ZeroNative/ZeroNative.csproj
dotnet pack -c Release src/ZeroNative.Cef/ZeroNative.Cef.csproj
```

The `net10.0-windows10.0.19041.0` target framework needs
`EnableWindowsTargeting=true` to build on non-Windows machines — already
set in `src/ZeroNative/ZeroNative.csproj`.

## Publishing and distribution

### Per-RID publish

```bash
dotnet publish -c Release -r win-x64     --self-contained
dotnet publish -c Release -r osx-arm64   -p:ZeroNativeBundleApp=true -p:ZeroNativeBundleId=dev.example.hello
dotnet publish -c Release -r linux-x64   --self-contained
```

The sample projects declare the full RID set via `<RuntimeIdentifiers>`.
For a fat macOS binary, run both `osx-x64` and `osx-arm64` and combine the
outputs with `lipo -create -output …`.

### macOS `.app` bundles

`ZeroNative.AppBundle.targets` is shipped under `build/` in the NuGet and
is auto-imported. Two MSBuild properties drive it:

```xml
<PropertyGroup>
  <ZeroNativeBundleApp>true</ZeroNativeBundleApp>
  <ZeroNativeBundleId>dev.example.hello</ZeroNativeBundleId>
  <ZeroNativeBundleVersion>1.0.0</ZeroNativeBundleVersion>
</PropertyGroup>
```

A `dotnet publish -c Release -r osx-arm64` then assembles
`Hello.app/Contents/{MacOS,Resources}` with a generated `Info.plist` next
to the published binary. Codesigning and notarization remain out-of-band.

### Velopack installers and auto-updates

[Velopack](https://velopack.io) produces a `Setup.exe`, `.app`, AppImage,
or `.deb` from the same `dotnet publish` output and ships an in-app
`UpdateManager`. Bootstrap it before `Runtime.Run`:

```csharp
using Velopack;

VelopackApp.Build()
    .WithFirstRun(_ => { /* welcome window, analytics opt-in, … */ })
    .Run();

// …existing AppInfo / platform / runtime / app setup here…

runtime.Run(app);
```

The full walkthrough lives in [`docs/guides/velopack.md`](./docs/guides/velopack.md).

### CEF macOS arm64 staging

```bash
tools/stage-cef-macos-arm64.sh \
    --version 120.1.0+g0ab1d8a+chromium-120.0.6099.71 \
    ./bin/Release/net10.0/osx-arm64/publish
```

The script downloads `cef-builds.spotifycdn.com/cef_binary_*_macosarm64.tar.bz2`
and stages the Release + Resources payload under
`runtimes/osx-arm64/native/`. Point `CefPlatformOptions.CefDirectory` at
the staged folder for framework-dependent publish.

## Solution layout

```
src/
  ZeroNative.Core/          # platform-agnostic library
  ZeroNative/               # system WebView host
    Windows/                # WebView2 backend
    MacOS/                  # WKWebView backend
    Linux/                  # WebKitGTK backend (GTK3 + GTK4)
  ZeroNative.Cef/           # CEF host (CefGlue.Common 120.x)
  ZeroNative.Templates/     # `dotnet new zero-native-app`
samples/
  ZeroNative.Sample/         # WebView sample with bridge demo
  ZeroNative.Sample.Cef/     # CEF sample
  ZeroNative.Sample.Kestrel/ # WebView + in-process Kestrel data plane
tests/
  ZeroNative.Core.Tests/    # xUnit tests
docs/                       # Neko Markdown documentation site
.reference/                 # original Zig sources (read-only reference)
```

## Architecture

```
                              host application
                                     │
                          ┌──────────┴──────────┐
                          │                     │
                          ▼                     ▼
                ┌──────────────────┐   ┌──────────────────┐
                │ AppBuilder + App │   │ BridgeRegistry + │
                │  (Core)          │   │ BridgeDispatcher │
                └────────┬─────────┘   └────────┬─────────┘
                         │                      │
                         └──────────┬───────────┘
                                    ▼
                          ┌──────────────────┐
                          │     Runtime      │  ── trace ──▶  TraceSinks
                          │     (Core)       │  ── state ──▶  IWindowStateStore
                          │                  │  ── auto  ──▶  AutomationServer
                          └────────┬─────────┘
                                   │
                                   ▼
                          ┌──────────────────┐
                          │ IPlatform        │
                          │ IPlatformServices│ (clipboard / dialogs / tray)
                          └────────┬─────────┘
                                   │
        ┌──────────────────────────┼──────────────────────────┐
        ▼                          ▼                          ▼
┌─────────────────┐       ┌─────────────────┐         ┌─────────────────┐
│ WebView2 (Win)  │       │ WKWebView (mac) │         │ WebKitGTK (Lin) │
└─────────────────┘       └─────────────────┘         └─────────────────┘
                                  +
                          ┌─────────────────┐
                          │ CEF (CefGlue)   │     ── ZeroNative.Cef
                          └─────────────────┘
```

- `ZeroNative.Core` owns the lifecycle, bridge, and security abstractions
  and never references any native API. It's AOT-friendly
  (`IsAotCompatible=true`, `IsTrimmable=true`) and uses
  `JsonSerializerContext` for the JSON code paths.
- `ZeroNative` hosts the system WebView per OS and registers an
  `IPlatform` + `IPlatformServices`.
- `ZeroNative.Cef` provides a CEF-backed `IPlatform`.
- Both host packages register a custom asset scheme (`zero://app/` by
  default) so app bundles ship as plain folders.

## Documentation

The Markdown documentation site under [`docs/`](./docs/) renders with
[Neko](https://github.com/theolivenbaum/neko):

```bash
dotnet tool install --global Neko
cd docs && neko build -o .neko
```

The `.github/workflows/dotnet.yml` `docs` job runs the same `neko build`
and uploads the static output as a workflow artifact ready for GitHub
Pages. The original Next.js MDX site is preserved in `.reference/docs/`.

Reference pages:

- [Quick Start](./docs/guides/quick-start.md)
- [Frontend Projects](./docs/guides/frontend.md)
- [Packaging](./docs/guides/packaging.md) · [Velopack](./docs/guides/velopack.md)
- [App Model](./docs/reference/app-model.md) · [Bridge](./docs/reference/bridge.md) · [Windows](./docs/reference/windows.md) · [Security](./docs/reference/security.md)
- [Dialogs and Tray](./docs/reference/dialogs.md) · [Web Engines](./docs/reference/web-engines.md)
- [Manifest](./docs/reference/manifest.md) · [Automation](./docs/reference/automation.md) · [Extensions](./docs/reference/extensions.md)
- [Embedding](./docs/reference/embed.md) · [Debugging](./docs/reference/debugging.md)

## Status

Initial port complete. Core abstractions (runtime, bridge, security,
manifest), all four platform backends (WebView2 / WKWebView / WebKitGTK
GTK3+GTK4 / CefGlue), multi-window, dialogs, tray, clipboard
(text / file / image on every OS — Linux now round-trips images and file
URIs on both GTK ABIs), navigation policy, asset serving, automation
harness, module registry, and AOT-ready JSON paths are all in place.

See [`TODO.md`](./TODO.md) for the historical work list and the small set
of remaining out-of-process follow-ups (CEF on Wayland, CefGlue
`osx-arm64`, GitHub-hosted arm64 runners).
