using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using ZeroNative.Platform;

namespace ZeroNative.Linux;

/// <summary>
/// Native desktop notifications via the freedesktop.org D-Bus interface
/// (<c>org.freedesktop.Notifications</c>). We shell out to <c>gdbus call</c>
/// rather than taking a hard dependency on libnotify or binding the full GIO
/// D-Bus surface — gdbus ships with glib on every desktop that has a
/// notification daemon, and the Notify/CloseNotification methods have a stable,
/// easily-formatted signature.
///
/// <para>
/// <see cref="PlatformEvent.NotificationActivated"/> wiring (the
/// <c>ActionInvoked</c> / <c>NotificationClosed</c> signals) is best-effort and
/// currently a TODO: gdbus's <c>monitor</c> subcommand would need a long-lived
/// background process whose stdout is parsed back into events, which is more
/// plumbing than the synchronous call path. See the TODO below.
/// </para>
/// </summary>
[SupportedOSPlatform("linux")]
internal static class LinuxNotifications
{
    private const string Dest = "org.freedesktop.Notifications";
    private const string ObjectPath = "/org/freedesktop/Notifications";
    private const string Iface = "org.freedesktop.Notifications";

    // Matches the gdbus return form for a single uint32, e.g. "(uint32 7,)".
    private static readonly Regex s_uintResult = new(@"uint32\s+(\d+)", RegexOptions.Compiled);

    /// <summary>
    /// Calls <c>Notify</c> and returns the server-assigned notification id.
    /// Throws <see cref="UnsupportedServiceException"/> if gdbus or the
    /// notification service is unavailable.
    /// </summary>
    public static uint Show(NotificationOptions options)
    {
        // Notify signature:
        //   (susssasa{sv}i) -> u
        //   app_name, replaces_id, app_icon, summary, body, actions[],
        //   hints{}, expire_timeout
        var appName = GdbusString(options.Tag.Length > 0 ? options.Tag : "zero-native");
        var icon = GdbusString(options.IconPath ?? "");
        var summary = GdbusString(options.Title ?? "");
        var body = GdbusString(options.Body ?? "");

        // Actions are flattened as [id, label, id, label, ...]. We register them
        // so a notification daemon shows buttons even though we can't yet observe
        // the ActionInvoked signal (see class-level TODO).
        var actions = new StringBuilder("[");
        for (int i = 0; i < options.Actions.Count; i++)
        {
            if (i > 0) actions.Append(", ");
            actions.Append(GdbusString(options.Actions[i].Id)).Append(", ")
                   .Append(GdbusString(options.Actions[i].Label));
        }
        actions.Append(']');

        // Hints: urgency (byte: 0 low, 1 normal, 2 critical) and the
        // suppress-sound flag for silent notifications.
        byte urgency = options.Urgency switch
        {
            NotificationUrgency.Low => 0,
            NotificationUrgency.Critical => 2,
            _ => 1,
        };
        var hints = new StringBuilder("{");
        hints.Append("'urgency': <byte ").Append(urgency).Append('>');
        if (options.Silent)
            hints.Append(", 'suppress-sound': <true>");
        hints.Append('}');

        // expire_timeout = -1 lets the server pick the default.
        var args = $"{appName} {GdbusUint(0)} {icon} {summary} {body} {actions} {hints} {GdbusInt(-1)}";

        var output = CallMethod("Notify", args);
        var match = s_uintResult.Match(output);
        if (!match.Success)
            throw new UnsupportedServiceException(
                $"org.freedesktop.Notifications.Notify returned an unexpected result: {output.Trim()}");
        return uint.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

        // TODO: wire ActionInvoked / NotificationClosed → PlatformEvent.NotificationActivated.
        // This requires a persistent `gdbus monitor --session --dest
        // org.freedesktop.Notifications` child process whose stdout is parsed
        // for the signal lines and routed through the platform handler. Left
        // out for now to keep the call path synchronous and dependency-free.
    }

