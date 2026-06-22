using System.Text.Json;

namespace ZeroNative.Tooling;

/// <summary>
/// Named frontend dev-server presets. Mirrors the way Deno auto-detects common
/// frameworks (Next.js, Vite, Astro, SvelteKit, Fresh, …) and runs their dev
/// servers. Each preset carries the conventional dev command, default port, and
/// ready path so a host can spin up hot-reload during development with a single
/// call. See <see cref="DevServerPresets"/> for construction and detection.
/// </summary>
public enum DevServerPreset
{
    /// <summary>Vite (<c>npm run dev</c>), default port 5173.</summary>
    Vite,

    /// <summary>Next.js (<c>npm run dev</c> → <c>next dev</c>), default port 3000.</summary>
    NextJs,

    /// <summary>Astro (<c>npx astro dev</c>), default port 4321.</summary>
    Astro,

    /// <summary>SvelteKit (Vite-backed <c>npm run dev</c>), default port 5173.</summary>
    SvelteKit,

    /// <summary>Nuxt (<c>npx nuxt dev</c>), default port 3000.</summary>
    Nuxt,

    /// <summary>Remix (<c>npm run dev</c>), default port 3000.</summary>
    Remix,

    /// <summary>Angular (<c>npx ng serve</c>), default port 4200.</summary>
    Angular,

    /// <summary>Create React App (<c>npm start</c> → react-scripts), default port 3000.</summary>
    CreateReactApp,

    /// <summary>Deno Fresh (<c>deno task start</c>), default port 8000.</summary>
    Fresh,
}

/// <summary>
/// Static description of a framework dev preset: the spawn command, the default
/// port the framework listens on, and the path that signals readiness.
/// </summary>
public sealed record DevServerPresetInfo(
    DevServerPreset Preset,
    IReadOnlyList<string> Command,
    int DefaultPort,
    string ReadyPath = "/");

/// <summary>
/// Factory + auto-detection for <see cref="DevServerOptions"/> keyed by a known
/// framework <see cref="DevServerPreset"/>. Detection is pure/managed and
/// AOT-friendly — package.json is parsed with <see cref="JsonDocument"/> rather
/// than reflection-based deserialization.
/// </summary>
public static class DevServerPresets
{
    private const string DefaultHost = "127.0.0.1";

    private static readonly IReadOnlyDictionary<DevServerPreset, DevServerPresetInfo> Catalog =
        new Dictionary<DevServerPreset, DevServerPresetInfo>
        {
            [DevServerPreset.Vite] =
                new(DevServerPreset.Vite, new[] { "npm", "run", "dev" }, 5173),
            [DevServerPreset.NextJs] =
                new(DevServerPreset.NextJs, new[] { "npm", "run", "dev" }, 3000),
            [DevServerPreset.Astro] =
                new(DevServerPreset.Astro, new[] { "npx", "astro", "dev" }, 4321),
            [DevServerPreset.SvelteKit] =
                new(DevServerPreset.SvelteKit, new[] { "npm", "run", "dev" }, 5173),
            [DevServerPreset.Nuxt] =
                new(DevServerPreset.Nuxt, new[] { "npx", "nuxt", "dev" }, 3000),
            [DevServerPreset.Remix] =
                new(DevServerPreset.Remix, new[] { "npm", "run", "dev" }, 3000),
            [DevServerPreset.Angular] =
                new(DevServerPreset.Angular, new[] { "npx", "ng", "serve" }, 4200),
            [DevServerPreset.CreateReactApp] =
                new(DevServerPreset.CreateReactApp, new[] { "npm", "start" }, 3000),
            [DevServerPreset.Fresh] =
                new(DevServerPreset.Fresh, new[] { "deno", "task", "start" }, 8000),
        };

    /// <summary>
    /// Returns the static command/port/ready-path description for a preset.
    /// </summary>
    public static DevServerPresetInfo Info(DevServerPreset preset)
    {
        if (Catalog.TryGetValue(preset, out var info)) return info;
        throw new DevServerException($"Unknown dev-server preset: {preset}");
    }

