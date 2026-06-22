using System.Text.Json;
using Xunit;
using ZeroNative.Bridge;

namespace ZeroNative.Tests;

public class BridgeBinaryTests
{
    [Fact]
    public void Encode_ProducesTaggedEnvelope()
    {
        var data = new byte[] { 1, 2, 3, 4 };
        var json = BridgeBinary.Encode(data);
        Assert.Equal("""{"$zn":"bytes","b64":"AQIDBA=="}""", json);
    }

    [Fact]
    public void EncodeDecode_RoundTripsEmpty()
    {
        var json = BridgeBinary.Encode(ReadOnlySpan<byte>.Empty);
        Assert.Equal("""{"$zn":"bytes","b64":""}""", json);

        Assert.True(BridgeBinary.TryDecode(json, out var data));
        Assert.Empty(data);
    }

    [Fact]
    public void EncodeDecode_RoundTripsSmall()
    {
        var original = new byte[] { 0, 255, 128, 7, 42, 200 };
        var json = BridgeBinary.Encode(original);

        Assert.True(BridgeBinary.TryDecode(json, out var decoded));
        Assert.Equal(original, decoded);
    }

    [Fact]
    public void EncodeDecode_RoundTripsLargeBoundary()
    {
        // Pick a size whose base64 envelope stays just under MaxResultBytes so
        // Encode succeeds, then verify it survives the round trip.
        var size = 700 * 1024; // ~933 KiB base64, comfortably under 1 MiB.
        var original = new byte[size];
        for (var i = 0; i < size; i++) original[i] = (byte)(i * 31 + 7);

        var json = BridgeBinary.Encode(original);
        Assert.True(json.Length <= BridgeLimits.MaxResultBytes);

        Assert.True(BridgeBinary.TryDecode(json, out var decoded));
        Assert.Equal(original, decoded);
    }

    [Fact]
    public void Encode_OversizeThrowsPayloadTooLarge()
    {
        // Raw bytes already exceed the limit; base64 inflation makes it worse.
        var oversize = new byte[BridgeLimits.MaxResultBytes + 1];
        var ex = Assert.Throws<BridgeHandlerException>(() => BridgeBinary.Encode(oversize));
        Assert.Equal(BridgeErrorCode.PayloadTooLarge, ex.Code);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"a plain string\"")]
    [InlineData("123")]
    [InlineData("{\"pong\":true}")]
    [InlineData("{\"$zn\":\"other\",\"b64\":\"AQ==\"}")]
    [InlineData("[1,2,3]")]
    public void TryDecode_RejectsNonEnvelopeJson(string json)
    {
        Assert.False(BridgeBinary.TryDecode(json, out var data));
        Assert.Empty(data);
    }

    [Fact]
    public void TryDecode_RejectsMalformedJson()
    {
        Assert.False(BridgeBinary.TryDecode("{not json", out var data));
        Assert.Empty(data);
    }

    [Fact]
    public void TryDecode_RejectsMalformedBase64()
    {
        Assert.False(BridgeBinary.TryDecode("""{"$zn":"bytes","b64":"!!!not-base64!!!"}""", out var data));
        Assert.Empty(data);
    }

    [Fact]
    public void TryDecode_RejectsEnvelopeMissingData()
    {
        Assert.False(BridgeBinary.TryDecode("""{"$zn":"bytes"}""", out _));
    }

    [Fact]
    public void IsEnvelope_DetectsTagOnly()
    {
        using var withTag = JsonDocument.Parse("""{"$zn":"bytes","b64":"!!!"}""");
        Assert.True(BridgeBinary.IsEnvelope(withTag.RootElement));

        using var without = JsonDocument.Parse("""{"b64":"AQ=="}""");
        Assert.False(BridgeBinary.IsEnvelope(without.RootElement));
    }

    [Fact]
    public void Dispatch_HandlerReturningBinary_FlowsIntoSuccessResponse()
    {
        var payload = new byte[] { 9, 8, 7, 6, 5 };
        var registry = new BridgeRegistry().Register(new BridgeHandler(
            "native.blob",
            _ => BridgeBinary.Encode(payload)));
        var dispatcher = new BridgeDispatcher
        {
            Policy = new BridgePolicy(
                Enabled: true,
                Commands: new[] { new BridgeCommandPolicy("native.blob", Origins: new[] { "*" }) }),
            Registry = registry,
        };

        var response = dispatcher.Dispatch(
            """{"id":"42","command":"native.blob","payload":null}""",
            new BridgeSource("zero://inline"));

        Assert.Equal(
            """{"id":"42","ok":true,"result":{"$zn":"bytes","b64":"CQgHBgU="}}""",
            response);

        // The result value should decode back to the original bytes.
        using var doc = JsonDocument.Parse(response);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(BridgeBinary.TryDecode(result, out var decoded));
        Assert.Equal(payload, decoded);
    }

    [Fact]
    public void Dispatch_OversizeBinary_YieldsPayloadTooLarge()
    {
        var oversize = new byte[BridgeLimits.MaxResultBytes + 1];
        var registry = new BridgeRegistry().Register(new BridgeHandler(
            "native.blob",
            _ => BridgeBinary.Encode(oversize)));
        var dispatcher = new BridgeDispatcher
        {
            Policy = new BridgePolicy(
                Enabled: true,
                Commands: new[] { new BridgeCommandPolicy("native.blob", Origins: new[] { "*" }) }),
            Registry = registry,
        };

        var response = dispatcher.Dispatch(
            """{"id":"1","command":"native.blob","payload":null}""",
            new BridgeSource("zero://inline"));

        Assert.Contains("payload_too_large", response);
        Assert.Contains("\"ok\":false", response);
    }
}
