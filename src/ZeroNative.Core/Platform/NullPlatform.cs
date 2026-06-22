using ZeroNative.Security;

namespace ZeroNative.Platform;

/// <summary>
/// Deterministic in-memory platform used for tests and as a reference implementation.
/// Emits the canonical lifecycle without doing any UI.
/// </summary>
public sealed class NullPlatform : IPlatform, IPlatformServices
{
    private readonly List<WindowInfo> _windows = new();
    private readonly Dictionary<ulong, WebViewSource> _windowSources = new();
    private readonly Dictionary<ulong, string> _windowBridgeResponses = new();
    private readonly List<WindowEventRecord> _windowEvents = new();
    private readonly Dictionary<ulong, Primitives.RectF> _windowFrameOverrides = new();

    public string Name => "null";
    public Surface Surface { get; }
    public AppInfo AppInfo { get; }
    public WebEngine WebEngine { get; }
    public IPlatformServices Services => this;
    public uint RequestedFrames { get; init; } = 1;

    public WebViewSource? LoadedSource { get; private set; }
    public SecurityPolicy LastSecurityPolicy { get; private set; } = new();

    public string LastBridgeResponse { get; private set; } = "";
    public ulong LastBridgeResponseWindowId { get; private set; }

    /// <summary>Source loaded into each known window, keyed by window id.</summary>
    public IReadOnlyDictionary<ulong, WebViewSource> WindowSources => _windowSources;

    /// <summary>Most recent bridge response delivered per window, keyed by window id.</summary>
    public IReadOnlyDictionary<ulong, string> WindowBridgeResponses => _windowBridgeResponses;

    /// <summary>Every <c>EmitWindowEvent</c> call observed, in dispatch order.</summary>
    public IReadOnlyList<WindowEventRecord> WindowEvents => _windowEvents;

    public NullPlatform()
        : this(new Surface(), WebEngine.System, new AppInfo()) { }

    public NullPlatform(Surface surface)
        : this(surface, WebEngine.System, new AppInfo()) { }

    public NullPlatform(Surface surface, WebEngine engine, AppInfo appInfo)
    {
        Surface = surface;
        WebEngine = engine;
        AppInfo = appInfo;
    }

    public void Run(Action<PlatformEvent> handler)
    {
        handler(new PlatformEvent.AppStart());
        handler(new PlatformEvent.SurfaceResized(Surface));

        var count = AppInfo.StartupWindowCount();
        for (var i = 0; i < count; i++)
        {
            var window = AppInfo.ResolvedStartupWindow(i);
            handler(new PlatformEvent.WindowFrameChanged(new WindowState
            {
                Id = window.Id,
                Label = window.Label,
                Title = window.ResolvedTitle(AppInfo.AppName),
                Frame = window.DefaultFrame,
                ScaleFactor = Surface.ScaleFactor,
                Open = true,
                Focused = i == 0,
            }));
        }

        for (var i = 0; i < RequestedFrames; i++)
        {
            handler(new PlatformEvent.FrameRequested());
        }

        handler(new PlatformEvent.AppShutdown());
    }

    void IPlatformServices.LoadWindowWebView(ulong windowId, WebViewSource source)
    {
        _windowSources[windowId] = source;
        if (windowId == 1) LoadedSource = source;
    }

    void IPlatformServices.CompleteWindowBridge(ulong windowId, string response)
    {
        LastBridgeResponse = response;
        LastBridgeResponseWindowId = windowId;
        _windowBridgeResponses[windowId] = response;
    }

    WindowInfo IPlatformServices.CreateWindow(WindowOptions options)
    {
        if (_windows.Count >= PlatformLimits.MaxWindows) throw new WindowLimitReachedException();
        if (_windows.Any(w => w.Id == options.Id)) throw new DuplicateWindowException("Duplicate window id");
        if (_windows.Any(w => w.Label == options.Label)) throw new DuplicateWindowException("Duplicate window label");

        var info = new WindowInfo
        {
            Id = options.Id,
            Label = options.Label,
            Title = options.ResolvedTitle(AppInfo.AppName),
            Frame = options.DefaultFrame,
            ScaleFactor = Surface.ScaleFactor,
            Open = true,
            Focused = false,
        };
        _windows.Add(info);
        return info;
    }

    void IPlatformServices.FocusWindow(ulong windowId)
    {
        var idx = _windows.FindIndex(w => w.Id == windowId);
        if (idx < 0) throw new WindowNotFoundException();
        for (var i = 0; i < _windows.Count; i++)
        {
            _windows[i] = _windows[i] with { Focused = i == idx };
        }
    }

    void IPlatformServices.CloseWindow(ulong windowId)
    {
        var idx = _windows.FindIndex(w => w.Id == windowId);
        if (idx < 0) throw new WindowNotFoundException();
        _windows[idx] = _windows[idx] with { Open = false, Focused = false };
    }

    void IPlatformServices.SetWindowFrame(ulong windowId, Primitives.RectF frame)
    {
        var idx = _windows.FindIndex(w => w.Id == windowId);
        if (idx >= 0) _windows[idx] = _windows[idx] with { Frame = frame };
        _windowFrameOverrides[windowId] = frame;
    }

