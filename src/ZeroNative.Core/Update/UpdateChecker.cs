using System.Security.Cryptography;

namespace ZeroNative.Update;

/// <summary>Fetches the update manifest and downloads artifacts.</summary>
public interface IUpdateTransport
{
    Task<string> FetchManifestAsync(string manifestUrl, CancellationToken ct = default);
    Task<byte[]> DownloadAsync(string url, CancellationToken ct = default);
}

/// <summary>
/// Applies a verified new binary to the install. Implementations stage the
/// payload and arrange a swap (typically on next launch); <see cref="ApplyPatch"/>
/// turns a delta patch + the current binary into the new binary.
/// </summary>
public interface IUpdateInstaller
{
    /// <summary>Reads the currently installed binary bytes (patch base + verification).</summary>
    Task<byte[]> ReadCurrentAsync(CancellationToken ct = default);

    /// <summary>
    /// Applies a binary (bsdiff) patch to <paramref name="current"/>, producing
    /// the new binary. Throw <see cref="NotSupportedException"/> when delta
    /// patching is unavailable so the checker falls back to a full download.
    /// </summary>
    byte[] ApplyPatch(byte[] current, byte[] patch);

    /// <summary>Stages the verified new binary for installation.</summary>
    Task StageAsync(byte[] newBinary, CancellationToken ct = default);

    /// <summary>Reverts a previously staged update.</summary>
    Task RollbackAsync(CancellationToken ct = default);
}

public enum UpdateStatus
{
    UpToDate,
    Available,
    Applied,
    Failed,
}

public sealed record UpdateCheckResult(
    UpdateStatus Status,
    UpdateManifest? Manifest = null,
    string? Detail = null,
    bool AppliedViaPatch = false);

/// <summary>
/// Orchestrates the Deno-Desktop-style self-update flow: fetch the manifest,
/// compare versions, prefer a checksum-verified delta patch, fall back to a
/// full download on any mismatch, and roll back if staging fails. All I/O is
/// delegated to <see cref="IUpdateTransport"/> / <see cref="IUpdateInstaller"/>
/// so the orchestration is fully unit-testable.
/// </summary>
public sealed class UpdateChecker
{
    private readonly IUpdateTransport _transport;
    private readonly IUpdateInstaller _installer;

    public UpdateChecker(IUpdateTransport transport, IUpdateInstaller installer)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
    }

    /// <summary>Fetches the manifest and reports whether a newer version is available.</summary>
    public async Task<UpdateCheckResult> CheckAsync(string manifestUrl, string currentVersion, CancellationToken ct = default)
    {
        UpdateManifest? manifest;
        try
        {
            var text = await _transport.FetchManifestAsync(manifestUrl, ct).ConfigureAwait(false);
            manifest = UpdateManifestJson.Parse(text);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateStatus.Failed, null, "Manifest fetch failed: " + ex.Message);
        }

        if (manifest is null)
            return new UpdateCheckResult(UpdateStatus.Failed, null, "Invalid update manifest");

        if (!UpdateVersion.TryParse(currentVersion, out var cur) ||
            !UpdateVersion.TryParse(manifest.Version, out var next))
            return new UpdateCheckResult(UpdateStatus.Failed, manifest, "Unparseable version");

        return next.CompareTo(cur) > 0
            ? new UpdateCheckResult(UpdateStatus.Available, manifest)
            : new UpdateCheckResult(UpdateStatus.UpToDate, manifest);
    }

    /// <summary>Checks for an update and applies it when one is available.</summary>
    public async Task<UpdateCheckResult> CheckAndApplyAsync(string manifestUrl, string currentVersion, CancellationToken ct = default)
    {
        var check = await CheckAsync(manifestUrl, currentVersion, ct).ConfigureAwait(false);
        if (check.Status != UpdateStatus.Available || check.Manifest is null) return check;
        return await ApplyAsync(check.Manifest, currentVersion, ct).ConfigureAwait(false);
    }

    /// <summary>Downloads, verifies, and stages the update described by <paramref name="manifest"/>.</summary>
    public async Task<UpdateCheckResult> ApplyAsync(UpdateManifest manifest, string currentVersion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var (newBinary, viaPatch) = await TryPatchAsync(manifest, currentVersion, ct).ConfigureAwait(false);

        if (newBinary is null)
        {
            try
            {
                var full = await _transport.DownloadAsync(manifest.Full.Url, ct).ConfigureAwait(false);
                if (!ChecksumMatches(full, manifest.Full.Sha256))
                    return new UpdateCheckResult(UpdateStatus.Failed, manifest, "Full download checksum mismatch");
                newBinary = full;
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult(UpdateStatus.Failed, manifest, "Download failed: " + ex.Message);
            }
        }

        try
        {
            await _installer.StageAsync(newBinary, ct).ConfigureAwait(false);
            return new UpdateCheckResult(UpdateStatus.Applied, manifest, AppliedViaPatch: viaPatch);
        }
        catch (Exception ex)
        {
            try { await _installer.RollbackAsync(ct).ConfigureAwait(false); }
            catch { /* rollback is best-effort */ }
            return new UpdateCheckResult(UpdateStatus.Failed, manifest, "Install failed: " + ex.Message);
        }
    }

    private async Task<(byte[]? Binary, bool ViaPatch)> TryPatchAsync(UpdateManifest manifest, string currentVersion, CancellationToken ct)
    {
        var patch = manifest.Patches.FirstOrDefault(p =>
            string.Equals(p.From, currentVersion, StringComparison.OrdinalIgnoreCase));
        if (patch is null) return (null, false);

        try
        {
            var patchBytes = await _transport.DownloadAsync(patch.Url, ct).ConfigureAwait(false);
            if (!ChecksumMatches(patchBytes, patch.Sha256)) return (null, false);

            var current = await _installer.ReadCurrentAsync(ct).ConfigureAwait(false);
            var candidate = _installer.ApplyPatch(current, patchBytes);

            // The patched binary must match the published full-artifact checksum.
            if (!ChecksumMatches(candidate, manifest.Full.Sha256)) return (null, false);
            return (candidate, true);
        }
        catch
        {
            // Any patch failure transparently falls back to a full download.
            return (null, false);
        }
    }

    private static bool ChecksumMatches(byte[] data, string expectedHex)
        => Sha256Hex(data).Equals(expectedHex.Replace("sha256:", "", StringComparison.OrdinalIgnoreCase), StringComparison.OrdinalIgnoreCase);

    /// <summary>Lowercase hex SHA-256 of <paramref name="data"/>.</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return Convert.ToHexStringLower(hash);
    }
}