    /// <summary>
    /// Builds a ready-to-use <see cref="DevServerOptions"/> for the given preset.
    /// Host defaults to <c>127.0.0.1</c> and the port to the framework default;
    /// both can be overridden. The <paramref name="workingDirectory"/> is where
    /// the dev command will be spawned (usually the project root).
    /// </summary>
    public static DevServerOptions For(
        DevServerPreset preset,
        string? host = null,
        int? port = null,
        string? workingDirectory = null)
    {
        var info = Info(preset);
        var resolvedHost = string.IsNullOrEmpty(host) ? DefaultHost : host;
        var resolvedPort = port ?? info.DefaultPort;
        if (resolvedPort <= 0 || resolvedPort > 65535)
            throw new DevServerException($"Invalid port: {resolvedPort}");

        return new DevServerOptions
        {
            Url = $"http://{resolvedHost}:{resolvedPort}/",
            Command = info.Command,
            ReadyPath = info.ReadyPath,
            WorkingDirectory = workingDirectory,
        };
    }

    /// <summary>
    /// Inspects <paramref name="projectDir"/> and returns the best-guess preset,
    /// or <c>null</c> if no known framework is recognised. Heuristics combine
    /// <c>package.json</c> dependency/script analysis with framework config-file
    /// presence. Tolerates a missing or malformed package.json (never throws on
    /// bad JSON).
    /// </summary>
    public static DevServerPreset? Detect(string projectDir)
    {
        if (string.IsNullOrEmpty(projectDir) || !Directory.Exists(projectDir))
            return null;

        // 1) Config-file signals that are framework-unique are the strongest.
        if (HasConfig(projectDir, "astro.config")) return DevServerPreset.Astro;
        if (HasConfig(projectDir, "nuxt.config")) return DevServerPreset.Nuxt;
        if (HasConfig(projectDir, "svelte.config")) return DevServerPreset.SvelteKit;
        if (HasConfig(projectDir, "next.config")) return DevServerPreset.NextJs;

        // Deno Fresh: deno.json(c) plus a fresh.config / fresh.gen file.
        var hasDeno = File.Exists(Path.Combine(projectDir, "deno.json"))
            || File.Exists(Path.Combine(projectDir, "deno.jsonc"));
        if (hasDeno && (HasConfig(projectDir, "fresh.config")
            || File.Exists(Path.Combine(projectDir, "fresh.gen.ts"))))
        {
            return DevServerPreset.Fresh;
        }

        // 2) package.json dependency / script analysis.
        var pkg = ReadPackageJson(projectDir);
        if (pkg is { } p)
        {
            // Ordered most-specific → least-specific so e.g. SvelteKit (which
            // also depends on Vite) resolves to SvelteKit, and CRA (which uses a
            // React-only stack) is preferred over a bare Vite guess.
            if (p.HasDependency("@sveltejs/kit")) return DevServerPreset.SvelteKit;
            if (p.HasDependency("next")) return DevServerPreset.NextJs;
            if (p.HasDependency("nuxt") || p.HasDependency("nuxt3")) return DevServerPreset.Nuxt;
            if (p.HasDependency("astro")) return DevServerPreset.Astro;
            if (p.HasDependency("@remix-run/dev") || p.HasDependency("@remix-run/react"))
                return DevServerPreset.Remix;
            if (p.HasDependency("@angular/core")) return DevServerPreset.Angular;
            if (p.HasDependency("react-scripts")) return DevServerPreset.CreateReactApp;
            if (p.HasDependency("vite")) return DevServerPreset.Vite;

            // Fall back to inspecting the dev/start script text for tool names.
            if (ScriptMentions(p, "astro")) return DevServerPreset.Astro;
            if (ScriptMentions(p, "next")) return DevServerPreset.NextJs;
            if (ScriptMentions(p, "nuxt")) return DevServerPreset.Nuxt;
            if (ScriptMentions(p, "ng serve")) return DevServerPreset.Angular;
            if (ScriptMentions(p, "react-scripts")) return DevServerPreset.CreateReactApp;
            if (ScriptMentions(p, "vite")) return DevServerPreset.Vite;
        }

        // 3) Last-resort config-file signal for Vite (least specific).
        if (HasConfig(projectDir, "vite.config")) return DevServerPreset.Vite;

        return null;
    }

