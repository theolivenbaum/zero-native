# TODO — Electron Parity

Outstanding work to close the Electron feature gap, beyond the original
Zig→.NET port. Items are drawn from the gap analysis at
`/root/.claude/plans/can-you-review-the-foamy-swing.md` and ordered by
impact. The numbering matches the gap-analysis table so cross-references
stay stable.

> Completed items are marked `[x]`; this file is updated as work lands.
> All work happens on `claude/electron-gaps-analysis-4LmjL` until merged.

Conventions:
- Each item proposes a new `IXxxService` interface to add to
  `ZeroNative.Core/Platform/IPlatform.cs` (alongside the existing
  windowing / dialogs / clipboard / tray contracts), plus per-backend
  implementations under `src/ZeroNative/{Windows,MacOS,Linux}/` and
  `src/ZeroNative.Cef/`.
- New bridge commands follow the existing `zero-native.<area>.<verb>`
  naming and must be gated through `SecurityPolicy` / `BridgePolicy`.
- New permission strings extend `Security/Policy.cs`.

---

## Tier 1 — Critical

### 1. Native menus (application menu + context menu)

- [ ] **Application menu (menubar).** Today only tray menus exist
      (`TrayOptions.MenuItems`). Add a first-class `IMenuService` with
      `SetApplicationMenu(MenuTemplate)` and a `MenuTemplate` /
      `MenuItem` record tree mirroring Electron's `Menu` / `MenuItem`:
      label, accelerator, role (cut/copy/paste/undo/redo/selectAll/
      close/quit/minimize/zoom/togglefullscreen/toggledevtools/reload),
      type (normal/separator/checkbox/radio/submenu), enabled, visible,
      checked, icon, click handler id. The menu tree must be
      JSON-serializable so it can be defined from the WebView via the
      bridge (`zero-native.menu.setApplicationMenu`).
      - **Win32 (`Win32Menu.cs`):** `CreateMenu` / `CreatePopupMenu` /
        `AppendMenuW` / `SetMenu(hwnd, hmenu)`. Forward
        `WM_COMMAND` / `WM_MENUCOMMAND` through the existing WndProc
        and emit a `PlatformEvent.MenuAction` carrying the item id.
      - **macOS (`MacMenu.cs`):** Build `NSMenu` / `NSMenuItem` and
        assign to `[NSApp setMainMenu:]`. macOS expects the first
        menu's title to be the app name; honour the
        `AppManifest.Identity.DisplayName`. Standard roles map to
        first-responder selectors (`undo:`, `cut:`, `paste:`,
        `terminate:`, etc.). This is a **must-have** on macOS — apps
        without an app menu look broken.
      - **Linux:** GTK3 → `GtkMenuBar` + `GtkMenuItem`; GTK4 →
        `GMenu` / `GMenuItem` bound via `GtkApplication`'s
        `set_menubar`. The existing GTK3/GTK4 dual-ABI probe in
        `WebKitGtkPlatform.cs` decides which path is used.
- [ ] **Context menu (right-click).** `IMenuService.ShowContextMenu(
      windowId, MenuTemplate, x, y)`. Same template type as above.
      - Win32: `TrackPopupMenu` at screen coords (already used by
        `Win32Tray.cs` — extract a shared helper).
      - macOS: `[NSMenu popUpMenuPositioningItem:atLocation:inView:]`
        targeted at the content view of the `NSWindow`.
      - Linux: `gtk_menu_popup_at_pointer` (GTK3) /
        `gtk_popover_menu_popup` (GTK4).
- [ ] **Accelerator routing.** Menu items can carry accelerators
      (`"CommandOrControl+S"`, `"Cmd+Shift+P"`, etc.). Accelerator
      strings must be parsed once into a platform-neutral form
      (`AcceleratorKey`) and translated per backend:
      Win32 `WM_HOTKEY` for menus is window-scoped via accelerator
      tables (`TranslateAcceleratorW`); macOS sets `keyEquivalent` /
      `keyEquivalentModifierMask` on `NSMenuItem`; GTK uses
      `gtk_accel_group_connect` / `gtk_application_set_accels_for_action`.
- [ ] **Built-in bridge commands** under `zero-native.menu.*` (gated
      by a new `"menu"` permission): `setApplicationMenu`,
      `showContextMenu`, `setMenuItemEnabled`, `setMenuItemChecked`,
      `setMenuItemLabel`. Menu clicks raise a `menu:action` bridge
      event with the originating item id so the JS side can dispatch.

