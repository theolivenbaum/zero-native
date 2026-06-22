using Xunit;
using ZeroNative.Platform;
using ZeroNative.Runtime;
using ZeroNative.Security;

namespace ZeroNative.Tests;

public class WindowControlBridgeTests
{
    private static void Dispatch(ZeroNative.Runtime.Runtime runtime, string command, string payload, string origin = "zero://inline", ulong windowId = 1)
    {
        runtime.DispatchPlatformEvent(new AppBuilder().Named("ctl").Build(),
            new PlatformEvent.BridgeReceived(new BridgeMessage(
                $$"""{"id":"t","command":"{{command}}","payload":{{payload}}}""", origin, windowId)));
    }

    private static (ZeroNative.Runtime.Runtime, NullPlatform) WindowHarness()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform,
            JsWindowApi = true,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.Window }),
        });
        return (runtime, platform);
    }

    [Fact]
    public void Window_ShowHideReload_RouteToPlatform()
    {
        var (runtime, platform) = WindowHarness();

        Dispatch(runtime, "zero-native.window.show", "null", windowId: 3);
        Dispatch(runtime, "zero-native.window.hide", "null", windowId: 3);
        Dispatch(runtime, "zero-native.window.reload", "null", windowId: 7);

        Assert.Contains((3ul, "show", ""), platform.WindowControlLog);
        Assert.Contains((3ul, "hide", ""), platform.WindowControlLog);
        Assert.Contains((7ul, "reload", ""), platform.WindowControlLog);
    }

    [Fact]
    public void Window_SetTitleNavigateExecuteJs_CarryArguments()
    {
        var (runtime, platform) = WindowHarness();

        Dispatch(runtime, "zero-native.window.setTitle", """{"title":"Hello"}""");
        Dispatch(runtime, "zero-native.window.navigate", """{"url":"https://example.com/x"}""");
        Dispatch(runtime, "zero-native.window.executeJs", """{"script":"alert(1)"}""");
        Dispatch(runtime, "zero-native.window.setAlwaysOnTop", """{"alwaysOnTop":true}""");
        Dispatch(runtime, "zero-native.window.setResizable", """{"resizable":false}""");

        Assert.Contains((1ul, "setTitle", "Hello"), platform.WindowControlLog);
        Assert.Contains((1ul, "navigate", "https://example.com/x"), platform.WindowControlLog);
        Assert.Contains((1ul, "executeJs", "alert(1)"), platform.WindowControlLog);
        Assert.Contains((1ul, "setAlwaysOnTop", "true"), platform.WindowControlLog);
        Assert.Contains((1ul, "setResizable", "false"), platform.WindowControlLog);
    }

    [Fact]
    public void Window_SetSize_PushesFrameToPlatform()
    {
        var (runtime, platform) = WindowHarness();

        Dispatch(runtime, "zero-native.window.setSize", """{"width":300,"height":200}""", windowId: 1);

        Assert.True(platform.WindowFrameOverrides.TryGetValue(1ul, out var frame));
        Assert.Equal(300f, frame.Width);
        Assert.Equal(200f, frame.Height);
    }

    [Fact]
    public void Window_SelectorDefaultsToCallerWindow()
    {
        var (runtime, platform) = WindowHarness();

        // No id/label in payload → resolves to the calling window (id 5).
        Dispatch(runtime, "zero-native.window.show", "null", windowId: 5);

        Assert.Contains((5ul, "show", ""), platform.WindowControlLog);
    }

    [Fact]
    public void DevTools_RequiresDevToolsPermission_NotWindow()
    {
        // Harness only grants the window permission.
        var (runtime, platform) = WindowHarness();

        Dispatch(runtime, "zero-native.window.openDevtools", "null");
        Assert.Contains("permission_denied", platform.LastBridgeResponse);
        Assert.DoesNotContain(platform.WindowControlLog, e => e.Op == "openDevtools");
    }

    [Fact]
    public void DevTools_GrantedWithDevToolsPermission()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.DevTools }),
        });

        Dispatch(runtime, "zero-native.window.openDevtools", "null", windowId: 2);
        Dispatch(runtime, "zero-native.window.closeDevtools", "null", windowId: 2);

        Assert.Contains((2ul, "openDevtools", ""), platform.WindowControlLog);
        Assert.Contains((2ul, "closeDevtools", ""), platform.WindowControlLog);
    }

    [Fact]
    public void Notification_Show_RequiresNotificationsPermission()
    {
        var platform = new NullPlatform();
        var denied = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.Window }),
        });
        Dispatch(denied, "zero-native.notification.show", """{"title":"Hi"}""");
        Assert.Contains("permission_denied", platform.LastBridgeResponse);

        var platform2 = new NullPlatform();
        var allowed = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform2,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.Notifications }),
        });
        Dispatch(allowed, "zero-native.notification.show", """{"title":"Build done","body":"OK","tag":"build"}""");

        Assert.Single(platform2.Notifications);
        Assert.Equal("Build done", platform2.Notifications[0].Title);
        Assert.Equal("OK", platform2.Notifications[0].Body);
        Assert.Equal("build", platform2.Notifications[0].Tag);
        Assert.Contains("\"ok\":true", platform2.LastBridgeResponse);
    }

    [Fact]
    public void Menu_SetApplicationMenu_ParsesTemplate()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.Menu }),
        });

        Dispatch(runtime, "zero-native.menu.setApplicationMenu",
            """{"items":[{"label":"File","submenu":[{"id":"open","label":"Open","accelerator":"CmdOrCtrl+O"},{"type":"separator"},{"id":"quit","label":"Quit","role":"quit"}]}]}""");

        Assert.NotNull(platform.LastApplicationMenu);
        var menu = platform.LastApplicationMenu!;
        Assert.Single(menu.Items);
        var file = menu.Items[0];
        Assert.Equal("File", file.Label);
        Assert.Equal(MenuItemType.Submenu, file.Type);
        Assert.Equal(3, file.Submenu.Count);
        Assert.Equal("open", file.Submenu[0].Id);
        Assert.Equal("CmdOrCtrl+O", file.Submenu[0].Accelerator);
        Assert.Equal(MenuItemType.Separator, file.Submenu[1].Type);
        Assert.Equal("quit", file.Submenu[2].Role);
    }

    [Fact]
    public void Menu_ShowContextMenu_CarriesCoordinates()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions
        {
            Platform = platform,
            Security = new SecurityPolicy(Permissions: new[] { Permissions.Menu }),
        });

        Dispatch(runtime, "zero-native.menu.showContextMenu",
            """{"x":12,"y":34,"items":[{"id":"copy","label":"Copy","role":"copy"}]}""", windowId: 4);

        Assert.NotNull(platform.LastContextMenu);
        var ctx = platform.LastContextMenu!.Value;
        Assert.Equal(4ul, ctx.WindowId);
        Assert.Equal(12, ctx.X);
        Assert.Equal(34, ctx.Y);
        Assert.Single(ctx.Menu.Items);
        Assert.Equal("copy", ctx.Menu.Items[0].Id);
    }
}