    /// <summary>
    /// Detects the framework in <paramref name="projectDir"/> and returns its
    /// <see cref="DevServerOptions"/> (working directory defaulted to the project
    /// dir), or <c>null</c> when no framework is recognised.
    /// </summary>
    public static DevServerOptions? OptionsFor(
        string projectDir,
        string? host = null,
        int? port = null)
    {
        var preset = Detect(projectDir);
        if (preset is null) return null;
        return For(preset.Value, host, port, projectDir);
    }

    /// <summary>
    /// Convenience composition: detect the framework in <paramref name="projectDir"/>,
    /// build its options, and start the dev server. Throws
    /// <see cref="DevServerException"/> when no framework can be detected.
    /// </summary>
    public static DevServerHandle StartFor(
        string projectDir,
        string? host = null,
        int? port = null,
        TextWriter? log = null)
    {
        var options = OptionsFor(projectDir, host, port)
            ?? throw new DevServerException($"No known frontend framework detected in '{projectDir}'");
        if (log is not null) options = options with { Log = log };
        return DevServer.Start(options);
    }

    private static bool HasConfig(string dir, string baseName)
    {
        foreach (var ext in new[] { ".js", ".mjs", ".cjs", ".ts", ".mts", ".cts" })
        {
            if (File.Exists(Path.Combine(dir, baseName + ext))) return true;
        }
        return false;
    }

    private static bool ScriptMentions(PackageInfo pkg, string token) =>
        pkg.DevScript.Contains(token, StringComparison.OrdinalIgnoreCase)
        || pkg.StartScript.Contains(token, StringComparison.OrdinalIgnoreCase);

    private static PackageInfo? ReadPackageJson(string dir)
    {
        var path = Path.Combine(dir, "package.json");
        if (!File.Exists(path)) return null;

        string text;
        try { text = File.ReadAllText(path); }
        catch { return null; }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new PackageInfo();

            var deps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectKeys(root, "dependencies", deps);
            CollectKeys(root, "devDependencies", deps);
            CollectKeys(root, "peerDependencies", deps);
            CollectKeys(root, "optionalDependencies", deps);

            var devScript = ReadScript(root, "dev");
            var startScript = ReadScript(root, "start");

            return new PackageInfo
            {
                Dependencies = deps,
                DevScript = devScript,
                StartScript = startScript,
            };
        }
        catch (JsonException)
        {
            // Malformed package.json — treat as "no signal" rather than throwing.
            return new PackageInfo();
        }
    }

    private static void CollectKeys(JsonElement root, string section, HashSet<string> sink)
    {
        if (!root.TryGetProperty(section, out var node) || node.ValueKind != JsonValueKind.Object)
            return;
        foreach (var prop in node.EnumerateObject())
            sink.Add(prop.Name);
    }

    private static string ReadScript(JsonElement root, string name)
    {
        if (!root.TryGetProperty("scripts", out var scripts) || scripts.ValueKind != JsonValueKind.Object)
            return string.Empty;
        if (scripts.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            return value.GetString() ?? string.Empty;
        return string.Empty;
    }

    private sealed record PackageInfo
    {
        public HashSet<string> Dependencies { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public string DevScript { get; init; } = string.Empty;
        public string StartScript { get; init; } = string.Empty;

        public bool HasDependency(string name) => Dependencies.Contains(name);
    }
}
