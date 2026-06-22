using Xunit;
using ZeroNative.Debug;

namespace ZeroNative.Tests;

public class ErrorReporterTests
{
    private sealed class CapturingTransport : IErrorReportTransport
    {
        public string? Url;
        public string? Payload;
        public Task SendAsync(string url, string jsonPayload, CancellationToken ct = default)
        {
            Url = url;
            Payload = jsonPayload;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Report_PostsToConfiguredUrl_WithSerializedFields()
    {
        var transport = new CapturingTransport();
        var reporter = new ErrorReporter("https://errors.example/report", transport)
        {
            AppId = "dev.zero_native.demo",
            AppVersion = "1.4.2",
        };

        await reporter.ReportAsync("Boom \"quoted\"", "at Foo()\nat Bar()");

        Assert.Equal("https://errors.example/report", transport.Url);
        Assert.NotNull(transport.Payload);
        Assert.Contains("\"appId\":\"dev.zero_native.demo\"", transport.Payload);
        Assert.Contains("\"appVersion\":\"1.4.2\"", transport.Payload);
        Assert.Contains("Boom \\\"quoted\\\"", transport.Payload); // message is JSON-escaped
        Assert.Contains("\"os\":", transport.Payload);
    }

    [Fact]
    public void BuildPayload_IsValidJson()
    {
        var reporter = new ErrorReporter("https://x/y", new CapturingTransport());
        var payload = reporter.BuildPayload("msg", "stack");
        using var doc = System.Text.Json.JsonDocument.Parse(payload); // throws if malformed
        Assert.Equal("msg", doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public void SyncReport_SwallowsTransportFailures()
    {
        var reporter = new ErrorReporter("https://x/y", new ThrowingTransport());
        // Must not throw, even though the transport faults.
        reporter.Report("message", "stack");
    }

    private sealed class ThrowingTransport : IErrorReportTransport
    {
        public Task SendAsync(string url, string jsonPayload, CancellationToken ct = default)
            => throw new HttpRequestException("network down");
    }
}