    /// <summary>Latest frame requested per window via <c>SetWindowFrame</c>.</summary>
    public IReadOnlyDictionary<ulong, Primitives.RectF> WindowFrameOverrides => _windowFrameOverrides;

    private readonly List<(ulong WindowId, string Op, string Arg)> _windowControlLog = new();
    private readonly List<NotificationOptions> _notifications = new();
    private readonly List<uint> _closedNotifications = new();

    /// <summary>Ordered log of window-control calls: (windowId, op, arg).</summary>
    public IReadOnlyList<(ulong WindowId, string Op, string Arg)> WindowControlLog => _windowControlLog;

    /// <summary>Every notification shown, in order.</summary>
    public IReadOnlyList<NotificationOptions> Notifications => _notifications;

    /// <summary>Notification ids passed to <c>CloseNotification</c>.</summary>
    public IReadOnlyList<uint> ClosedNotifications => _closedNotifications;

    /// <summary>Last application menu installed via <c>SetApplicationMenu</c>.</summary>
    public MenuTemplate? LastApplicationMenu { get; private set; }

    /// <summary>Last context menu request: (windowId, menu, x, y).</summary>
    public (ulong WindowId, MenuTemplate Menu, int X, int Y)? LastContextMenu { get; private set; }

    void IPlatformServices.ShowWindow(ulong windowId) => _windowControlLog.Add((windowId, "show", ""));
    void IPlatformServices.HideWindow(ulong windowId) => _windowControlLog.Add((windowId, "hide", ""));

    void IPlatformServices.SetWindowTitle(ulong windowId, string title)
    {
        var idx = _windows.FindIndex(w => w.Id == windowId);
        if (idx >= 0) _windows[idx] = _windows[idx] with { Title = title };
        _windowControlLog.Add((windowId, "setTitle", title));
    }

    void IPlatformServices.SetWindowResizable(ulong windowId, bool resizable)
        => _windowControlLog.Add((windowId, "setResizable", resizable ? "true" : "false"));

    void IPlatformServices.SetWindowAlwaysOnTop(ulong windowId, bool alwaysOnTop)
        => _windowControlLog.Add((windowId, "setAlwaysOnTop", alwaysOnTop ? "true" : "false"));

    void IPlatformServices.ReloadWindow(ulong windowId) => _windowControlLog.Add((windowId, "reload", ""));

    void IPlatformServices.NavigateWindow(ulong windowId, string url)
        => _windowControlLog.Add((windowId, "navigate", url));

    void IPlatformServices.ExecuteJavaScript(ulong windowId, string script)
        => _windowControlLog.Add((windowId, "executeJs", script));

    void IPlatformServices.OpenDevTools(ulong windowId) => _windowControlLog.Add((windowId, "openDevtools", ""));
    void IPlatformServices.CloseDevTools(ulong windowId) => _windowControlLog.Add((windowId, "closeDevtools", ""));

    uint IPlatformServices.ShowNotification(NotificationOptions options)
    {
        _notifications.Add(options);
        return (uint)_notifications.Count;
    }

    void IPlatformServices.CloseNotification(uint notificationId) => _closedNotifications.Add(notificationId);

    void IPlatformServices.SetApplicationMenu(MenuTemplate menu) => LastApplicationMenu = menu;

    void IPlatformServices.ShowContextMenu(ulong windowId, MenuTemplate menu, int x, int y)
        => LastContextMenu = (windowId, menu, x, y);

    void IPlatformServices.ConfigureSecurityPolicy(SecurityPolicy policy)
    {
        LastSecurityPolicy = policy;
    }

    void IPlatformServices.EmitWindowEvent(ulong windowId, string eventName, string detailJson)
    {
        _windowEvents.Add(new WindowEventRecord(windowId, eventName, detailJson));
    }

    private readonly Dictionary<ulong, Surface> _windowSurfaces = new();

    /// <summary>
    /// Per-window surfaces returned by <c>GetWindowSurface</c>. Seed this to override
    /// the synthetic handle for a given window id; ids not present here fall back to a
    /// deterministic synthetic handle (the window id itself) keyed by window id.
    /// </summary>
    public IDictionary<ulong, Surface> WindowSurfaces => _windowSurfaces;

    Surface IPlatformServices.GetWindowSurface(ulong windowId)
    {
        if (_windowSurfaces.TryGetValue(windowId, out var seeded)) return seeded;

        return Surface with
        {
            Id = windowId,
            // Deterministic synthetic handle keyed by the window id so tests can assert
            // the per-window round-trip without any real native window.
            NativeHandle = (IntPtr)windowId,
            HandleKind = SurfaceHandleKind.Win32Hwnd,
        };
    }
}

/// <summary>
/// Snapshot of a single <see cref="IPlatformServices.EmitWindowEvent"/> call.
/// </summary>
public sealed record WindowEventRecord(ulong WindowId, string Name, string DetailJson);
