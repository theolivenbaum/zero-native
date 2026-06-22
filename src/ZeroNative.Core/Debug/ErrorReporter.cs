using System.Text;
using ZeroNative.Primitives;

namespace ZeroNative.Debug;

/// <summary>Transport that delivers a serialized panic report to an endpoint.</summary>
public interface IErrorReportTransport
{
    Task SendAsync(string url, string jsonPayload, CancellationToken ct = default);
}

/// <summary>Default HTTP transport: POSTs the report body as <c>application/json</c>.</summary>
public sealed class HttpErrorReportTransport : IErrorReportTransport
{
    private static readonly HttpClient s_client = new() { Timeout = TimeSpan.FromSeconds(10) };

    public async Task SendAsync(string url, string jsonPayload, CancellationToken ct = default)
    {
        using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
        using var response = await s_client.PostAsync(url, content, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// Posts uncaught-exception / panic reports to a configured endpoint, mirroring
/// the Deno Desktop <c>desktop.errorReporting.url</c> capability. The transport
/// is injectable so the serialization and send path are unit-testable.
/// </summary>
public sealed class ErrorReporter
{
    private readonly string _url;
    private readonly IErrorReportTransport _transport;

    public string AppId { get; init; } = "";
    public string AppVersion { get; init; } = "";

    public ErrorReporter(string url, IErrorReportTransport? transport = null)
    {
        _url = url ?? throw new ArgumentNullException(nameof(url));
        _transport = transport ?? new HttpErrorReportTransport();
    }

    /// <summary>Serializes a report to JSON (message, stack, app id/version, OS, timestamp).</summary>
    public string BuildPayload(string message, string? stackTrace)
    {
        var sb = new StringBuilder(256);
        sb.Append('{');
        sb.Append("\"message\":");
        JsonUtilities.AppendString(sb, message ?? "");
        sb.Append(",\"stack\":");
        JsonUtilities.AppendString(sb, stackTrace ?? "");
        sb.Append(",\"appId\":");
        JsonUtilities.AppendString(sb, AppId);
        sb.Append(",\"appVersion\":");
        JsonUtilities.AppendString(sb, AppVersion);
        sb.Append(",\"os\":");
        JsonUtilities.AppendString(sb, System.Runtime.InteropServices.RuntimeInformation.OSDescription);
        sb.Append(",\"arch\":");
        JsonUtilities.AppendString(sb, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString());
        sb.Append(",\"reportedAt\":");
        JsonUtilities.AppendString(sb, DateTimeOffset.UtcNow.ToString("O"));
        sb.Append('}');
        return sb.ToString();
    }

    public Task ReportAsync(string message, string? stackTrace, CancellationToken ct = default)
        => _transport.SendAsync(_url, BuildPayload(message, stackTrace), ct);

    /// <summary>Best-effort synchronous report for use inside a terminating panic handler.</summary>
    public void Report(string message, string? stackTrace)
    {
        try { ReportAsync(message, stackTrace).GetAwaiter().GetResult(); }
        catch { /* never throw from a panic path */ }
    }
}
