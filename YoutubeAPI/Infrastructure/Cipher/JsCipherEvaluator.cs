using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace YoutubeAPI.Infrastructure.Cipher;

/// <summary>
///     Evaluates YouTube JavaScript cipher transformations (both signature deciphering and
///     n-token throttling/access challenge resolution) by executing the official player's
///     URL object methods in an available lightweight JS runtime (node, bun, deno, or qjs).
/// </summary>
internal static partial class JsCipherEvaluator
{
    private static readonly string? CachedEnginePath = FindJsEngine();

    [GeneratedRegex(@"(?:var\s+)?([$_\w]+)\s*=\s*function\([$_\w]+(?:,\s*[$_\w]+)*\)\s*\{\s*[^}]*?new\s+g\.ch[^}]*?\.set\([""']alr[""'],\s*[""']yes[""']\);", RegexOptions.Singleline)]
    private static partial Regex UrlBuilderRegex();

    public static bool IsAvailable => CachedEnginePath != null;

    private static string? FindJsEngine()
    {
        string[] candidates = ["node", "bun", "deno", "qjs"];
        foreach (var c in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = c,
                    Arguments = "--version",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p != null && p.WaitForExit(1000) && p.ExitCode == 0)
                {
                    return c;
                }
            }
            catch
            {
                // Engine not available on PATH
            }
        }

        return null;
    }

    public static (string? DecipheredSig, string? DecipheredN) Decipher(string baseJs, string? rawSig, string? rawN)
    {
        if (CachedEnginePath == null || string.IsNullOrWhiteSpace(baseJs))
            return (null, null);

        var match = UrlBuilderRegex().Match(baseJs);
        if (!match.Success)
            return (null, null);

        var urlBuilder = match.Groups[1].Value;
        var replacement = $"g._om={match.Value}";
        var patchedJs = string.Concat(
            baseJs.AsSpan(0, match.Index),
            replacement,
            baseJs.AsSpan(match.Index + match.Value.Length));

        var sigArg = rawSig ?? string.Empty;
        var nArg = rawN ?? string.Empty;

        var script = $$"""
            globalThis.window = globalThis;
            globalThis.document = {
                querySelector: () => null,
                querySelectorAll: () => [],
                createElement: () => ({ setAttribute: () => {}, style: {} }),
                documentElement: {},
                location: { href: "https://www.youtube.com", hostname: "youtube.com" }
            };
            globalThis.navigator = { userAgent: "Mozilla/5.0" };
            globalThis.location = { href: "https://www.youtube.com", hostname: "youtube.com" };
            function XMLHttpRequest() {}
            XMLHttpRequest.prototype = {};
            globalThis.XMLHttpRequest = XMLHttpRequest;

            {{patchedJs}}

            try {
                const url = _yt_player._om("https://youtube.com/watch?v=test", "s", encodeURIComponent("{{sigArg}}"));
                if ("{{sigArg}}") url.set("s", "{{sigArg}}");
                if ("{{nArg}}") url.set("n", "{{nArg}}");
                const proto = Object.getPrototypeOf(url) || {};
                const keys = new Set([...Object.keys(url), ...Object.getOwnPropertyNames(url), ...Object.keys(proto), ...Object.getOwnPropertyNames(proto)]);
                for (const key of keys) {
                    if (!["constructor", "set", "get", "clone", "params"].includes(key) && typeof url[key] === "function") {
                        url[key]();
                        break;
                    }
                }
                const s = url.get("s");
                console.log("DECIPHERED_SIG=" + (s ? decodeURIComponent(s) : ""));
                console.log("DECIPHERED_N=" + (url.get("n") || ""));
            } catch (e) {
                console.error("ERROR: " + e.message);
            }
            """;

        var tempFile = Path.Combine(Path.GetTempPath(), $"yt-solve-{Guid.NewGuid():N}.js");
        try
        {
            File.WriteAllText(tempFile, script, Encoding.UTF8);
            var psi = new ProcessStartInfo
            {
                FileName = CachedEnginePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (CachedEnginePath == "deno")
            {
                psi.ArgumentList.Add("run");
                psi.ArgumentList.Add("-A");
            }
            psi.ArgumentList.Add(tempFile);

            using var proc = Process.Start(psi);
            if (proc == null) return (null, null);

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(5000) || proc.ExitCode != 0)
            {
                try { proc.Kill(); } catch { }
                return (null, null);
            }
            var stdout = stdoutTask.GetAwaiter().GetResult();
            string? solvedSig = null;
            string? solvedN = null;
            foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("DECIPHERED_SIG=", StringComparison.Ordinal))
                {
                    var val = line.Substring(15).Trim();
                    if (!string.IsNullOrEmpty(val)) solvedSig = val;
                }
                else if (line.StartsWith("DECIPHERED_N=", StringComparison.Ordinal))
                {
                    var val = line.Substring(13).Trim();
                    if (!string.IsNullOrEmpty(val)) solvedN = val;
                }
            }
            return (solvedSig, solvedN);
        }
        catch
        {
            return (null, null);
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
            catch
            {
                // Ignored
            }
        }
    }
}
