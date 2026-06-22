using System.Text;
using Xunit;
using ZeroNative.Update;

namespace ZeroNative.Tests;

public class UpdateCheckerTests
{
    private sealed class FakeTransport : IUpdateTransport
    {
        public string Manifest = "";
        public readonly Dictionary<string, byte[]> Files = new();
        public readonly List<string> Downloaded = new();

        public Task<string> FetchManifestAsync(string manifestUrl, CancellationToken ct = default)
            => Task.FromResult(Manifest);

        public Task<byte[]> DownloadAsync(string url, CancellationToken ct = default)
        {
            Downloaded.Add(url);
            return Files.TryGetValue(url, out var bytes)
                ? Task.FromResult(bytes)
                : Task.FromException<byte[]>(new HttpRequestException("404 " + url));
        }
    }

    private sealed class FakeInstaller : IUpdateInstaller
    {
        public byte[] Current = Array.Empty<byte>();
        public byte[]? PatchResult;
        public bool FailStaging;
        public byte[]? Staged;
        public bool RolledBack;

        public Task<byte[]> ReadCurrentAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public byte[] ApplyPatch(byte[] current, byte[] patch)
            => PatchResult ?? throw new NotSupportedException("no patch support");

        public Task StageAsync(byte[] newBinary, CancellationToken ct = default)
        {
            if (FailStaging) return Task.FromException(new IOException("disk full"));
            Staged = newBinary;
            return Task.CompletedTask;
        }

