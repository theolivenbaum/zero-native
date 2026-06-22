using System.Text;
using System.Text.Json;

namespace ZeroNative.Bridge;

/// <summary>
/// Binary payload convention for the bridge. Binary data crosses the boundary
/// inside the existing JSON-string transport using a tagged envelope object:
///
/// <code>{"$zn":"bytes","b64":"&lt;base64&gt;"}</code>
///
/// A handler returns <see cref="Encode(ReadOnlySpan{byte})"/> directly as its
/// result string; the JS shim (see <see cref="BridgeJavascript"/>) revives the
/// envelope into a real <c>Uint8Array</c> before resolving the caller's promise,
/// and conversely serializes outbound <c>Uint8Array</c>/<c>ArrayBuffer</c>
/// payloads into the same envelope.
///
/// <para>
/// Scope: this is a <b>top-level value</b> convention. <see cref="Encode"/>
/// produces a standalone JSON value and <see cref="TryDecode"/> recognises an
/// envelope only when it is the whole JSON value (optionally surrounded by
/// whitespace). Binary nested inside a larger object/array is not transparently
/// revived on the C# side — handlers that need that can compose envelopes
/// manually. The JS shim, by contrast, walks nested values in both directions
/// so browser callers can pass and receive <c>Uint8Array</c> anywhere in a
/// payload; only the top-level revival is mirrored here in managed code, which
/// is sufficient for the documented "return binary without manual encoding"
/// use case.
/// </para>
/// </summary>
public static class BridgeBinary
{
    /// <summary>The discriminator value carried by the <c>$zn</c> tag.</summary>
    public const string BytesTag = "bytes";

    private const string TagProperty = "$zn";
    private const string DataProperty = "b64";

    /// <summary>
    /// Encodes <paramref name="data"/> into the binary envelope JSON string,
    /// usable directly as a bridge handler result.
    /// </summary>
    /// <exception cref="BridgeHandlerException">
    /// Thrown with <see cref="BridgeErrorCode.PayloadTooLarge"/> when the encoded
    /// envelope would exceed <see cref="BridgeLimits.MaxResultBytes"/>.
    /// </exception>
    public static string Encode(ReadOnlySpan<byte> data)
    {
        var b64 = data.IsEmpty ? string.Empty : Convert.ToBase64String(data);

        // {"$zn":"bytes","b64":"<b64>"} — the only character that can need
        // escaping inside the value is none (base64 alphabet is JSON-safe),
        // so we can compute the final length up front for the limit check.
        var prefix = "{\"" + TagProperty + "\":\"" + BytesTag + "\",\"" + DataProperty + "\":\"";
        const string suffix = "\"}";
        var total = prefix.Length + b64.Length + suffix.Length;

        if (total > BridgeLimits.MaxResultBytes)
        {
            throw new BridgeHandlerException(
                "Bridge binary result is too large",
                BridgeErrorCode.PayloadTooLarge);
        }

        return new StringBuilder(total).Append(prefix).Append(b64).Append(suffix).ToString();
    }

    /// <summary>
    /// Attempts to decode a top-level binary envelope JSON string back into bytes.
    /// Returns <c>false</c> (with <paramref name="data"/> set to an empty array)
    /// when <paramref name="json"/> is not a well-formed binary envelope.
    /// </summary>
    public static bool TryDecode(string? json, out byte[] data)
    {
        data = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            return TryDecode(doc.RootElement, out data);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Attempts to decode a JSON element as a binary envelope. Useful for callers
    /// that have already parsed the surrounding payload and want to recognise a
    /// nested envelope value.
    /// </summary>
    public static bool TryDecode(JsonElement element, out byte[] data)
    {
        data = Array.Empty<byte>();

        if (element.ValueKind != JsonValueKind.Object) return false;
        if (!IsEnvelope(element)) return false;

        if (!element.TryGetProperty(DataProperty, out var b64El) ||
            b64El.ValueKind != JsonValueKind.String)
            return false;

        var b64 = b64El.GetString();
        if (string.IsNullOrEmpty(b64))
        {
            data = Array.Empty<byte>();
            return true;
        }

        try
        {
            data = Convert.FromBase64String(b64);
            return true;
        }
        catch (FormatException)
        {
            data = Array.Empty<byte>();
            return false;
        }
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="element"/> is an object carrying
    /// the binary envelope discriminator (<c>"$zn":"bytes"</c>), regardless of
    /// whether its <c>b64</c> data is valid.
    /// </summary>
    public static bool IsEnvelope(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return false;
        return element.TryGetProperty(TagProperty, out var tagEl)
            && tagEl.ValueKind == JsonValueKind.String
            && tagEl.GetString() == BytesTag;
    }
}