    /// <summary>Calls <c>CloseNotification</c> with the given server id.</summary>
    public static void Close(uint id)
    {
        CallMethod("CloseNotification", GdbusUint(id));
    }

    private static string CallMethod(string method, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "gdbus",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("call");
        psi.ArgumentList.Add("--session");
        psi.ArgumentList.Add("--dest");
        psi.ArgumentList.Add(Dest);
        psi.ArgumentList.Add("--object-path");
        psi.ArgumentList.Add(ObjectPath);
        psi.ArgumentList.Add("--method");
        psi.ArgumentList.Add($"{Iface}.{method}");
        // The formatted argument vector is a single shell-free token list; gdbus
        // parses each positional D-Bus argument from its own argv entry.
        foreach (var token in SplitTopLevel(args))
            psi.ArgumentList.Add(token);

        Process proc;
        try
        {
            proc = Process.Start(psi)
                ?? throw new UnsupportedServiceException("Failed to launch gdbus for notifications.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            throw new UnsupportedServiceException(
                "Native notifications require the 'gdbus' command (glib) and a running " +
                "org.freedesktop.Notifications service on the session bus.");
        }

        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new UnsupportedServiceException(
                $"org.freedesktop.Notifications.{method} failed: {stderr.Trim()}");
        return stdout;
    }

    // ---- gdbus argument formatting ----
    //
    // gdbus call takes each D-Bus argument as a separate argv token using GVariant
    // text syntax. We build the whole argument string then split it back into
    // top-level tokens (respecting brackets/quotes) so the strings, the actions
    // array, and the hints dict each become a single argv entry.

    private static string GdbusString(string s)
    {
        // GVariant string literal: wrap in double quotes, escape backslash and quote.
        var escaped = s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    private static string GdbusUint(uint v) => $"uint32 {v.ToString(CultureInfo.InvariantCulture)}";
    private static string GdbusInt(int v) => $"int32 {v.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Splits the formatted argument string into top-level GVariant tokens,
    /// keeping bracketed groups (arrays/dicts) and quoted strings intact so each
    /// becomes one gdbus argv entry.
    /// </summary>
    private static List<string> SplitTopLevel(string args)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        int depth = 0;
        bool inString = false;
        bool escape = false;

        for (int i = 0; i < args.Length; i++)
        {
            char c = args[i];
            if (escape)
            {
                sb.Append(c);
                escape = false;
                continue;
            }
            if (inString)
            {
                sb.Append(c);
                if (c == '\\') escape = true;
                else if (c == '"') inString = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    inString = true;
                    sb.Append(c);
                    break;
                case '[':
                case '{':
                case '<':
                    depth++;
                    sb.Append(c);
                    break;
                case ']':
                case '}':
                case '>':
                    depth--;
                    sb.Append(c);
                    break;
                case ' ' when depth == 0:
                    // A top-level space terminates a token, unless it's an internal
                    // space of a "type value" pair (e.g. "uint32 0"). We treat the
                    // type keyword and its value as separate tokens only if they are
                    // distinct D-Bus arguments; here the type+value belong together,
                    // so re-join below.
                    if (sb.Length > 0)
                    {
                        tokens.Add(sb.ToString());
                        sb.Clear();
                    }
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
        if (sb.Length > 0) tokens.Add(sb.ToString());

        // Re-join GVariant "type value" pairs (uint32/int32/byte/boolean keywords
        // followed by their literal) into single argv tokens — they were split by
        // the top-level space rule above.
        return MergeTypedTokens(tokens);
    }

    private static readonly string[] s_typeKeywords =
        { "uint32", "int32", "uint16", "int16", "uint64", "int64", "byte", "boolean", "double" };

    private static List<string> MergeTypedTokens(List<string> tokens)
    {
        var merged = new List<string>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (Array.IndexOf(s_typeKeywords, tokens[i]) >= 0 && i + 1 < tokens.Count)
            {
                merged.Add(tokens[i] + " " + tokens[i + 1]);
                i++;
            }
            else
            {
                merged.Add(tokens[i]);
            }
        }
        return merged;
    }
}
