using System.Text.Json;

namespace ZeroNative.Update;

/// <summary>A downloadable artifact with an integrity checksum.</summary>
public sealed record UpdateAsset(string Url, string Sha256, long Size = 0);

/// <summary>A binary (bsdiff-style) patch from <see cref="From"/> to the manifest version.</summary>
public sealed record UpdatePatch(string From, string Url, string Sha256, long Size = 0);

/// <summary>
/// The parsed <c>latest.json</c> update manifest, mirroring the Deno Desktop
/// auto-update shape: a target version plus a full artifact and an optional
/// set of delta patches keyed by the version they upgrade from.
/// </summary>
public sealed record UpdateManifest(
    string Version,
    UpdateAsset Full,
    string Channel = "stable",
    string Notes = "",
    string PubDate = "",
    IReadOnlyList<UpdatePatch>? Patches = null)
{
    public IReadOnlyList<UpdatePatch> Patches { get; init; } = Patches ?? Array.Empty<UpdatePatch>();
}

/// <summary>Parses an update manifest JSON document (reflection-free, AOT-safe).</summary>
public static class UpdateManifestJson
{
    public static UpdateManifest? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var version = Str(root, "version");
            if (version.Length == 0) return null;

            if (!root.TryGetProperty("full", out var fullEl) || fullEl.ValueKind != JsonValueKind.Object)
                return null;
            var full = ParseAsset(fullEl);
            if (full is null) return null;

            var patches = new List<UpdatePatch>();
            if (root.TryGetProperty("patches", out var patchesEl) && patchesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in patchesEl.EnumerateArray())
                {
                    if (p.ValueKind != JsonValueKind.Object) continue;
                    var from = Str(p, "from");
                    var url = Str(p, "url");
                    var sha = Str(p, "sha256");
                    if (from.Length == 0 || url.Length == 0 || sha.Length == 0) continue;
                    patches.Add(new UpdatePatch(from, url, sha, Long(p, "size")));
                }
            }

            return new UpdateManifest(
                version,
                full,
                Channel: Str(root, "channel", "stable"),
                Notes: Str(root, "notes"),
                PubDate: Str(root, "pub_date"),
                Patches: patches);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static UpdateAsset? ParseAsset(JsonElement el)
    {
        var url = Str(el, "url");
        var sha = Str(el, "sha256");
        if (url.Length == 0 || sha.Length == 0) return null;
        return new UpdateAsset(url, sha, Long(el, "size"));
    }

    private static string Str(JsonElement el, string name, string fallback = "")
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback
            : fallback;

    private static long Long(JsonElement el, string name)
        => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)
            ? n
            : 0;
}

/// <summary>
/// Minimal semantic-version value used to decide whether a manifest is newer
/// than the running build. Supports <c>major.minor.patch[-prerelease]</c> with
/// standard precedence (a pre-release is lower than its release).
/// </summary>
public readonly struct UpdateVersion : IComparable<UpdateVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public string PreRelease { get; }

    private UpdateVersion(int major, int minor, int patch, string pre)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = pre;
    }

    public static bool TryParse(string? value, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var core = value.Trim();
        if (core.StartsWith('v') || core.StartsWith('V')) core = core[1..];

        // Strip build metadata (ignored for precedence).
        var plus = core.IndexOf('+');
        if (plus >= 0) core = core[..plus];

        var pre = "";
        var dash = core.IndexOf('-');
        if (dash >= 0)
        {
            pre = core[(dash + 1)..];
            core = core[..dash];
        }

        var parts = core.Split('.');
        if (parts.Length is 0 or > 3) return false;
        var nums = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out var n) || n < 0) return false;
            nums[i] = n;
        }

        version = new UpdateVersion(nums[0], nums[1], nums[2], pre);
        return true;
    }

    public int CompareTo(UpdateVersion other)
    {
        if (Major != other.Major) return Major.CompareTo(other.Major);
        if (Minor != other.Minor) return Minor.CompareTo(other.Minor);
        if (Patch != other.Patch) return Patch.CompareTo(other.Patch);

        // Release > pre-release; both pre-release compares lexically (good enough).
        var aPre = PreRelease.Length > 0;
        var bPre = other.PreRelease.Length > 0;
        if (aPre && !bPre) return -1;
        if (!aPre && bPre) return 1;
        return string.CompareOrdinal(PreRelease, other.PreRelease);
    }
}
