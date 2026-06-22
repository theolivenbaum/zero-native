# TODO

Open work to bring the .NET 10 port to parity with the original Zig
implementation. Items are roughly grouped by subsystem and ordered by impact.

> Completed items are marked `[x]`; this file is updated as work lands.

---

## Parity with Deno Desktop & current zero-native

This section tracks the gap between the C# port and two moving targets:
the new **Deno Desktop** framework (<https://docs.deno.com/runtime/desktop/>,
shipping in Deno 2.9) and the **current zero-native** project
(<https://zero-native.dev/>). The original Zig→.NET port (everything below
this section) is complete; these are the *new* capabilities those projects
expose that the C# port did not yet have. Electron-specific extras are
tracked separately in [`TODO-ELECTRON-PARITY.md`](./TODO-ELECTRON-PARITY.md);
items here are scoped to what Deno Desktop / zero-native actually ship.

Findings are grouped by priority. **P0** = core surface a Deno-Desktop /
zero-native user expects out of the box; **P1** = important for real apps;
**P2** = nice-to-have / niche.

### P0 — core runtime surface

- [x] **`BrowserWindow`-style runtime window control.** Deno exposes
      `show()`/`hide()`/`focus()`/`close()`/`reload()`/`setTitle()`/
      `setSize()`/`setPosition()`/`setResizable()`/`setAlwaysOnTop()`/
      `navigate()`/`executeJs()` on every window. The C# port only had
      `focus`/`close`/`create`/`list` + an internal `SetWindowFrame`.
      **Landed (Core):** `IPlatformServices` gained `ShowWindow`,
      `HideWindow`, `SetWindowTitle`, `SetWindowResizable`,
      `SetWindowAlwaysOnTop`, `ReloadWindow`, `NavigateWindow`, and
      `ExecuteJavaScript`; `Runtime` surfaces them and bridge commands
      `zero-native.window.{show,hide,setTitle,setSize,setPosition,
      setResizable,setAlwaysOnTop,reload,navigate,executeJs}` are wired
      through the JS shim, gated by the `window` permission, and covered
      by `NullPlatform` + tests. **Native backends:** see "Backend wiring"
      below.
- [x] **DevTools toggle.** Deno's `BrowserWindow.openDevtools()`.
      **Landed (Core):** `IPlatformServices.OpenDevTools/CloseDevTools`,
      bridge `zero-native.window.{openDevtools,closeDevtools}`, new
      `devtools` permission. Native backends surface the existing engine
      APIs (WebView2 `OpenDevToolsWindow`, WKWebView `inspectable`,
      WebKitGTK inspector, CEF `ShowDevTools`).
- [x] **Window chrome options.** Deno `BrowserWindowOptions`:
      `frameless`, `transparentTitlebar`, `noActivate`, `alwaysOnTop`,
      plus min/max sizing. **Landed (Core):** `WindowOptions` /
      `WindowCreateOptions` / manifest gained `Frameless`, `AlwaysOnTop`,
      `TransparentTitlebar`, `NoActivate`, `MinSize`, `MaxSize`. Native
      backends honor them at window-creation time (see "Backend wiring").

### P0/P1 — native integrations Deno ships

- [x] **Native notifications.** Deno surfaces the Web `Notification` API
      to native OS toasts. **Landed (Core):** `NotificationOptions`,
      `IPlatformServices.ShowNotification/CloseNotification`, bridge
      `zero-native.notification.{show,close}` gated by the existing
      `notifications` permission, and a `PlatformEvent.NotificationAction`
      so clicks/buttons round-trip to the runtime as a `notification:*`
      bridge event. Native backends: Linux D-Bus
      (`org.freedesktop.Notifications`), Windows toast, macOS
      `UNUserNotificationCenter` (see "Backend wiring").
