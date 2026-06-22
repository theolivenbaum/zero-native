using ZeroNative.Tooling;
using Xunit;

namespace ZeroNative.Tests;

public class DevServerPresetsTests : IDisposable
{
    private readonly string _root;

    public DevServerPresetsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ZeroNative.Tests.Presets." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string NewDir()
    {
        var dir = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Write(string dir, string name, string content) =>
        File.WriteAllText(Path.Combine(dir, name), content);

    // ---- For(...) -------------------------------------------------------

    [Theory]
    [InlineData(DevServerPreset.Vite, "http://127.0.0.1:5173/")]
    [InlineData(DevServerPreset.NextJs, "http://127.0.0.1:3000/")]
    [InlineData(DevServerPreset.Astro, "http://127.0.0.1:4321/")]
    [InlineData(DevServerPreset.SvelteKit, "http://127.0.0.1:5173/")]
    [InlineData(DevServerPreset.Nuxt, "http://127.0.0.1:3000/")]
    [InlineData(DevServerPreset.Remix, "http://127.0.0.1:3000/")]
    [InlineData(DevServerPreset.Angular, "http://127.0.0.1:4200/")]
    [InlineData(DevServerPreset.CreateReactApp, "http://127.0.0.1:3000/")]
    [InlineData(DevServerPreset.Fresh, "http://127.0.0.1:8000/")]
    public void For_BuildsDefaultUrl(DevServerPreset preset, string expectedUrl)
    {
        var opts = DevServerPresets.For(preset);
        Assert.Equal(expectedUrl, opts.Url);
        Assert.Equal("/", opts.ReadyPath);
        Assert.NotNull(opts.Command);
        Assert.NotEmpty(opts.Command!);
    }

    [Fact]
    public void For_Vite_UsesNpmRunDev()
    {
        var opts = DevServerPresets.For(DevServerPreset.Vite);
        Assert.Equal(new[] { "npm", "run", "dev" }, opts.Command);
    }

    [Fact]
    public void For_Astro_UsesNpxAstroDev()
    {
        var opts = DevServerPresets.For(DevServerPreset.Astro);
        Assert.Equal(new[] { "npx", "astro", "dev" }, opts.Command);
    }

    [Fact]
    public void For_Angular_UsesNgServe()
    {
        var opts = DevServerPresets.For(DevServerPreset.Angular);
        Assert.Equal(new[] { "npx", "ng", "serve" }, opts.Command);
    }

    [Fact]
    public void For_Fresh_UsesDenoTaskStart()
    {
        var opts = DevServerPresets.For(DevServerPreset.Fresh);
        Assert.Equal(new[] { "deno", "task", "start" }, opts.Command);
    }

    [Fact]
    public void For_HonorsPortAndHostOverrides()
    {
        var opts = DevServerPresets.For(DevServerPreset.Vite, host: "0.0.0.0", port: 4000);
        Assert.Equal("http://0.0.0.0:4000/", opts.Url);
    }

    [Fact]
    public void For_HonorsWorkingDirectory()
    {
        var opts = DevServerPresets.For(DevServerPreset.NextJs, workingDirectory: "/some/where");
        Assert.Equal("/some/where", opts.WorkingDirectory);
    }

    [Fact]
    public void For_RejectsInvalidPort()
    {
        Assert.Throws<DevServerException>(() => DevServerPresets.For(DevServerPreset.Vite, port: 0));
        Assert.Throws<DevServerException>(() => DevServerPresets.For(DevServerPreset.Vite, port: 70000));
    }

    // ---- Detect(...) ----------------------------------------------------

    [Fact]
    public void Detect_Vite_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "devDependencies": { "vite": "^5.0.0" } }""");
        Assert.Equal(DevServerPreset.Vite, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Vite_FromConfigFile()
    {
        var dir = NewDir();
        Write(dir, "vite.config.ts", "export default {}");
        Assert.Equal(DevServerPreset.Vite, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_NextJs_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "next": "14.0.0", "react": "18" } }""");
        Assert.Equal(DevServerPreset.NextJs, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_NextJs_FromConfigFile()
    {
        var dir = NewDir();
        Write(dir, "next.config.js", "module.exports = {}");
        Assert.Equal(DevServerPreset.NextJs, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Astro_FromConfigFile()
    {
        var dir = NewDir();
        Write(dir, "astro.config.mjs", "export default {}");
        Assert.Equal(DevServerPreset.Astro, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Astro_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "astro": "^4.0.0" } }""");
        Assert.Equal(DevServerPreset.Astro, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_SvelteKit_FromConfigFile()
    {
        var dir = NewDir();
        Write(dir, "svelte.config.js", "export default {}");
        Assert.Equal(DevServerPreset.SvelteKit, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_SvelteKit_PrefersOverViteDependency()
    {
        // SvelteKit projects also depend on Vite — must resolve to SvelteKit.
        var dir = NewDir();
        Write(dir, "package.json",
            """{ "devDependencies": { "@sveltejs/kit": "^2.0.0", "vite": "^5.0.0" } }""");
        Assert.Equal(DevServerPreset.SvelteKit, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Nuxt_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "devDependencies": { "nuxt": "^3.0.0" } }""");
        Assert.Equal(DevServerPreset.Nuxt, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Fresh_FromDenoAndConfig()
    {
        var dir = NewDir();
        Write(dir, "deno.json", """{ "tasks": { "start": "deno run -A dev.ts" } }""");
        Write(dir, "fresh.config.ts", "export default {}");
        Assert.Equal(DevServerPreset.Fresh, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Fresh_FromFreshGen()
    {
        var dir = NewDir();
        Write(dir, "deno.jsonc", "{}");
        Write(dir, "fresh.gen.ts", "export default {}");
        Assert.Equal(DevServerPreset.Fresh, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_Angular_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "@angular/core": "^17.0.0" } }""");
        Assert.Equal(DevServerPreset.Angular, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_CreateReactApp_FromDependency()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "react-scripts": "5.0.1" } }""");
        Assert.Equal(DevServerPreset.CreateReactApp, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_FromScriptText_WhenNoDependencyOrConfig()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "scripts": { "dev": "vite --port 3001" } }""");
        Assert.Equal(DevServerPreset.Vite, DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_ReturnsNull_ForUnrelatedDir()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "lodash": "^4.0.0" } }""");
        Write(dir, "README.md", "hello");
        Assert.Null(DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_ReturnsNull_ForEmptyDir()
    {
        var dir = NewDir();
        Assert.Null(DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_ReturnsNull_ForMissingDir()
    {
        Assert.Null(DevServerPresets.Detect(Path.Combine(_root, "does-not-exist")));
    }

    [Fact]
    public void Detect_MalformedPackageJson_DoesNotThrow()
    {
        var dir = NewDir();
        Write(dir, "package.json", "{ this is not valid json ");
        // Should not throw and should fall through to null (no config files).
        Assert.Null(DevServerPresets.Detect(dir));
    }

    [Fact]
    public void Detect_MalformedPackageJson_StillUsesConfigSignal()
    {
        var dir = NewDir();
        Write(dir, "package.json", "}{ broken");
        Write(dir, "astro.config.mjs", "export default {}");
        // Config-file detection happens before package.json parsing.
        Assert.Equal(DevServerPreset.Astro, DevServerPresets.Detect(dir));
    }

    // ---- OptionsFor / StartFor -----------------------------------------

    [Fact]
    public void OptionsFor_DetectsAndFillsWorkingDirectory()
    {
        var dir = NewDir();
        Write(dir, "package.json", """{ "dependencies": { "next": "14" } }""");
        var opts = DevServerPresets.OptionsFor(dir);
        Assert.NotNull(opts);
        Assert.Equal("http://127.0.0.1:3000/", opts!.Url);
        Assert.Equal(dir, opts.WorkingDirectory);
    }

    [Fact]
    public void OptionsFor_HonorsPortOverride()
    {
        var dir = NewDir();
        Write(dir, "vite.config.js", "export default {}");
        var opts = DevServerPresets.OptionsFor(dir, port: 6000);
        Assert.NotNull(opts);
        Assert.Equal("http://127.0.0.1:6000/", opts!.Url);
    }

    [Fact]
    public void OptionsFor_ReturnsNull_WhenUndetected()
    {
        var dir = NewDir();
        Assert.Null(DevServerPresets.OptionsFor(dir));
    }

    [Fact]
    public void StartFor_Throws_WhenUndetected()
    {
        var dir = NewDir();
        var ex = Assert.Throws<DevServerException>(() => DevServerPresets.StartFor(dir));
        Assert.Contains("No known frontend framework", ex.Message);
    }
}
