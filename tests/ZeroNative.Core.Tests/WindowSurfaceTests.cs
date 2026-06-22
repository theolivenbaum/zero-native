using Xunit;
using ZeroNative.Platform;
using ZeroNative.Primitives;
using ZeroNative.Runtime;

namespace ZeroNative.Tests;

public class WindowSurfaceTests
{
    private static (ZeroNative.Runtime.Runtime Runtime, NullPlatform Platform) CreateRunningHarness()
    {
        var platform = new NullPlatform();
        var runtime = new ZeroNative.Runtime.Runtime(new RuntimeOptions { Platform = platform });
        var app = new AppBuilder()
            .Named("surface")
            .WithSource(WebViewSource.Html("<p>main</p>"))
            .Build();
        runtime.Run(app);
        return (runtime, platform);
    }

    [Fact]
    public void GetWindowSurface_ReturnsPerWindowHandle()
    {
        var (runtime, _) = CreateRunningHarness();

        var secondary = runtime.CreateWindow(new WindowCreateOptions
        {
            Label = "tools",
            Title = "Tools",
            Source = WebViewSource.Html("<p>tools</p>"),
        });

        var mainSurface = runtime.GetWindowSurface(1);
        var toolsSurface = runtime.GetWindowSurface(secondary.Id);

        // NullPlatform keys its synthetic handle on the window id.
        Assert.Equal(1ul, mainSurface.Id);
        Assert.Equal((IntPtr)1, mainSurface.NativeHandle);
        Assert.Equal(SurfaceHandleKind.Win32Hwnd, mainSurface.HandleKind);

        Assert.Equal(secondary.Id, toolsSurface.Id);
        Assert.Equal((IntPtr)secondary.Id, toolsSurface.NativeHandle);
        Assert.NotEqual(mainSurface.NativeHandle, toolsSurface.NativeHandle);
    }

    [Fact]
    public void GetWindowSurface_UnknownId_Throws()
    {
        var (runtime, _) = CreateRunningHarness();

        Assert.Throws<WindowNotFoundException>(() => runtime.GetWindowSurface(9999));
    }

    [Fact]
    public void GetWindowSurface_MainWindowSurface_StillResolves()
    {
        var (runtime, platform) = CreateRunningHarness();

        // The legacy single main-window Surface property is unchanged.
        Assert.Equal(platform.Surface.Id, runtime.Surface.Id);

        // ...and the per-window lookup resolves the same primary window.
        var perWindow = runtime.GetWindowSurface(1);
        Assert.Equal(1ul, perWindow.Id);
    }

    [Fact]
    public void GetWindowSurface_RespectsSeededOverride()
    {
        var (runtime, platform) = CreateRunningHarness();

        var custom = new Surface
        {
            Id = 1,
            Size = new SizeF(800, 600),
            NativeHandle = (IntPtr)0xDEAD,
            HandleKind = SurfaceHandleKind.X11Window,
            DisplayHandle = (IntPtr)0xBEEF,
        };
        platform.WindowSurfaces[1] = custom;

        var resolved = runtime.GetWindowSurface(1);
        Assert.Equal((IntPtr)0xDEAD, resolved.NativeHandle);
        Assert.Equal(SurfaceHandleKind.X11Window, resolved.HandleKind);
        Assert.Equal((IntPtr)0xBEEF, resolved.DisplayHandle);
    }
}
