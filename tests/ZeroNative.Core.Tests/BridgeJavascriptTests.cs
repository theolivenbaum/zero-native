using Xunit;
using ZeroNative.Bridge;

namespace ZeroNative.Tests;

public class BridgeJavascriptTests
{
    [Fact]
    public void Build_ChromeWebView_UsesChromePostMessage()
    {
        var js = BridgeJavascript.Build(BridgeJavascript.Channel.ChromeWebView);
        Assert.Contains("window.chrome.webview.postMessage", js);
        Assert.Contains("window.zero", js);
        Assert.Contains("__zero_native_bridge_response", js);
    }

    [Fact]
    public void Build_WebKitMessageHandler_UsesWebKitHandler()
    {
        var js = BridgeJavascript.Build(BridgeJavascript.Channel.WebKitMessageHandler);
        Assert.Contains($"window.webkit.messageHandlers.{BridgeJavascript.HandlerName}.postMessage", js);
    }

    [Fact]
    public void Build_GlobalFunction_UsesGlobalSendName()
    {
        var js = BridgeJavascript.Build(BridgeJavascript.Channel.GlobalFunction);
        Assert.Contains("window.__zero_native_send", js);
    }

    [Fact]
    public void Build_ExposesWindowAndDialogShortcuts()
    {
        var js = BridgeJavascript.Build(BridgeJavascript.Channel.ChromeWebView);
        Assert.Contains("zero-native.window.list", js);
        Assert.Contains("zero-native.window.create", js);
        Assert.Contains("zero-native.dialog.openFile", js);
    }

    [Fact]
    public void Build_IncludesBinaryEnvelopeHelpers()
    {
        var js = BridgeJavascript.Build(BridgeJavascript.Channel.ChromeWebView);
        // Outbound serialization of typed arrays into the envelope.
        Assert.Contains("function encodeBinary", js);
        Assert.Contains("value instanceof Uint8Array", js);
        Assert.Contains("value instanceof ArrayBuffer", js);
        Assert.Contains("$zn: 'bytes'", js);
        // Outbound payloads are run through encodeBinary before stringify.
        Assert.Contains("JSON.stringify(encodeBinary(message))", js);
        // Inbound results are revived back into Uint8Array.
        Assert.Contains("function reviveBinary", js);
        Assert.Contains("entry.resolve(reviveBinary(response.result))", js);
    }
}
