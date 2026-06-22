namespace ZeroNative.Bridge;

/// <summary>
/// Shared JavaScript snippet that each platform backend injects at document creation.
/// It exposes <c>window.zero.invoke(command, payload?)</c> returning a Promise, and
/// routes responses back via <c>window.__zero_native_bridge_response(response)</c>
/// (which the platform host evaluates from .NET land after dispatch completes).
/// </summary>
public static class BridgeJavascript
{
    /// <summary>The transport channels the host can wire up.</summary>
    public enum Channel
    {
        /// <summary>Uses <c>window.chrome.webview.postMessage</c> (WebView2).</summary>
        ChromeWebView,
        /// <summary>Uses <c>window.webkit.messageHandlers.<see cref="HandlerName"/>.postMessage</c> (WKWebView / WebKitGTK user-content manager).</summary>
        WebKitMessageHandler,
        /// <summary>Uses a global <c>window.__zero_native_send</c> function exposed by the host (CEF V8 binding).</summary>
        GlobalFunction,
    }

    /// <summary>The script-message handler name registered with WKWebView / WebKitGTK.</summary>
    public const string HandlerName = "zeroNativeBridge";

    /// <summary>Produces the JS shim. Inject this at document creation in every page.</summary>
    public static string Build(Channel channel) => $@"
(function () {{
  if (window.zero && window.zero.__installed) return;
  var pending = Object.create(null);
  var seq = 0;

  // Binary envelope convention shared with the .NET BridgeBinary helper:
  //   {{ ""$zn"": ""bytes"", ""b64"": ""<base64>"" }}
  // `encodeBinary` rewrites outbound Uint8Array/ArrayBuffer values into the
  // envelope before JSON.stringify; `reviveBinary` turns envelopes found in an
  // inbound result back into real Uint8Array values. Both walk nested objects
  // and arrays so binary may appear anywhere in a payload.
  function toBase64(bytes) {{
    var bin = '';
    for (var i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
  }}
  function fromBase64(b64) {{
    var bin = atob(b64);
    var out = new Uint8Array(bin.length);
    for (var i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    return out;
  }}
  function encodeBinary(value) {{
    if (value === null || value === undefined) return value;
    if (value instanceof Uint8Array) return {{ $zn: 'bytes', b64: toBase64(value) }};
    if (value instanceof ArrayBuffer) return {{ $zn: 'bytes', b64: toBase64(new Uint8Array(value)) }};
    if (ArrayBuffer.isView(value)) return {{ $zn: 'bytes', b64: toBase64(new Uint8Array(value.buffer, value.byteOffset, value.byteLength)) }};
    if (Array.isArray(value)) {{
      var arr = new Array(value.length);
      for (var i = 0; i < value.length; i++) arr[i] = encodeBinary(value[i]);
      return arr;
    }}
    if (typeof value === 'object') {{
      var obj = {{}};
      for (var k in value) {{ if (Object.prototype.hasOwnProperty.call(value, k)) obj[k] = encodeBinary(value[k]); }}
      return obj;
    }}
    return value;
  }}
  function reviveBinary(value) {{
    if (value === null || value === undefined || typeof value !== 'object') return value;
    if (value.$zn === 'bytes' && typeof value.b64 === 'string') return fromBase64(value.b64);
    if (Array.isArray(value)) {{
      for (var i = 0; i < value.length; i++) value[i] = reviveBinary(value[i]);
      return value;
    }}
    for (var k in value) {{ if (Object.prototype.hasOwnProperty.call(value, k)) value[k] = reviveBinary(value[k]); }}
    return value;
  }}

  function post(message) {{
    var payload = JSON.stringify(encodeBinary(message));
    {SendSnippet(channel)}
  }}

  function invoke(command, payload) {{
    return new Promise(function (resolve, reject) {{
      var id = 'znv-' + (++seq) + '-' + Date.now().toString(36);
      pending[id] = {{ resolve: resolve, reject: reject }};
      post({{ id: id, command: command, payload: payload === undefined ? null : payload }});
    }});
  }}

  window.__zero_native_bridge_response = function (response) {{
    if (!response || typeof response !== 'object') return;
    var entry = pending[response.id];
    if (!entry) return;
    delete pending[response.id];
    if (response.ok) entry.resolve(reviveBinary(response.result));
    else entry.reject(Object.assign(new Error(response.error && response.error.message || 'Bridge error'), {{ code: response.error && response.error.code }}));
  }};

  // Native events are delivered by the host as DOM CustomEvents (see
  // IPlatformServices.EmitWindowEvent). `zero.on` is a thin wrapper that
  // unwraps the CustomEvent detail and returns an unsubscribe function.
  function on(name, handler) {{
    var wrapped = function (e) {{ handler(e.detail); }};
    window.addEventListener(name, wrapped);
    return function () {{ window.removeEventListener(name, wrapped); }};
  }}

  window.zero = Object.freeze({{
    invoke: invoke,
    on: on,
    __installed: true,
    window: {{
      list: function () {{ return invoke('zero-native.window.list', null); }},
      create: function (opts) {{ return invoke('zero-native.window.create', opts); }},
      focus: function (selector) {{ return invoke('zero-native.window.focus', selector); }},
      close: function (selector) {{ return invoke('zero-native.window.close', selector); }},
      show: function (selector) {{ return invoke('zero-native.window.show', selector); }},
      hide: function (selector) {{ return invoke('zero-native.window.hide', selector); }},
      reload: function (selector) {{ return invoke('zero-native.window.reload', selector); }},
      setTitle: function (opts) {{ return invoke('zero-native.window.setTitle', opts); }},
      setSize: function (opts) {{ return invoke('zero-native.window.setSize', opts); }},
      setPosition: function (opts) {{ return invoke('zero-native.window.setPosition', opts); }},
      setResizable: function (opts) {{ return invoke('zero-native.window.setResizable', opts); }},
      setAlwaysOnTop: function (opts) {{ return invoke('zero-native.window.setAlwaysOnTop', opts); }},
      navigate: function (opts) {{ return invoke('zero-native.window.navigate', opts); }},
      executeJs: function (opts) {{ return invoke('zero-native.window.executeJs', opts); }},
      openDevtools: function (selector) {{ return invoke('zero-native.window.openDevtools', selector); }},
      closeDevtools: function (selector) {{ return invoke('zero-native.window.closeDevtools', selector); }}
    }},
    dialog: {{
      openFile: function (opts) {{ return invoke('zero-native.dialog.openFile', opts); }},
      saveFile: function (opts) {{ return invoke('zero-native.dialog.saveFile', opts); }},
      showMessage: function (opts) {{ return invoke('zero-native.dialog.showMessage', opts); }}
    }},
    notification: {{
      show: function (opts) {{ return invoke('zero-native.notification.show', opts); }},
      close: function (opts) {{ return invoke('zero-native.notification.close', opts); }}
    }},
    menu: {{
      setApplicationMenu: function (menu) {{ return invoke('zero-native.menu.setApplicationMenu', menu); }},
      showContextMenu: function (opts) {{ return invoke('zero-native.menu.showContextMenu', opts); }}
    }}
  }});
}})();
";

    private static string SendSnippet(Channel channel) => channel switch
    {
        Channel.ChromeWebView => "window.chrome.webview.postMessage(payload);",
        Channel.WebKitMessageHandler => $"window.webkit.messageHandlers.{HandlerName}.postMessage(payload);",
        Channel.GlobalFunction => "window.__zero_native_send(payload);",
        _ => throw new ArgumentOutOfRangeException(nameof(channel)),
    };
}