### 2. Native notifications

- [ ] **`INotificationService.Show(NotificationOptions)`** with
      `title`, `body`, `iconPath`, `silent`, `urgency`,
      `actions` (button label + id), `replyPlaceholder`, `tag`
      (for de-dupe / update). Returns a `NotificationHandle` whose
      lifetime lets callers close the toast or update it.
      - **Windows:** `Windows.UI.Notifications.ToastNotification` via
        WinRT (`Microsoft.Windows.SDK.NET.Ref`). Requires an
        AppUserModelID registered against the install — derive from
        `AppManifest.Identity.Id`. Listen on
        `ToastActivatedEventArgs` for action clicks and the
        `ToastDismissedEventArgs` for dismissal.
      - **macOS:** `UNUserNotificationCenter` (preferred,
        macOS 10.14+). Request authorization on first use. Categories
        carry actions; `UNNotificationResponse` is delivered via the
        notification-center delegate.
      - **Linux:** D-Bus `org.freedesktop.Notifications.Notify` with
        the `actions` array and `ActionInvoked` / `NotificationClosed`
        signals. Avoid `libnotify` — direct D-Bus keeps the dependency
        out of the runtime.
- [ ] **Bridge commands** `zero-native.notification.show`,
      `update`, `close`, plus a `notification:action` event when the
      user clicks a button or the notification body. Gated by a new
      `"notifications"` permission (already reserved in
      `ManifestPermission.Notifications`).

### 3. DevTools toggle

- [ ] **`IDevToolsService.Open(windowId)` /
      `Close(windowId)` / `Toggle(windowId)`** plus a
      `RuntimeOptions.AutoOpenDevTools` boolean honoured at startup
      when the security policy allows it.
      - **WebView2:** `CoreWebView2.OpenDevToolsWindow()` — already
        available on the controller stored in `WebView2Platform.cs`,
        just needs surfacing.
      - **WKWebView:** macOS 13.3+ requires
        `webView.setInspectable(true)`. Inspector itself is launched
        from Safari → Develop menu; document this in the bridge
        response so callers know to enable Safari Develop. On older
        macOS the private `_inspector` selector is the fallback.
      - **WebKitGTK:** `webkit_web_view_get_inspector` +
        `webkit_web_inspector_show`. Toggle reads
        `webkit_web_inspector_is_attached`.
      - **CEF:** `CefBrowserHost.ShowDevTools` /
        `CloseDevTools` — already partially reachable via the
        `--remote-debugging-port` switch; add the direct API for
        embedded DevTools.
- [ ] **Bridge command** `zero-native.window.openDevTools` /
      `closeDevTools` / `toggleDevTools` gated by a new
      `"devtools"` permission (default-on in `Development` build
      configuration, default-off in `Release`).
- [ ] **Keyboard shortcut.** When item #8 lands, wire F12 / Cmd+Opt+I
      to the toggle via a built-in accelerator entry that can be
      overridden.

### 4. Window chrome options (frameless, transparent, always-on-top, vibrancy, draggable regions)

- [ ] **Extend `CreateWindowOptions` and `ManifestWindow`** with:
      `frameless: bool`, `transparent: bool`, `alwaysOnTop: bool`,
      `vibrancy: VibrancyMaterial?` (None / Sidebar / HeaderView /
      Menu / Popover / Mica / Acrylic — superset of macOS + Win11
      materials; backends downgrade to the closest available),
      `titleBarStyle: TitleBarStyle` (Default / Hidden /
      HiddenInset / Overlay), `titleBarOverlay: { color, symbolColor,
      height }`, `roundedCorners: bool`, `hasShadow: bool`,
      `minWidth`/`minHeight`/`maxWidth`/`maxHeight`.
- [ ] **Win32 (`WebView2Platform.cs` / new
      `Win32WindowChrome.cs`):** Frameless = `WS_POPUP` +
      `WS_THICKFRAME` (resizable without title bar);
      transparent = `WS_EX_LAYERED` + `SetLayeredWindowAttributes`
      or `DwmExtendFrameIntoClientArea` with a glass margin;
      always-on-top = `SetWindowPos(HWND_TOPMOST)`;
      Mica = `DwmSetWindowAttribute(DWMWA_SYSTEMBACKDROP_TYPE,
      DWMSBT_MAINWINDOW)` on Win11 22H2+;
      Acrylic = `SetWindowCompositionAttribute` on Win10.
      Title-bar overlay needs custom hit-testing via `WM_NCHITTEST`.
