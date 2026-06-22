# Auto-update and error reporting

ZeroNative ships an in-process self-update path that mirrors Deno Desktop's
`Deno.autoUpdate()` model: a `latest.json` manifest, a checksum-verified delta
patch with full-download fallback, and rollback on failure. For full installer
generation (MSI/DMG/Setup.exe) see the [Velopack guide](/guides/velopack); this
page covers the built-in `ZeroNative.Core/Update` orchestration that updates the
running binary directly.

## The manifest

The update server publishes a single `latest.json` describing the newest build:

```json
{
  "version": "1.4.0",
  "channel": "stable",
  "notes": "Bug fixes and a faster startup path.",
  "pub_date": "2026-06-01T00:00:00Z",
  "full": {
    "url": "https://downloads.example.com/app-1.4.0",
    "sha256": "9f2c…",
    "size": 18234880
  },
  "patches": [
    { "from": "1.3.0", "url": "https://downloads.example.com/1.3.0-1.4.0.patch", "sha256": "ab12…" }
  ]
}
```

`patches[].from` keys a binary (bsdiff-style) delta against the version it
upgrades from. Patches are optional — omit them to always full-download.

## Checking and applying

```csharp
using ZeroNative.Update;

var checker = new UpdateChecker(transport, installer);

var result = await checker.CheckAndApplyAsync(
    "https://downloads.example.com/latest.json",
    currentVersion: "1.3.0");

switch (result.Status)
{
    case UpdateStatus.UpToDate: break;
    case UpdateStatus.Applied:
        // result.AppliedViaPatch tells you whether a delta or a full download was used.
        PromptRestart(result.Manifest!.Version);
        break;
    case UpdateStatus.Failed:
        Log(result.Detail);
        break;
}
```

The checker:

1. Fetches and parses the manifest, comparing its version against the running
   build (semantic-version precedence; a pre-release is lower than its release).
2. If a patch matches the current version, downloads it, verifies its SHA-256,
   applies it to the current binary, and verifies the **result** matches the
   published full-artifact checksum.
3. On any patch-path mismatch or error it transparently falls back to a full
   download (also SHA-256 verified).
4. Stages the verified binary; if staging throws, it rolls back and reports
   `Failed`.

## Pluggable I/O

All network and disk work is delegated so the orchestration stays portable and
testable:

- `IUpdateTransport` — `FetchManifestAsync` / `DownloadAsync`.
- `IUpdateInstaller` — `ReadCurrentAsync`, `ApplyPatch(current, patch)`,
  `StageAsync(newBinary)`, `RollbackAsync()`. Supply a `bsdiff` implementation
  in `ApplyPatch`, or throw `NotSupportedException` to force the full-download
  path.

## Remote error reporting

`ErrorReporter` POSTs uncaught-exception / panic reports to an endpoint
(Deno's `errorReporting.url`). Wire it into the panic pipeline once at startup:

```csharp
using ZeroNative.Debug;

PanicCapture.Install("MyApp");
PanicCapture.ConfigureReporter(new ErrorReporter("https://errors.example.com/report")
{
    AppId = "dev.zero_native.demo",
    AppVersion = "1.3.0",
});
```

Captured panics are still written to `last-panic.txt`; the reporter additionally
sends a JSON body of `{ message, stack, appId, appVersion, os, arch, reportedAt }`.
The transport is injectable (`IErrorReportTransport`) for testing or custom
delivery.