- [x] **Native menus (application + context).** Deno has application and
      context menus with `menuclick`/`contextmenuclick` events.
      **Landed (Core):** `MenuTemplate`/`MenuItemTemplate` record tree,
      `IPlatformServices.SetApplicationMenu/ShowContextMenu`, bridge
      `zero-native.menu.{setApplicationMenu,showContextMenu}` gated by a
      new `menu` permission, and a `PlatformEvent.MenuAction` raising a
      `menu:action` bridge event. Native backends: macOS `NSMenu`
      (highest priority — apps look broken without an app menu), Win32
      `CreateMenu`/`TrackPopupMenu`, GTK `GtkMenuBar` (see "Backend
      wiring").

### P1 — distribution & resilience

- [x] **Built-in auto-update (`Deno.autoUpdate` parity).** Deno ships a
      `latest.json` manifest + checksum-verified bsdiff patch chain with
      transparent full-download fallback and rollback. **Landed (Core):**
      `ZeroNative.Core/Update/` with an `UpdateManifest` model +
      JSON parser, a `UpdateChecker` that compares the running semver,
      downloads + SHA-256-verifies the target (preferring the patch chain,
      falling back to a full download on any mismatch), and applies via an
      injectable `IUpdateInstaller` with rollback on failure. Pure managed
      and fully unit-tested; the existing Velopack walkthrough remains the
      packaging story, this is the in-process self-update path.
- [x] **Remote error reporting (`desktop.errorReporting.url`).** Deno
      POSTs uncaught exceptions / panics to a configured endpoint.
      **Landed (Core):** `ZeroNative.Core/Debug/ErrorReporter.cs` serializes
      a `PanicReport` (message, stack, app id/version, OS) and POSTs it
      through an injectable `IErrorReportTransport`; `PanicCapture` invokes
      it when a report URL is configured. Unit-tested with a fake transport.

### P2 — niche / follow-up

- [x] **Binary bridge payloads (`Uint8Array`).** **Landed:**
      `ZeroNative.Core/Bridge/BridgeBinary.cs` defines a tagged envelope
      `{"$zn":"bytes","b64":"…"}` with `Encode(ReadOnlySpan<byte>)` /
      `TryDecode` (top-level + `JsonElement` overload) helpers, enforcing
      `BridgeLimits.MaxResultBytes` so oversize binary surfaces as
      `payload_too_large`. The `BridgeJavascript` shim now walks outbound
      payloads (encoding `Uint8Array`/`ArrayBuffer` views) and revives
      inbound envelopes into real `Uint8Array`, so JS callers transfer binary
      anywhere in a payload. Fully unit-tested, backward-compatible with
      existing string/JSON handlers.
- [x] **Framework auto-detection dev presets.** **Landed:**
      `ZeroNative.Core/Tooling/DevServerPresets.cs` ships a `DevServerPreset`
      catalog (Vite, Next.js, Astro, SvelteKit, Nuxt, Remix, Angular, CRA,
      Deno Fresh) with `For(...)` (command + port + ready-path, with host/port
      overrides), `Detect(projectDir)` (config-file + `package.json`
      dependency/script heuristics, AOT-friendly `JsonDocument` parsing), and
      `OptionsFor`/`StartFor` composition over `DevServer.Start`. Unit-tested
      across detection and option-shaping cases.
- [x] **`.AppImage` / Windows installer / macOS `.app` outputs.** Deno builds
      `.app`/`.dmg` (macOS), `.AppImage`/dir (Linux), and a Windows
      launcher dir. **Landed:** `build/ZeroNative.Pack.targets` (shipped in both
      the `ZeroNative` and `ZeroNative.Cef` NuGet packages and auto-imported via
      `build/<PackageId>.targets`) hooks `dotnet publish`. With
      `<ZeroNativeAutoPack>true</ZeroNativeAutoPack>`, publishing per RID drives
      Velopack to emit the default per-OS format automatically — Setup.exe
      (`win-*`), a `.app` bundle + installer (`osx-*`, assembled from the publish
      output), and an AppImage (`linux-*`) — into a `Releases/` folder. Falls
      back to a clear error when `vpk` is missing (or installs it on demand via
      `ZeroNativeVpkAutoInstall`). A raw `.dmg` via `hdiutil` is still a
      follow-up; Velopack's macOS installer covers the common case.
- [x] **`getNativeWindow` / WebGPU surface handle.** **Landed:** `Surface`
      gained a `SurfaceHandleKind` (`Win32Hwnd`/`AppKitNSView`/`X11Window`/
      `Wayland`/`CefWindow`/`Unknown`) plus a `DisplayHandle` (X11 `Display*` /
      Wayland `wl_display*`), and `IPlatformServices.GetWindowSurface(ulong)`
      (surfaced as `Runtime.GetWindowSurface`) returns the per-window raw
      handle. Implemented for all four backends: Win32 HWND, macOS contentView
      `NSView*`, GTK3 X11/Wayland via `gdk_x11`/`gdk_wayland` getters (GTK4
      throws — the public getters were removed), and CEF `GetWindowHandle()`.
      `NullPlatform` exposes a per-window surface seam; unit-tested via the
      Runtime, and the WebGPU handoff is documented in `docs/reference/windows.md`.

### Backend wiring (native impls of the Core contracts above)

The Core contracts, NullPlatform, bridge commands, permissions, and tests
for the P0/P0-P1 items have landed, and the native backends are now wired:
**window control + DevTools + executeJs/navigate/reload, notifications,
application/context menus, and window chrome flags at creation** are
implemented for Windows, macOS, and Linux (build-verified on both TFMs;
runtime behavior still needs an on-OS smoke test). Per-backend follow-ups
(notification action buttons, GTK4 menus, custom transparent titlebars) are
listed inline below. CEF keeps the cross-platform window control; native
menus/notifications fall through to `UnsupportedServiceException`.

- [x] **Windows (WebView2/Win32):** window control via `ShowWindow`/
      `SetWindowPos`/`SetWindowTextW`/`WS_THICKFRAME` toggle; `ExecuteJavaScript`
      via `ExecuteScriptAsync`; reload/navigate; DevTools via
      `OpenDevToolsWindow` (`CloseDevTools` unsupported by WebView2).
- [x] Windows: notifications via the Shell tray balloon (`Shell_NotifyIconW` +
      `NIF_INFO` — no WinRT/AppUserModelID dependency); menus via
      `CreateMenu`/`AppendMenuW`/`TrackPopupMenu` with `WM_COMMAND` routed to
      `MenuAction`; chrome flags via `WS_POPUP`/`WS_EX_NOACTIVATE`/
      `HWND_TOPMOST` + `WM_GETMINMAXINFO` for min/max. Follow-ups:
      action-button notifications (Shell balloons can't carry buttons) and a
      true custom transparent titlebar (`WM_NCCALCSIZE`).
- [x] **macOS (WKWebView):** window control via `NSWindow` setters
      (`orderFront:`/`setTitle:`/`setStyleMask:`/`setLevel:`);
      `ExecuteJavaScript` via `evaluateJavaScript:`; reload/navigate; DevTools
      via `setInspectable:`.
- [x] macOS: **application menu via `NSMenu`** (`setMainMenu:`, synthesized app
      submenu, standard roles → first-responder selectors, accelerators) +
      context menu (`popUpMenuPositioningItem:atLocation:inView:`);
      notifications via `UNUserNotificationCenter`; chrome flags via
      `NSWindowStyleMask` (frameless / fullSizeContentView / nonactivating panel
      / floating level / content min-max). Follow-up: notification
      action-button activation (unreliable from a non-bundled process).
- [x] **Linux (WebKitGTK):** window control via `gtk_window_*` /
      `gtk_widget_show`-`hide`; `ExecuteJavaScript` via the existing
      evaluate-JS path; reload/navigate; DevTools via
      `webkit_web_inspector_show`/`close`. `setAlwaysOnTop` uses
      `gtk_window_set_keep_above` on GTK3 (unsupported on GTK4 — WM-owned).
- [x] Linux: notifications via D-Bus `org.freedesktop.Notifications` (through
      `gdbus`, no libnotify dependency); GTK3 menus via `GtkMenuBar`
      (webview re-parented into a `GtkBox` when a menu is set) +
      `gtk_menu_popup_at_pointer`; chrome flags via
      `gtk_window_set_decorated`/`set_keep_above`/geometry hints. Follow-ups:
      GTK4 menus (`GMenu`/`GtkPopoverMenu`), notification action signals
      (needs a `gdbus monitor` child), and `TransparentTitlebar`/`NoActivate`
      (GtkHeaderBar + layer-shell).
- [x] **CEF (CefGlue):** window control + `ExecuteJavaScript` via
      `CefFrame.ExecuteJavaScript`; reload/navigate via `CefBrowser`; DevTools
      via `ShowDevTools`/`CloseDevTools`; show/hide/title/resizable/always-on-top
      via the per-OS native window handle.

---

## Platform backends

### Windows (WebView2)

- [x] **Multi-window support.** `WebView2Platform` tracks
      `(WindowId, HWND)` pairs and `CreateWindow` spawns additional Win32
      HWNDs against the shared WebView2 environment. The primary HWND is
      flagged so closing it (or the last open window) ends the loop.
      Hosting an additional `CoreWebView2Controller` per HWND remains
      future work — secondary windows currently render an empty Win32
      shell until the controller fan-out lands.
- [x] **DPI awareness.** `SetProcessDpiAwarenessContext(PER_MONITOR_V2)`
      is called before any HWND is created (with a `SetProcessDpiAwareness`
      fallback for older Windows). `GetDpiForWindow` is read on creation
      and `WM_DPICHANGED` is forwarded as a `SurfaceResized` carrying the
      new scale factor.
- [x] **Open / save / message dialogs.** Default path is now the modern
      Shell `IFileOpenDialog` / `IFileSaveDialog` COM API (see
      `Win32ShellDialogs.cs`), which produces the Explorer-style chrome with
      places sidebar and breadcrumb path bar. `Win32Dialogs.cs` retains the
      `GetOpenFileNameW`/`GetSaveFileNameW` implementations as a fallback
      when COM instantiation fails, and still owns the `MessageBoxW`
      wrapper used by `ShowMessageDialog`.
- [x] **Tray icon.** `Win32Tray` wraps `Shell_NotifyIconW` (NIM_ADD /
      NIM_DELETE), builds the popup menu via `CreatePopupMenu` +
      `AppendMenuW`, and tracks clicks via a custom `WM_USER + 1` message
      routed through the shared WndProc to `TrackPopupMenu` (returning
      the selected command id as a `PlatformEvent.TrayAction`).
- [x] **Window events.** `Win32.WindowCallbacks` forwards `WM_SIZE`,
      `WM_MOVE`, and `WM_ACTIVATE` so the runtime sees
      `SurfaceResized` / `WindowFrameChanged` / `WindowFocused`.
- [x] **Clipboard.** `Win32Clipboard` reads/writes Unicode text via
      `OpenClipboard` / `GetClipboardData(CF_UNICODETEXT)` /
      `SetClipboardData(CF_UNICODETEXT)`, wired through
      `IPlatformServices.ReadClipboard` / `WriteClipboard`.
- [x] **Bridge inbound channel.** `AddScriptToExecuteOnDocumentCreatedAsync`
      injects the shared `BridgeJavascript` shim and `WebMessageReceived`
      forwards payloads back to the runtime.
- [x] **Custom scheme handler for assets.** `WebView2Platform` registers
      `AddWebResourceRequestedFilter(origin/*, All)` for the configured
      asset origin and answers each `WebResourceRequested` event from a
      shared `AssetServer` so a `zero://app/` URL maps to disk.
- [x] **Navigation policy enforcement.** `NavigationStarting` and
      `NewWindowRequested` consult the configured `SecurityPolicy` via
      `DecideNavigation` and apply the resulting cancel / open-externally
      decision (the latter via `Process.Start` with `UseShellExecute`).
      Data / about / file / asset-origin URIs are exempted so the initial
      document load is never blocked.
- [x] **Window-state restore.** Apps can now call
      `WindowStateRestoration.Apply(appInfo, store)` to fold persisted
      window geometry into `AppInfo` before constructing the platform,
      and the runtime additionally honors the store for windows created
      at runtime via `Runtime.CreateWindow`. The primary HWND/NSWindow/
      GtkWindow is also resized in-place via the new
      `IPlatformServices.SetWindowFrame` path: when the store carries a
      saved frame for the main window, the runtime pushes it to the
      live native window during startup, so callers no longer need to
      pre-apply `WindowStateRestoration.Apply` before constructing the
      platform. Wired through `WebView2Platform` (`SetWindowPos`),
      `WKWebViewPlatform` (`setFrame:display:`), and `WebKitGtkPlatform`
      (`gtk_window_resize` + `gtk_window_move`). CEF still rejects
      programmatic geometry with `UnsupportedServiceException`.

### macOS (WKWebView)

- [x] **Bridge inbound channel.** A custom `ZeroNativeScriptHandler`
      class (registered via `objc_allocateClassPair` + `class_addMethod`)
      conforms to `WKScriptMessageHandler` and forwards
      `userContentController:didReceiveScriptMessage:` payloads back to
      the runtime, resolving the originating WKWebView so multi-window
      bridge responses route to the right window.
- [x] **Native event loop wiring.** A `ZeroNativeAppDelegate` is
      registered as the `NSApplication` delegate. It implements
      `applicationWillTerminate:` (publishes `AppShutdown`) and
      `applicationShouldTerminateAfterLastWindowClosed:` (returns YES so
      cmd-Q / dock-close ends the runloop cleanly).
- [x] **Window delegate.** `ZeroNativeWindowDelegate` forwards
      `windowDidResize:` / `windowDidMove:` (re-reading the NSWindow
      `frame` and `backingScaleFactor`), `windowDidBecomeKey:`
      (emitting `WindowFocused`), and `windowWillClose:` (emitting
      `WindowFrameChanged` with `Open=false` and terminating the app
      when the primary or last window closes).
- [x] **Open / save / message dialogs.** `NSOpenPanel`, `NSSavePanel`,
      `NSAlert` wrappers behind the `IPlatformServices` API.
      `allowedFileTypes:` carries the configured filter extensions and
      primary/secondary/tertiary buttons map to
      `NSAlertFirstButtonReturn` / `…SecondButtonReturn` / `…ThirdButtonReturn`.
- [x] **Tray icon.** `NSStatusBar` + `NSStatusItem` + `NSMenu` with a
      generated `ZeroNativeTrayTarget` target class. Menu activations
      dispatch through `invoke:` to `PlatformEvent.TrayAction`.
- [x] **Custom URL scheme.** `ZeroNativeUrlSchemeHandler` conforms to
      `WKURLSchemeHandler`. `webView:startURLSchemeTask:` resolves the
      request through the shared `AssetServer`, builds an
      `NSHTTPURLResponse` with the right status / content-type, and
      streams the body back via `didReceiveResponse:` / `didReceiveData:`
      / `didFinish`.
- [x] **Bundle / Info.plist generation.** `ZeroNative.AppBundle.targets`
      ships in the NuGet `build/` directory and is auto-imported by
      consumers. Setting `<ZeroNativeBundleApp>true</ZeroNativeBundleApp>`
      (plus `<ZeroNativeBundleId>…</ZeroNativeBundleId>`) assembles
      `$(OutputPath)$(BundleName).app/Contents/{MacOS,Resources}` with a
      generated `Info.plist`. Codesigning / notarization remains an
      out-of-band step.
- [x] **Universal binaries.** The sample now declares
      `<RuntimeIdentifiers>` for `win-x64;win-arm64;linux-x64;linux-arm64;osx-x64;osx-arm64`,
      so `dotnet publish -r osx-arm64` (or `-r osx-x64`) produces the
      native-AOT-friendly per-RID outputs. Combine the two outputs via
      `lipo -create -output ...` from a CI matrix to ship a fat binary.
- [x] **Clipboard via writable types.** `NSPasteboard` now also reads/writes
      `public.file-url` (single + array, plus the modern `readObjectsForClasses:`
      path) and `public.png` / `public.tiff` image data. The Core
      `IPlatformServices` interface gained matching `ReadClipboardFiles` /
      `WriteClipboardFiles` / `ReadClipboardImage` / `WriteClipboardImage` hooks,
      wired through on Windows (CF_HDROP + CF_DIB) and Linux (`gtk_clipboard_wait_for_uris`).
- [x] **Multi-window WKWebView fan-out.** `CreateWindow` allocates one
      WKWebView per NSWindow against the shared configuration, and the
      runtime's `LoadWindowWebView` routes to the matching WKWebView by
      window id. `NullPlatform` now exposes `WindowSources`,
      `WindowBridgeResponses`, and `WindowEvents` so the Core tests in
      `RuntimeTests.Runtime_CreateWindow_LoadsPerWindowSource` (plus
      bridge-response routing, event emission, and duplicate-id/label
      rejection) lock down the round-trip.

### Linux (WebKitGTK)

- [x] **User-content manager.** The platform injects the `BridgeJavascript`
      shim via `webkit_user_content_manager_add_script` and registers a
      `script-message-received` handler. JS payloads are read out of the
      `WebKitJavascriptResult` and forwarded to the runtime.
- [x] **Custom URI scheme.** `WebKitGtkPlatform` registers a
      `webkit_web_context_register_uri_scheme` callback that resolves the
      request through the shared `AssetServer` and answers with a
      `g_memory_input_stream_new_from_bytes` body via
      `webkit_uri_scheme_request_finish`.
- [x] **WebKitGTK 6.0 probing.** `WebKit.WebViewNew` now probes for
      `libwebkitgtk-6.0.so.4` alongside the existing
      `libwebkit2gtk-4.1` / `4.0` chain, caches the detected ABI, and
      dispatches every WebKit P/Invoke (load HTML/URI, user-content
      manager, scheme handler, navigation policy, evaluate-JS) through
      the cached ABI. Probe order is 4.1 → 4.0 → 6.0 because the GTK
      host this platform builds against is GTK3 — the 6.0 entry is a
      safety net until a real GTK4 host pipeline lands.
- [x] **GTK4 host wiring (core path).** `Gtk` now carries a `GtkAbi`
      switch with a full GTK4 P/Invoke surface alongside the GTK3 one
      (`gtk_init`, `gtk_window_new`, `gtk_window_set_child`,
      `gtk_window_present`, `gtk_window_destroy`, `gtk_widget_get_width`/
      `_height`, `gtk_widget_get_scale_factor`). The main loop runs
      against a `GMainLoop` on GTK4, the destroy callback returns
      gboolean to satisfy `close-request`, and `WebKitGtkPlatform`
      probes WebKit via `NativeLibrary.TryLoad` and pairs the GTK ABI
      before any widget is created.
- [x] **GTK4 clipboard text.** `ReadClipboard` / `WriteClipboard` use the
      `gdk_display_get_clipboard` + `gdk_clipboard_set_text` path on GTK4;
      reads call `gdk_clipboard_read_text_async` and pump
      `g_main_context_iteration` until the callback fires (the GTK4
      clipboard API has no synchronous read).
- [x] **GTK4 resize/focus signals.** `notify::default-width` /
      `notify::default-height` drive `WindowFrameChanged` + `SurfaceResized`,
      and `notify::is-active` (gated by `gtk_window_is_active`) drives
      `WindowFocused`. Position is reported as (0,0) on GTK4 because the
      WM owns toplevel placement.
- [x] **GTK4 file/alert dialogs.** `GtkFileDialog` / `GtkAlertDialog` are
      bound under `Gtk4Dialogs.cs`. `ShowOpen` /  `ShowSave` /
      `ShowMessage` (folder-picker via `gtk_file_dialog_select_folder`
      when `AllowDirectories=true`) all drive the async API through
      `g_main_context_iteration` until the `GAsyncReadyCallback` fires,
      then unwrap the result via the matching `*_finish` getter. Filters
      pack into a `GListStore` of `GtkFileFilter`; alert buttons are
      packed into a NULL-terminated `char**`.
- [x] **Open / save / message dialogs** via `GtkFileChooserDialog` and
      `GtkMessageDialog`. See `GtkDialogs.cs` — file filters, multi-select,
      and primary/secondary/tertiary button mapping are all wired through
      `IPlatformServices.ShowOpenDialog` / `ShowSaveDialog` / `ShowMessageDialog`.
- [x] **Tray** via `libayatana-appindicator3-1`. `AyatanaIndicator`
      probes the library at runtime; when missing the platform raises a
      `UnsupportedServiceException` for `CreateTray` so callers can
      detect the gap. Menu items map activations back to
      `PlatformEvent.TrayAction`.
- [x] **Clipboard** via `gtk_clipboard_get(GDK_SELECTION_CLIPBOARD)` +
      `gtk_clipboard_set_text` / `gtk_clipboard_wait_for_text`, wired through
      `IPlatformServices.ReadClipboard` / `WriteClipboard`.
- [x] **Window resize/focus events.** `configure-event` reads
      `gtk_window_get_position` + `gtk_window_get_size` and emits
      `WindowFrameChanged` (plus `SurfaceResized` for the primary window);
      `focus-in-event` emits `WindowFocused`.
- [x] **Navigation policy.** Hooks the `decide-policy` signal,
      resolves the requested URI through
      `webkit_navigation_policy_decision_get_navigation_action` →
      `webkit_navigation_action_get_request` → `webkit_uri_request_get_uri`,
      and applies the SecurityPolicy verdict via
      `webkit_policy_decision_use` / `webkit_policy_decision_ignore`.
      External links route through `Process.Start(UseShellExecute=true)`.

### CEF (CefGlue)

- [x] **macOS arm64 binary distribution.** `tools/stage-cef-macos-arm64.sh`
      downloads `cef-builds.spotifycdn.com/cef_binary_*_macosarm64.tar.bz2`
      and stages the Release + Resources payload under the published
      app's `runtimes/osx-arm64/native/` directory. Callers can pin a CEF
      version on the command line; the default matches the CefGlue.Common
      120.x branch. Apps that publish framework-dependent point at the
      staged folder via `CefPlatformOptions.CefDirectory`.
- [x] **Bridge inbound.** `CefRenderHandler` registers a V8 `__zero_native_send`
      function in the renderer process; `CefClientImpl.OnProcessMessageReceived`
      receives the `CefProcessMessage` in the browser process and forwards
      the payload to the runtime.
- [x] **Multi-window.** `CefPlatform` tracks `(WindowId, CefBrowser)` pairs
      and routes `LoadWindowWebView` / `CompleteWindowBridge` /
      `EmitWindowEvent` / `FocusWindow` / `CloseWindow` through them.
      `IPlatformServices.CreateWindow` spawns a fresh `CefBrowserHost.CreateBrowser`
      against `CefWindowInfo.Bounds` matching `WindowOptions.DefaultFrame`;
      bridge messages carry the originating browser id so multi-window
      responses route correctly. Closing the primary (or last) browser
      ends the CEF loop.
- [x] **Resource interception** for `WebViewSource.Assets`. A
      `ZeroSchemeHandlerFactory` is registered as a `CustomScheme` at
      `CefRuntimeLoader.Initialize`; each request flows through
      `ZeroAssetResourceHandler` which streams bytes back from a shared
      `AssetServer`. The asset scheme defaults to `"zero"` and is
      configurable via `CefPlatformOptions.AssetScheme`.
- [x] **Navigation policy** via `CefRequestHandler.OnBeforeBrowse`,
      delegating the decision to `SecurityPolicy.DecideNavigation`.
      Data / about / file URIs are exempted so initial loads work.
- [x] **External link policy** via `CefLifeSpanHandler.OnBeforePopup`.
      Cancels the popup and, when the policy says so, opens the URL
      via `Process.Start(UseShellExecute=true)`.

## Core / shared

- [x] **Async bridge handlers.** `BridgeDispatcher.DispatchAsync` now
      prefers async handlers when registered; the runtime calls it and
      blocks on synchronous completions, deferring response delivery
      through `IPlatformServices.CompleteWindowBridge` for true async
      handlers.
- [x] **`AssetServer` content negotiation + SPA fallback.** Adds the
      `Resolve` API that returns content type + status code, honors the
      `SpaFallback` flag for path-style routes, and rejects requests
      that escape the asset root.
- [x] **Window-state store.** `IWindowStateStore` + `JsonWindowStateStore`
      under `ZeroNative.Core/WindowState/`. The runtime persists every
      `WindowFrameChanged` event when a store is configured.
- [x] **Trace sink helpers.** `TraceSinks.Console`, `TraceSinks.JsonFile`,
      `TraceSinks.Tee`, `TraceSinks.WithMinLevel`, and `TraceSinks.Null`
      for common pipelines.
- [x] **`ILogger` adapter.** `TraceSinks.FromLogger(...)` accepts a
      delegate matching `Microsoft.Extensions.Logging.ILogger.Log` and
      maps trace levels to `LogLevel` integers, all without taking a
      dependency on the logging package from Core.
- [x] **Automation server.** `ZeroNative.Automation` ports the Zig
      `src/automation/` subsystem to Core. `AutomationProtocol` parses
      `reload` / `wait` / `bridge` lines, `AutomationSnapshot` writes the
      text + a11y + windows artifacts, and `AutomationServer` reads/writes
      them under a configurable directory. `Runtime.BuildAutomationInput()`
      snapshots window list + diagnostics for the harness.
- [x] **Extensions / module registry.** `ZeroNative.Extensions` recreates
      the Zig `src/extensions/root.zig` model in idiomatic C#:
      `IModule` (with default no-op hooks) + a `ModuleRegistry` that
      validates duplicate ids / missing dependencies, starts modules in
      order, stops in reverse, and routes targeted / broadcast commands.
      A `DelegateModule` convenience covers the common case without
      writing a new class.
- [x] **`AppManifest` JSON parsing.** `AppManifestJson.Parse` /
      `AppManifestJson.Load` reads a JSON manifest mirroring the Zig
      `app.zon` schema (snake_case keys, semver-ish version with
      pre-release/build, identity, bridge commands, security policy,
      frontend dev config, windows, CEF, package, updates). A TOML
      loader is still open.

## Tests

- [x] Round-trip tests for the JSON helpers
      (`JsonUtilities.StringField` / `NumberField` / `BoolField`) including
      nested objects, escapes, unicode, and malformed inputs.
- [x] Async dispatch tests covering preferred-async, fallback-sync, and
      sync-dispatch-of-async-only-handler error reporting.
- [x] `AssetServer` tests covering SPA fallback, scheme stripping,
      path-traversal protection, and content-type guessing.
- [x] `JsonWindowStateStore` tests covering save/load, replacement,
      removal, and corrupt-file tolerance.
- [x] `TraceSinks` tests for ndjson output, multi-sink fan-out, and
      level filtering.
- [x] `BridgeJavascript` channel tests confirming the right transport
      snippet ships per host.
- [x] `AutomationProtocol` / `AutomationSnapshot` / `AutomationServer`
      tests covering command parsing, snapshot formatting, file
      round-trips, and the `Runtime.BuildAutomationInput()` integration.
- [x] `ModuleRegistry` tests covering start/stop ordering, targeted
      dispatch, duplicate-id and missing-dependency rejection, and
      exception wrapping into `ModuleFailedException`.
- [x] Smoke-test each platform backend on its target OS (CI matrix:
      `windows-latest`, `macos-latest`, `ubuntu-latest`). The
      `.github/workflows/dotnet.yml` build-test matrix now also publishes
      `samples/ZeroNative.Sample` for the matrix RID (`win-x64`,
      `osx-arm64`, `linux-x64`) on each OS, so the per-RID native
      bindings (WebView2 references, macOS bundle target, WebKitGTK
      P/Invokes) are exercised end-to-end. arm64 Linux/Windows runners
      remain a roadmap item once GitHub-hosted runners land.
- [x] Snapshot tests for `Runtime` lifecycle traces (capture
      `TraceRecord` sequence and diff against golden files). Locked
      down the canonical order in
      `tests/ZeroNative.Core.Tests/RuntimeLifecycleSnapshotTests.cs`.

## Tooling / packaging

- [x] **Per-package READMEs** embedded in the NuGet via
      `PackageReadmeFile`. All three packages (`ZeroNative.Core`,
      `ZeroNative`, `ZeroNative.Cef`) now ship with usage docs.
- [x] **GitHub Actions matrix.** `.github/workflows/dotnet.yml` builds
      and tests on `windows-latest`, `macos-latest`, and `ubuntu-latest`,
      then packs `ZeroNative.Core`, `ZeroNative`, and `ZeroNative.Cef`
      and uploads the `.nupkg` artifacts.
- [x] **`dotnet pack --version` driven from CI tags.** The pack job in
      `.github/workflows/dotnet.yml` resolves `Version` from the pushed
      tag (`vX.Y.Z`), with a `0.1.0-dev.<run>.<sha>` fallback for branch
      builds and a `ZERO_NATIVE_VERSION` env override.
- [x] **`dotnet new` template.** `src/ZeroNative.Templates` ships a
      `dotnet new zero-native-app` template. Installs via
      `dotnet new install ZeroNative.Templates` and scaffolds a
      `Program.cs`, `app.json`, and `wwwroot/index.html`. Pass `--UseCef`
      to scaffold against `ZeroNative.Cef` instead.
- [x] **Source link.** `Directory.Build.props` adds
      `Microsoft.SourceLink.GitHub` to every packable project and turns on
      `PublishRepositoryUrl` / `EmbedUntrackedSources` /
      `ContinuousIntegrationBuild` so package consumers can step into the
      shipped sources.

## Documentation

- [x] Port the docs site under `.reference/docs/` (Next.js MDX) to point
      at the C# API surface. Replaced with a Markdown-only Neko site under
      `docs/`. The .NET-rewritten pages cover the introduction, getting
      started, quick start, frontend integration, packaging (with the
      existing Velopack walkthrough), app model, bridge, windows,
      security, dialogs / tray, web engines, automation, extensions,
      debugging, and the `app.json` manifest schema.
- [x] **Build the docs site with Neko.** `docs/neko.yml` configures the
      [Neko](https://github.com/theolivenbaum/neko) static-site generator
      against `docs/`, and `.github/workflows/dotnet.yml` adds a `docs`
      job that installs Neko as a `dotnet tool`, runs `neko build`, and
      uploads `docs/.neko` as a workflow artifact ready for GitHub Pages.
- [x] Per-package READMEs that get embedded in the NuGet.
- [x] Architecture diagram showing `Core` ↔ platform backends ↔ host apps
      (`README.md` "Architecture" section).

## Nice-to-haves

- [x] **Native AOT support (Core).** `ZeroNative.Core` is marked
      `IsAotCompatible=true` and `IsTrimmable=true`; the JSON code paths
      use `JsonSerializerContext`-generated converters (manifest + window
      state store), so the package builds cleanly under the AOT analyzer.
      Platform host packages still need their own AOT audit when
      consumers publish AOT-ready apps.
- [x] **Velopack installer documentation.** `docs/velopack.md` walks
      through wiring Velopack into a ZeroNative app: adding the dependency,
      placing `VelopackApp.Build().Run()` ahead of the runtime, calling
      `UpdateManager` from a bridge handler, and the per-OS `vpk pack`
      invocation (including how `--packDir` lines up with
      `ZeroNative.AppBundle.targets` on macOS). A trimmed-down CI matrix
      snippet is included at the end.
- [x] **Sample app: ZeroNative + in-process Kestrel data plane.** Landed
      under `samples/ZeroNative.Sample.Kestrel`. `Program.cs` boots a
      `WebApplication.CreateSlimBuilder` listening on `127.0.0.1:0`,
      narrows `SecurityPolicy.Navigation.AllowedOrigins` to the resolved
      origin, and points `WebViewSource.Url(...)` at the Kestrel URL.
      Bundles a static `wwwroot/` frontend that exercises `/api/echo`
      / `/api/info` via `fetch()` plus a couple of bridge commands
      (`native.clipboard`, `native.shell.open`). Tesserae/H5 slots in by
      emitting its compiled output into `wwwroot/` — the sample README
      walks through the integration path so we don't need to ship the
      H5 toolchain in CI.
- [x] **Hot reload of the web bundle.** `ZeroNative.Tooling.DevServer`
      (in `src/ZeroNative.Core/Tooling/DevServer.cs`) mirrors the Zig
      `tooling/dev.zig`: parse the dev URL, optionally spawn the dev
      command, poll the server until it answers a 2xx/3xx response, and
      return a handle that owns the child process. Apps point their
      `WebViewSource.Url(...)` at the resolved URL during development.

## Known follow-ups

These aren't tracked as port-parity gaps (every `[x]` item above is
complete), but they're partial-coverage edges callers can hit. Each is
documented at the throw site with the `UnsupportedServiceException` message
so consumers know to expect them.

- **Linux file-clipboard writes** (`IPlatformServices.WriteClipboardFiles`).
  Read is wired on GTK3 via `gtk_clipboard_wait_for_uris`; write would
  require a target-providing source. macOS and Windows write file lists
  today.
- **Linux image clipboard on GTK4.** GTK3 reads `gtk_clipboard_wait_for_image`
  and writes via `gdk_pixbuf_loader_*` + `gtk_clipboard_set_image` (PNG
  round-trip, matching the macOS `public.png` and Windows `CF_DIB` paths).
  The GTK4 path still throws — porting it needs a `GdkContentProvider` for
  writes and `gdk_clipboard_read_async("image/png", ...)` for reads.
- **GTK4 file-clipboard reads.** GTK3 uses
  `gtk_clipboard_wait_for_uris`; the GTK4 binding for content-provider
  file lists is not yet ported, so `ReadClipboardFiles` throws on GTK4.
  Text read/write works on both ABIs.
- **CEF window frame on Wayland / non-X11 Linux.** CEF popup-style hosting
  exposes `GetWindowHandle()` per-OS: HWND on Windows, `NSView*` on macOS,
  and an X11 XID on Linux. The CEF host now bridges these to native
  `SetWindowPos` (Win32, walking up via `GetAncestor(GA_ROOT)`),
  `setFrame:display:` on the NSView's NSWindow (translating top-left to
  Cocoa's bottom-left), and `XMoveResizeWindow` against the X11 toplevel.
  Wayland-only sessions and non-X11 Linux fall back to the initial frame
  (XOpenDisplay would fail and the runtime swallows the exception).
- **CefGlue macOS arm64.** `CefGlue.Common 120.x` does not ship a
  `cef.redist.osxarm64` payload. Use `tools/stage-cef-macos-arm64.sh` and
  point `CefPlatformOptions.CefDirectory` at the staged folder until
  CefGlue publishes an arm64 macOS variant.
- **CI arm64 runners.** The build matrix uses GitHub-hosted x64 runners
  for Linux/Windows and `osx-arm64` on macOS. Add `linux-arm64` /
  `windows-arm64` jobs when matching GitHub-hosted runners are
  generally available.