- [ ] **macOS (`WKWebViewPlatform.cs`):** Frameless = clear
      `NSWindowStyleMask.Titled`; HiddenInset =
      `.fullSizeContentView` + `titlebarAppearsTransparent = true`;
      Vibrancy = `NSVisualEffectView` inserted as the window's
      content backing with `material` chosen from the enum;
      always-on-top = `window.level = .floating`; transparency =
      `window.isOpaque = false` + `window.backgroundColor =
      NSColor.clear`.
- [ ] **Linux (`WebKitGtkPlatform.cs`):** Frameless =
      `gtk_window_set_decorated(false)` and optionally install a
      `GtkHeaderBar` for custom chrome; transparency = RGBA visual
      via `gdk_screen_get_rgba_visual` (GTK3) /
      `gtk_widget_set_opacity` (GTK4); always-on-top =
      `gtk_window_set_keep_above`. GTK4 + Wayland does not allow
      arbitrary positioning, so document that frameless+drag relies
      on the compositor.
- [ ] **Draggable regions (CSS `-webkit-app-region: drag`).**
      WebView2 and CEF respect `-webkit-app-region` natively when
      configured; WKWebView and WebKitGTK do **not**. Implement a
      JS shim injected via the preload (item #17 from the gap
      analysis once it lands; for now, an extension to the existing
      single user-script slot) that:
      1. Reads computed `app-region` on `mousedown`.
      2. Posts a `zero-native.window.beginDrag` /
         `zero-native.window.beginResize` bridge call.
      3. The native side calls `[window performWindowDragWithEvent:]`
         on macOS, `WM_NCLBUTTONDOWN HTCAPTION` on Win32, and
         `gtk_window_begin_move_drag` on GTK.

### 5. nativeTheme (light/dark/high-contrast detection)

- [ ] **`IThemeService.GetTheme()` returning
      `ThemeInfo(shouldUseDarkColors: bool, themeSource:
      System|Light|Dark, highContrast: bool, accentColor: Color?)`**
      and an event `ThemeChanged` raised when the OS theme flips.
      Bridge exposes `zero-native.theme.get` and emits a
      `theme:changed` event with the same payload.
      - **Windows:** Read
        `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`
        for dark-mode and `SystemParametersInfo(SPI_GETHIGHCONTRAST)`
        for high-contrast. Subscribe to
        `SystemEvents.UserPreferenceChanged` for change events. WinRT
        `UISettings.GetColorValue(UIColorType.Accent)` gives the
        accent color.
      - **macOS:** `NSApp.effectiveAppearance` returns
        `NSAppearanceNameAqua` / `NSAppearanceNameDarkAqua` /
        accessibility variants. Observe via KVO on
        `effectiveAppearance` or
        `NSDistributedNotificationCenter` for
        `AppleInterfaceThemeChangedNotification`. Accent =
        `NSColor.controlAccentColor`.
      - **Linux:** XDG portal
        `org.freedesktop.portal.Settings.Read("org.freedesktop.appearance",
        "color-scheme")` returns 0 (no pref) / 1 (dark) / 2 (light)
        with a `SettingChanged` signal. Fallback to GTK setting
        `gtk-application-prefer-dark-theme` and the GNOME
        `gsettings color-scheme` key when the portal is unavailable.
- [ ] **Apply automatically to the WebView.** Pipe the result into
      the WebView's `prefers-color-scheme` media query and emit it
      on the JS side so apps don't have to wire the event manually.

### 6. screen / display info (multi-monitor)