        public Task RollbackAsync(CancellationToken ct = default)
        {
            RolledBack = true;
            return Task.CompletedTask;
        }
    }

    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);

    private static string Manifest(string version, byte[] full, (string from, byte[] patch)[]? patches = null)
    {
        var sb = new StringBuilder();
        sb.Append($$"""{"version":"{{version}}","channel":"stable","full":{"url":"https://cdn/full","sha256":"{{UpdateChecker.Sha256Hex(full)}}","size":{{full.Length}}}""");
        if (patches is { Length: > 0 })
        {
            sb.Append(",\"patches\":[");
            for (var i = 0; i < patches.Length; i++)
            {
                if (i > 0) sb.Append(',');
                var (from, patch) = patches[i];
                sb.Append($$"""{"from":"{{from}}","url":"https://cdn/patch-{{from}}","sha256":"{{UpdateChecker.Sha256Hex(patch)}}"}""");
            }
            sb.Append(']');
        }
        sb.Append('}');
        return sb.ToString();
    }

    [Fact]
    public async Task Check_ReportsUpToDate_WhenNotNewer()
    {
        var full = Bytes("v1.0.0-binary");
        var transport = new FakeTransport { Manifest = Manifest("1.0.0", full) };
        var checker = new UpdateChecker(transport, new FakeInstaller());

        var result = await checker.CheckAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.UpToDate, result.Status);
    }

    [Fact]
    public async Task Check_ReportsAvailable_WhenNewer()
    {
        var full = Bytes("v2-binary");
        var transport = new FakeTransport { Manifest = Manifest("2.0.0", full) };
        var checker = new UpdateChecker(transport, new FakeInstaller());

        var result = await checker.CheckAsync("https://cdn/latest.json", "1.9.0");

        Assert.Equal(UpdateStatus.Available, result.Status);
        Assert.Equal("2.0.0", result.Manifest!.Version);
    }

    [Fact]
    public async Task Apply_UsesFullDownload_WhenNoPatch()
    {
        var full = Bytes("brand-new-binary");
        var transport = new FakeTransport { Manifest = Manifest("2.0.0", full) };
        transport.Files["https://cdn/full"] = full;
        var installer = new FakeInstaller();
        var checker = new UpdateChecker(transport, installer);

        var result = await checker.CheckAndApplyAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Applied, result.Status);
        Assert.False(result.AppliedViaPatch);
        Assert.Equal(full, installer.Staged);
    }

    [Fact]
    public async Task Apply_PrefersVerifiedPatch_OverFullDownload()
    {
        var full = Bytes("the-new-binary-contents");
        var patch = Bytes("delta-bytes");
        var transport = new FakeTransport
        {
            Manifest = Manifest("2.0.0", full, new[] { ("1.0.0", patch) }),
        };
        transport.Files["https://cdn/patch-1.0.0"] = patch;
        transport.Files["https://cdn/full"] = full;
        // Patch application reconstructs the full binary (sha must match manifest.full).
        var installer = new FakeInstaller { Current = Bytes("old"), PatchResult = full };
        var checker = new UpdateChecker(transport, installer);

        var result = await checker.CheckAndApplyAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Applied, result.Status);
        Assert.True(result.AppliedViaPatch);
        Assert.Equal(full, installer.Staged);
        Assert.DoesNotContain("https://cdn/full", transport.Downloaded); // never fetched the full artifact
    }

    [Fact]
    public async Task Apply_FallsBackToFull_WhenPatchChecksumMismatches()
    {
        var full = Bytes("good-full-binary");
        var patch = Bytes("delta-bytes");
        var manifest = Manifest("2.0.0", full, new[] { ("1.0.0", patch) });
        var transport = new FakeTransport { Manifest = manifest };
        // Serve a corrupted patch (different bytes than the manifest's declared sha).
        transport.Files["https://cdn/patch-1.0.0"] = Bytes("corrupted-delta");
        transport.Files["https://cdn/full"] = full;
        var installer = new FakeInstaller { Current = Bytes("old"), PatchResult = full };
        var checker = new UpdateChecker(transport, installer);

        var result = await checker.CheckAndApplyAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Applied, result.Status);
        Assert.False(result.AppliedViaPatch);
        Assert.Contains("https://cdn/full", transport.Downloaded);
        Assert.Equal(full, installer.Staged);
    }

    [Fact]
    public async Task Apply_Fails_WhenFullChecksumMismatches()
    {
        var full = Bytes("expected-binary");
        var transport = new FakeTransport { Manifest = Manifest("2.0.0", full) };
        transport.Files["https://cdn/full"] = Bytes("WRONG-binary"); // checksum won't match
        var installer = new FakeInstaller();
        var checker = new UpdateChecker(transport, installer);

        var result = await checker.CheckAndApplyAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Failed, result.Status);
        Assert.Null(installer.Staged);
        Assert.Contains("checksum", result.Detail);
    }

    [Fact]
    public async Task Apply_RollsBack_WhenStagingFails()
    {
        var full = Bytes("new-binary");
        var transport = new FakeTransport { Manifest = Manifest("2.0.0", full) };
        transport.Files["https://cdn/full"] = full;
        var installer = new FakeInstaller { FailStaging = true };
        var checker = new UpdateChecker(transport, installer);

        var result = await checker.CheckAndApplyAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Failed, result.Status);
        Assert.True(installer.RolledBack);
    }

    [Fact]
    public async Task Check_Fails_OnInvalidManifest()
    {
        var transport = new FakeTransport { Manifest = "{ not json" };
        var checker = new UpdateChecker(transport, new FakeInstaller());

        var result = await checker.CheckAsync("https://cdn/latest.json", "1.0.0");

        Assert.Equal(UpdateStatus.Failed, result.Status);
    }

    [Theory]
    [InlineData("1.0.0", "1.0.1", true)]
    [InlineData("1.0.0", "1.1.0", true)]
    [InlineData("1.0.0", "2.0.0", true)]
    [InlineData("2.0.0", "1.9.9", false)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0-beta", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.0-beta", false)]
    public void Version_Precedence(string current, string candidate, bool candidateIsNewer)
    {
        Assert.True(UpdateVersion.TryParse(current, out var a));
        Assert.True(UpdateVersion.TryParse(candidate, out var b));
        Assert.Equal(candidateIsNewer, b.CompareTo(a) > 0);
    }
}
