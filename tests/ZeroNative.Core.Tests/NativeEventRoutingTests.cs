using Xunit;
using ZeroNative.Platform;
using ZeroNative.Runtime;

namespace ZeroNative.Tests;

public class NativeEventRoutingTests
{
    [Fact]
    public void MenuAction_EmitsMenuActionWindowEvent()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions { Platform = platform });
        var app = new AppBuilder().Named("menus").Build();

        runtime.DispatchPlatformEvent(app, new PlatformEvent.MenuAction("file.open"));

        var ev = Assert.Single(platform.WindowEvents);
        Assert.Equal("menu:action", ev.Name);
        Assert.Contains("\"id\":\"file.open\"", ev.DetailJson);
    }

    [Fact]
    public void NotificationActivated_EmitsNotificationActionWindowEvent()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions { Platform = platform });
        var app = new AppBuilder().Named("notes").Build();

        runtime.DispatchPlatformEvent(app, new PlatformEvent.NotificationActivated(7, "reply"));

        var ev = Assert.Single(platform.WindowEvents);
        Assert.Equal("notification:action", ev.Name);
        Assert.Contains("\"id\":7", ev.DetailJson);
        Assert.Contains("\"action\":\"reply\"", ev.DetailJson);
    }
}