- [ ] **`IDisplayService`** with:
      `GetAllDisplays() -> Display[]`, `GetPrimaryDisplay()`,
      `GetDisplayNearestPoint(Point)`,
      `GetDisplayMatching(Rect)`, `GetCursorScreenPoint() -> Point`,
      and events `DisplayAdded` / `DisplayRemoved` /
      `DisplayMetricsChanged(changedFlags)`. `Display` carries
      `id`, `label`, `bounds` (full pixel rect), `workArea`
      (minus taskbar/dock), `scaleFactor`, `rotation`,
      `colorDepth`, `internal`, `accelerometerSupport`,
      `touchSupport`.
      - **Windows:** `EnumDisplayMonitors` + `GetMonitorInfoW` +
        `GetDpiForMonitor(MDT_EFFECTIVE_DPI)`. Listen to
        `WM_DISPLAYCHANGE` and `SystemEvents.DisplaySettingsChanged`
        for events.
      - **macOS:** `NSScreen.screens` array + key-value-observe
        `NSApplication.didChangeScreenParametersNotification`. The
        `deviceDescription` dict has `NSScreenNumber` for the id.
      - **Linux:** GTK3 → `GdkDisplay.GetMonitor` /
        `GetNMonitors` / `monitors-changed` signal; GTK4 →
        `gdk_display_get_monitors` returns a `GListModel` you can
        observe.
- [ ] **Bridge** `zero-native.screen.getAllDisplays`,
      `getPrimaryDisplay`, `getCursorScreenPoint`, plus
      `display:added` / `display:removed` events. Gated by a new
      `"screen"` permission.
- [ ] **Window placement helpers.** Extend
      `Runtime.CreateWindow` so apps can pass `displayId` or
      `center: true` and the runtime resolves the target rect.

### 7. globalShortcut — system-wide hotkeys

- [ ] **`IGlobalShortcutService`** with `Register(accelerator,
      callbackId) -> bool`, `Unregister(accelerator)`,
      `UnregisterAll()`, `IsRegistered(accelerator)`. Accelerator
      strings reuse the parser from item #1's accelerator support.
      - **Windows:** `RegisterHotKey(HWND, id, modifiers, vk)` on a
        hidden message-only window; route `WM_HOTKEY` to the bridge.
        Track id→accelerator mapping in `Win32GlobalShortcut.cs`.
      - **macOS:** Carbon `RegisterEventHotKey` +
        `InstallEventHandler(kEventHotKeyPressed)`. Carbon is
        deprecated but remains the supported path for global
        shortcuts as of macOS 14. Requires no extra entitlement
        outside the sandbox.
      - **Linux X11:** `XGrabKey` on the root window with each
        modifier-mask combo (NumLock / CapsLock variants) and read
        `KeyPress` events from a dedicated thread.
      - **Linux Wayland:** `org.freedesktop.portal.GlobalShortcuts`
        (portal v1, GNOME 45+, KDE Plasma 6+). On older Wayland
        the API surfaces `Register` returning a "shortcut not
        supported" error so callers can degrade gracefully.
- [ ] **Bridge** `zero-native.globalShortcut.*` gated by a new
      `"globalShortcut"` permission. Fires
      `globalShortcut:triggered` event with the originating
      accelerator string.

### 8. In-app keyboard accelerators (window-scoped)

- [ ] **Accelerator routing for menu-less apps.** Item #1 covers
      menu-bound accelerators; this item handles arbitrary
      accelerators when the focused window has the keyboard. Add
      `IAcceleratorService.Register(windowId, accelerator,
      callbackId)` and surface it via bridge command
      `zero-native.accelerator.register`.
      - **Windows:** Either install a Win32 accelerator table via
        `LoadAccelerators` / `TranslateAcceleratorW` on the
        message pump, or filter at the WebView2 `AcceleratorKeyPressed`
        event before the WebView consumes it (the latter is preferred
        because it doesn't fight the focus rules).
      - **macOS:** Intercept via `NSEvent` local monitor for
        `.keyDown` installed on `NSApp`. Convert event → accelerator
        string and match against registrations.
      - **Linux:** GTK3 `key-press-event` signal on the toplevel
        window; GTK4 `GtkEventControllerKey` `key-pressed` signal.
      - **CEF:** `CefKeyboardHandler.OnPreKeyEvent` returns `true` to
        consume.
- [ ] **`before-input-event` semantics.** Bridge event
      `window:beforeKeyDown` lets the JS side veto an accelerator
      (mirrors Electron's `webContents.on('before-input-event')`).

### 9. OS drag-and-drop (files in / out of the window)

- [ ] **Drop target.** WebView already surfaces HTML5 `dragover` /
      `drop` for content originating in the page; the gap is OS
      file drops landing on the window chrome before the WebView
      sees them, AND retrieving the dropped file's **filesystem
      path** (HTML5 drop gives a `File` object without a path under
      sandboxed engines).
      - **Win32:** `RegisterDragDrop(hwnd, IDropTarget*)` with an
        `IDropTarget` COM stub that reads `CF_HDROP` and converts
        each `DROPFILES` entry to a path. Forward to the bridge
        before / after the WebView default so callers can choose
        whether to fall through to the page.
      - **macOS:** Subclass the `WKWebView`'s content view to
        conform to `NSDraggingDestination`. Register types
        `[NSFilenamesPboardType, NSPasteboardTypeFileURL]`.
        Override `draggingEntered:` / `performDragOperation:` to
        extract paths from the pasteboard.
      - **Linux (GTK3):** `gtk_drag_dest_set` +
        `drag-data-received` signal with target
        `text/uri-list`; parse the URI list into paths. GTK4 uses
        `GtkDropTarget` widget controller.
- [ ] **Drag source.** Apps need to drag a file representation OUT
      to the file manager.
      - Win32: `DoDragDrop` with an `IDataObject` exposing
        `CF_HDROP`.
      - macOS: `[NSView beginDraggingSessionWithItems:event:source:]`
        with `NSDraggingItem` wrapping `NSURL` for a file.
      - GTK: `gtk_drag_begin_with_coordinates` with target
        `text/uri-list`.
- [ ] **Bridge surface.** Events `window:fileDrop` (carrying
      `{ paths: string[], x, y }`) and `window:fileDragEnter` /
      `Leave`. Bridge call
      `zero-native.window.startFileDrag(paths, iconPath)` for the
      source side. Gated by `"filesystem"` permission since paths
      cross the sandbox.

---

## Tier 2 — High value

### 13. safeStorage — OS-protected secret storage

- [ ] **`ISecretStorageService`** with `IsEncryptionAvailable()`,
      `EncryptString(plaintext) -> byte[]`,
      `DecryptString(ciphertext) -> string`. Mirrors Electron's
      `safeStorage` API. Optional convenience layer
      `SetSecret(key, value)` / `GetSecret(key)` /
      `DeleteSecret(key)` that stores the encrypted blob under
      `AppDirs.StateDirectory` keyed by `AppManifest.Identity.Id`.
      - **Windows:** `ProtectedData.Protect` / `Unprotect`
        (DPAPI) with `DataProtectionScope.CurrentUser`. Already
        available in `System.Security.Cryptography` on .NET 10.
      - **macOS:** Keychain Services
        (`SecItemAdd` / `SecItemCopyMatching` / `SecItemDelete`)
        keyed by service = `Identity.Id`, account = caller key.
        Encryption is implicit — items are protected by the user's
        login keychain.
      - **Linux:** Secret Service API via D-Bus
        (`org.freedesktop.secrets`), backed by gnome-keyring or
        KWallet. Fallback path: `libsecret` if D-Bus is missing
        (rare on desktop). On headless / SSH sessions
        `IsEncryptionAvailable` should return `false` so callers
        can choose to refuse to start vs. fall back to a less-safe
        store.
- [ ] **Bridge** `zero-native.safeStorage.encrypt` /
      `decrypt` / `isEncryptionAvailable`. Plaintext crosses the
      bridge as a string and the ciphertext as base64. Gated by a
      new `"safeStorage"` permission, default-deny.
- [ ] **Manifest hook.** `AppManifest.SafeStorage.Backend`
      override (`Auto` / `Dpapi` / `Keychain` /
      `SecretService` / `Plaintext`) for tests and CI.

### 14. webContents zoom + find-in-page

- [ ] **Zoom.** `IWindowZoomService.Set(windowId, factor)` /
      `Get(windowId) -> double` / `Step(windowId, delta)` /
      `Reset(windowId)`. Factor range 0.25–5.0 to match Chromium.
      Persist per-origin zoom across runs via a new
      `IZoomStore` (sibling of `IWindowStateStore`).
      - WebView2: `CoreWebView2Controller.ZoomFactor`.
      - WKWebView: `pageZoom` property (macOS 14+) or
        `setMagnification:` for older macOS.
      - WebKitGTK: `webkit_web_view_set_zoom_level`.
      - CEF: `CefBrowser.GetHost().SetZoomLevel(log2(factor) /
        log2(1.2))` — Chromium uses log-step internally.
- [ ] **Find-in-page.** `IFindService.StartFind(windowId, text,
      options) -> FindHandle` with options
      `{ matchCase, forward, findNext, wordStart }`. Handle
      exposes `Next()`, `Previous()`, `Stop()`. Emits
      `find:result(handle, activeMatchOrdinal, matches,
      selectionRect, finalUpdate)`.
      - WebView2: `CoreWebView2.Find` (preview API as of WebView2
        Runtime 124).
      - WKWebView: macOS 14+ `find(_:configuration:)`; older
        macOS uses `evaluateJavaScript` over `window.find`.
      - WebKitGTK: `webkit_find_controller_*`.
      - CEF: `CefBrowserHost.Find` +
        `CefFindHandler.OnFindResult`.
- [ ] **Bridge** `zero-native.window.setZoom` / `getZoom` /
      `findInPage` / `stopFindInPage`. Both gated by a new
      `"window"` extension (existing permission, just new
      verbs).
- [ ] **Default accelerators** (after #1 + #8 land):
      `CommandOrControl+=` / `-` / `0` for zoom, `Command+F` /
      `F3` for find.

### 15. Print / printToPDF

- [ ] **`IPrintService.Print(windowId, PrintOptions)` and
      `PrintToPdf(windowId, PdfOptions) -> byte[]`**. Options
      mirror Electron: `silent`, `printBackground`, `deviceName`,
      `color`, `margins`, `landscape`, `scaleFactor`,
      `pagesPerSheet`, `collate`, `copies`, `pageRanges`,
      `duplex`, `dpi`, `header`/`footer`, `pageSize`. PDF returns
      raw bytes the caller can save or stream.
      - **WebView2:** `CoreWebView2.PrintAsync(printSettings)` and
        `CoreWebView2.PrintToPdfAsync(path, printSettings)`. Print
        settings constructed via
        `CoreWebView2Environment.CreatePrintSettings`.
      - **WKWebView:** macOS 14+
        `webView.pdf(configuration:) -> Data`. For print, build
        an `NSPrintOperation` from
        `webView.printOperation(with:)`. The older fallback path
        uses `WKWebView.createPDF` (macOS 14) or a JS
        `window.print()` round-trip — document the limitation
        for macOS < 14 and treat PDF as the primary path on macOS.
      - **WebKitGTK:** `webkit_print_operation_new` +
        `webkit_print_operation_print` (interactive) /
        `webkit_print_operation_run_dialog` /
        `print_to_pdf` via `webkit_print_operation_set_print_settings`
        with `GtkPrintSettings.output-uri` pointing at a temp file.
      - **CEF:** `CefBrowserHost.Print` /
        `PrintToPDF(path, settings, callback)`. Settings cover
        almost the full Electron surface.
- [ ] **Bridge** `zero-native.window.print` /
      `printToPdf`. PDF data returns to JS as base64. Gated by a
      new `"printing"` permission.
- [ ] **Headless considerations.** PDF export is the most common
      use case (invoice / report generation). Make sure
      `PrintToPdf` works on a hidden / off-screen window so apps
      can render PDFs without flashing UI — Win32 needs an
      `SW_HIDE` window, macOS works with an `NSWindow` whose
      `isVisible = false`, GTK needs `gtk_widget_show` deferred.

---

## Cross-cutting work

- [ ] **Extend `ManifestPermission`** with `Menu`, `DevTools`,
      `Screen`, `GlobalShortcut`, `SafeStorage`, `Printing` (the
      existing `Notifications` and `Window` already cover items
      #2 / #4 / #8 / #14).
- [ ] **Extend `BridgePolicy.BuiltinBridge`** with namespaces
      `menu`, `notification`, `theme`, `screen`, `globalShortcut`,
      `accelerator`, `safeStorage`. Each gated by the matching
      permission above.
- [ ] **Sample coverage.** Add a feature-matrix page to
      `samples/ZeroNative.Sample` that exercises each new bridge
      command so a smoke test (`dotnet run`) demonstrates the
      working features per backend.
- [ ] **Tests.** Add a `tests/ZeroNative.Core.Tests/Platform/`
      file per new service that validates the contract against an
      in-memory fake platform (the existing tests under
      `Bridge/` / `Security/` are the template).

## Verification

For each item:
1. `dotnet build` and `dotnet test` clean on Linux CI.
2. Run `samples/ZeroNative.Sample` on the relevant OS and exercise
   the new bridge command from the WebView's console.
3. Confirm `samples/ZeroNative.Sample.Cef` either honours the
   feature or returns a clean `UnsupportedServiceException` when
   the CEF backend can't (matching the existing pattern in
   `CefPlatform.cs`).
