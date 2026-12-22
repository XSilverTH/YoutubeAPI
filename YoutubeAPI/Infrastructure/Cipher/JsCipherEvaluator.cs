using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YoutubeAPI.Infrastructure.Cipher;

/// <summary>
///     Evaluates YouTube JavaScript cipher transformations (both signature deciphering and
///     n-token throttling/access challenge resolution) by executing the official player's
///     URL object methods in an available JavaScript runtime.
///     Maintains a warm persistent worker process for Node.js/Bun runtimes so the player script
///     is parsed and evaluated once per player version instead of on every video.
/// </summary>
internal static partial class JsCipherEvaluator
{
    private const string ReadyMarker = "__YT_READY__";
    private const string ResultMarker = "__YT_RESULT__=";
    private static readonly string? CachedEnginePath = FindJsEngine();
    private static readonly ConditionalWeakTable<string, PatchedJsEntry> PatchedJsCache = new();
    private static readonly Lock WorkerLock = new();
    private static PersistentJsWorker? _activeWorker;

    static JsCipherEvaluator()
    {
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => DisposeActiveWorker();
    }

    [GeneratedRegex(
        @"(var\s+)?([$_\w]+)\s*=\s*function\(([$_\w]+),[^)]*\)\s*\{(?:[^{}]|\{[^}]*\})*?\3\s*=\s*new\s+(?:[$_\w]+\.)?[$_\w]+\(\3(?:\s*,\s*(?:!0|true))?\)\s*[;,]\s*\3\.set\([""']alr[""'],\s*[""']yes[""']\)",
        RegexOptions.Singleline)]
    private static partial Regex UrlBuilderAssignRegex();

    [GeneratedRegex(
        @"function\s+([$_\w]+)\(([$_\w]+),[^)]*\)\s*\{(?:[^{}]|\{[^}]*\})*?\2\s*=\s*new\s+(?:[$_\w]+\.)?[$_\w]+\(\2(?:\s*,\s*(?:!0|true))?\)\s*[;,]\s*\2\.set\([""']alr[""'],\s*[""']yes[""']\)",
        RegexOptions.Singleline)]
    private static partial Regex UrlBuilderDeclarationRegex();

    public static bool IsAvailable => CachedEnginePath != null;

    public static bool CanDecipher(string? baseJs) =>
        !string.IsNullOrWhiteSpace(baseJs) && TryGetPatchedJs(baseJs, out _);

    public static void Warmup(string baseJs)
    {
        if (CachedEnginePath == null || !SupportsPersistentWorker(CachedEnginePath) || string.IsNullOrWhiteSpace(baseJs))
            return;

        if (!TryGetPatchedJs(baseJs, out var patchedJs))
            return;

        lock (WorkerLock)
        {
            _ = TryEnsureWorkerLocked(CachedEnginePath, patchedJs);
        }
    }

    private static string? FindJsEngine()
    {
        string[] candidates = OperatingSystem.IsLinux()
            ? ["node", "bun", "deno", "qjs", "jsc", "/usr/lib/webkitgtk-6.0/jsc", "/usr/lib/webkitgtk-4.1/jsc"]
            : ["node", "bun", "deno", "qjs"];
        foreach (var c in candidates)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = c,
                    Arguments = Path.GetFileName(c) == "jsc" ? "-e 0" : "--version",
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

    private static bool SupportsPersistentWorker(string enginePath)
    {
        var name = Path.GetFileNameWithoutExtension(enginePath);
        return string.Equals(name, "node", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "bun", StringComparison.OrdinalIgnoreCase);
    }

    public static (string? DecipheredSig, string? DecipheredN) Decipher(string baseJs, string? rawSig, string? rawN)
    {
        var batch = DecipherBatch(baseJs, [(rawSig, rawN)]);
        return batch.Count > 0 ? batch[0] : (null, null);
    }

    private static readonly JsonWriterOptions RelaxedJsonWriterOptions =
        new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly byte[] ScriptPrefixUtf8 = """
        if (typeof console === "undefined") globalThis.console = { log: print, error: print };
        globalThis.window = globalThis;
        globalThis._yt_player = globalThis._yt_player || {};
        var _yt_player = globalThis._yt_player;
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

        (0, eval)(
        """u8.ToArray();

    private static readonly byte[] ScriptMiddleUtf8 = "\n);\n\nconst __items = "u8.ToArray();

    private static readonly byte[] ScriptSuffixUtf8 = Encoding.UTF8.GetBytes($$"""
        ;
        const __sigCache = new Map();
        const __nCache = new Map();
        const __out = [];
        const __om = globalThis.__yt_om || (globalThis._yt_player && globalThis._yt_player._om);

        function __solvePair(rawSig, rawN) {
            let solvedSig = null;
            let solvedN = null;
            const sigCached = !rawSig || __sigCache.has(rawSig);
            const nCached = !rawN || __nCache.has(rawN);
            if (sigCached && nCached) {
                return {
                    s: rawSig ? __sigCache.get(rawSig) : null,
                    n: rawN ? __nCache.get(rawN) : null
                };
            }

            const sToSolve = sigCached ? "" : rawSig;
            const nToSolve = nCached ? "" : rawN;
            const baseUrl = nToSolve
                ? "https://youtube.com/videoplayback?n=" + encodeURIComponent(nToSolve)
                : "https://youtube.com/watch?v=test";
            const url = __om(baseUrl, "s", sToSolve);
            if (sToSolve && !url.get("s")) url.set("s", sToSolve);
            if (nToSolve && !url.get("n")) url.set("n", nToSolve);

            const sigSolvedInConstructor = !sToSolve || (url.get("s") && url.get("s") !== sToSolve);
            const nSolvedInConstructor = !nToSolve || (url.get("n") && url.get("n") !== nToSolve);

            if (!sigSolvedInConstructor || !nSolvedInConstructor) {
                const proto = Object.getPrototypeOf(url) || {};
                const keys = new Set([
                    ...Object.keys(url),
                    ...Object.getOwnPropertyNames(url),
                    ...Object.keys(proto),
                    ...Object.getOwnPropertyNames(proto)
                ]);
                for (const key of keys) {
                    if (key === "constructor" || key === "set" || key === "get" ||
                        key === "clone" || key === "params" || key === "toString" || key === "valueOf") {
                        continue;
                    }
                    if (typeof url[key] !== "function") continue;
                    try {
                        url[key]();
                        const sNow = url.get("s");
                        const nNow = url.get("n");
                        if ((!sToSolve || (sNow && sNow !== sToSolve)) && (!nToSolve || (nNow && nNow !== nToSolve))) {
                            break;
                        }
                    } catch {}
                }
            }

            if (sToSolve) {
                const sVal = url.get("s");
                let decoded = null;
                if (sVal) {
                    try { decoded = decodeURIComponent(sVal); } catch { decoded = String(sVal); }
                }
                __sigCache.set(sToSolve, decoded && decoded !== sToSolve ? decoded : null);
            }
            if (nToSolve) {
                const nVal = url.get("n");
                let decodedN = null;
                if (nVal) {
                    try { decodedN = decodeURIComponent(nVal); } catch { decodedN = String(nVal); }
                }
                __nCache.set(nToSolve, decodedN && decodedN !== nToSolve ? decodedN : null);
            }

            solvedSig = rawSig ? (__sigCache.get(rawSig) ?? null) : null;
            solvedN = rawN ? (__nCache.get(rawN) ?? null) : null;
            return { s: solvedSig, n: solvedN };
        }

        try {
            if (typeof __om === "function") {
                for (const item of __items) {
                    __out.push(__solvePair(item.s || "", item.n || ""));
                }
            }
        } catch (e) {
            console.error("ERROR: " + (e && e.message ? e.message : e));
        }
        console.log("{{ResultMarker}}" + JSON.stringify(__out));
        """);

    private static readonly byte[] PersistentWorkerScriptUtf8 = Encoding.UTF8.GetBytes($$"""
        const fs = require("fs");
        globalThis.window = globalThis;
        globalThis._yt_player = globalThis._yt_player || {};
        var _yt_player = globalThis._yt_player;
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

        const __playerCode = fs.readFileSync(process.argv[2], "utf8");
        (0, eval)(__playerCode);

        const __sigCache = new Map();
        const __nCache = new Map();
        const __om = globalThis.__yt_om || (globalThis._yt_player && globalThis._yt_player._om);

        function __trimCache(map) {
            if (map.size > 1024) {
                const firstKey = map.keys().next().value;
                map.delete(firstKey);
            }
        }

        function __solvePair(rawSig, rawN) {
            const sigCached = !rawSig || __sigCache.has(rawSig);
            const nCached = !rawN || __nCache.has(rawN);
            if (sigCached && nCached) {
                return {
                    s: rawSig ? __sigCache.get(rawSig) : null,
                    n: rawN ? __nCache.get(rawN) : null
                };
            }

            const sToSolve = sigCached ? "" : rawSig;
            const nToSolve = nCached ? "" : rawN;
            const baseUrl = nToSolve
                ? "https://youtube.com/videoplayback?n=" + encodeURIComponent(nToSolve)
                : "https://youtube.com/watch?v=test";
            const url = __om(baseUrl, "s", sToSolve);
            if (sToSolve && !url.get("s")) url.set("s", sToSolve);
            if (nToSolve && !url.get("n")) url.set("n", nToSolve);

            const sigSolvedInConstructor = !sToSolve || (url.get("s") && url.get("s") !== sToSolve);
            const nSolvedInConstructor = !nToSolve || (url.get("n") && url.get("n") !== nToSolve);

            if (!sigSolvedInConstructor || !nSolvedInConstructor) {
                const proto = Object.getPrototypeOf(url) || {};
                const keys = new Set([
                    ...Object.keys(url),
                    ...Object.getOwnPropertyNames(url),
                    ...Object.keys(proto),
                    ...Object.getOwnPropertyNames(proto)
                ]);
                for (const key of keys) {
                    if (key === "constructor" || key === "set" || key === "get" ||
                        key === "clone" || key === "params" || key === "toString" || key === "valueOf") {
                        continue;
                    }
                    if (typeof url[key] !== "function") continue;
                    try {
                        url[key]();
                        const sNow = url.get("s");
                        const nNow = url.get("n");
                        if ((!sToSolve || (sNow && sNow !== sToSolve)) && (!nToSolve || (nNow && nNow !== nToSolve))) {
                            break;
                        }
                    } catch {}
                }
            }

            if (sToSolve) {
                const sVal = url.get("s");
                let decoded = null;
                if (sVal) {
                    try { decoded = decodeURIComponent(sVal); } catch { decoded = String(sVal); }
                }
                __trimCache(__sigCache);
                __sigCache.set(sToSolve, decoded && decoded !== sToSolve ? decoded : null);
            }
            if (nToSolve) {
                const nVal = url.get("n");
                let decodedN = null;
                if (nVal) {
                    try { decodedN = decodeURIComponent(nVal); } catch { decodedN = String(nVal); }
                }
                __trimCache(__nCache);
                __nCache.set(nToSolve, decodedN && decodedN !== nToSolve ? decodedN : null);
            }

            return {
                s: rawSig ? (__sigCache.get(rawSig) ?? null) : null,
                n: rawN ? (__nCache.get(rawN) ?? null) : null
            };
        }

        process.stdout.write("{{ReadyMarker}}\n");

        let __buf = "";
        process.stdin.setEncoding("utf8");
        process.stdin.on("data", (chunk) => {
            __buf += chunk;
            let nl;
            while ((nl = __buf.indexOf("\n")) !== -1) {
                const line = __buf.slice(0, nl).trim();
                __buf = __buf.slice(nl + 1);
                if (!line) continue;
                const __out = [];
                try {
                    const __items = JSON.parse(line);
                    if (typeof __om === "function" && Array.isArray(__items)) {
                        for (const item of __items) {
                            __out.push(__solvePair(item.s || "", item.n || ""));
                        }
                    }
                } catch (e) {
                    process.stderr.write("ERROR: " + (e && e.message ? e.message : e) + "\n");
                }
                process.stdout.write("{{ResultMarker}}" + JSON.stringify(__out) + "\n");
            }
        });
        process.stdin.on("end", () => process.exit(0));
        """);

    public static IReadOnlyList<(string? DecipheredSig, string? DecipheredN)> DecipherBatch(
        string baseJs,
        IReadOnlyList<(string? RawSig, string? RawN)> items)
    {
        if (items.Count == 0)
            return [];

        if (CachedEnginePath == null)
            return new (string? DecipheredSig, string? DecipheredN)[items.Count];

        if (SupportsPersistentWorker(CachedEnginePath) &&
            TryGetPatchedJs(baseJs, out var patchedJs) &&
            TrySolveWithPersistentWorker(CachedEnginePath, patchedJs, items, out var workerResults))
        {
            return workerResults;
        }

        return DecipherBatchWithEngine(CachedEnginePath, baseJs, items);
    }

    private static bool TrySolveWithPersistentWorker(
        string enginePath,
        string patchedJs,
        IReadOnlyList<(string? RawSig, string? RawN)> items,
        out IReadOnlyList<(string? DecipheredSig, string? DecipheredN)> results)
    {
        lock (WorkerLock)
        {
            var worker = TryEnsureWorkerLocked(enginePath, patchedJs);
            if (worker != null && worker.TrySolve(items, out results))
                return true;

            DisposeActiveWorkerLocked();
        }

        results = [];
        return false;
    }

    private static PersistentJsWorker? TryEnsureWorkerLocked(string enginePath, string patchedJs)
    {
        if (_activeWorker is { IsAlive: true } existing &&
            string.Equals(existing.EnginePath, enginePath, StringComparison.Ordinal) &&
            string.Equals(existing.PatchedJs, patchedJs, StringComparison.Ordinal))
        {
            return existing;
        }

        DisposeActiveWorkerLocked();
        var worker = PersistentJsWorker.TryStart(enginePath, patchedJs);
        _activeWorker = worker;
        return worker;
    }

    private static void DisposeActiveWorker()
    {
        lock (WorkerLock)
        {
            DisposeActiveWorkerLocked();
        }
    }

    private static void DisposeActiveWorkerLocked()
    {
        _activeWorker?.Dispose();
        _activeWorker = null;
    }

    internal static IReadOnlyList<(string? DecipheredSig, string? DecipheredN)> DecipherBatchWithEngine(
        string enginePath,
        string baseJs,
        IReadOnlyList<(string? RawSig, string? RawN)> items)
    {
        if (items.Count == 0)
            return [];

        var emptyResults = new (string? DecipheredSig, string? DecipheredN)[items.Count];
        if (string.IsNullOrWhiteSpace(enginePath) || string.IsNullOrWhiteSpace(baseJs))
            return emptyResults;

        if (!TryGetPatchedJs(baseJs, out var patchedJs))
            return emptyResults;

        var tempFile = Path.Combine(Path.GetTempPath(), $"yt-solve-{Guid.NewGuid():N}.js");
        try
        {
            using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(ScriptPrefixUtf8);
                using (var writer = new Utf8JsonWriter(fs, RelaxedJsonWriterOptions))
                {
                    writer.WriteStringValue(patchedJs);
                    writer.Flush();
                }
                fs.Write(ScriptMiddleUtf8);
                WriteItemsJson(fs, items);
                fs.Write(ScriptSuffixUtf8);
            }

            var psi = new ProcessStartInfo
            {
                FileName = enginePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (string.Equals(Path.GetFileNameWithoutExtension(enginePath), "deno", StringComparison.OrdinalIgnoreCase))
            {
                psi.ArgumentList.Add("run");
                psi.ArgumentList.Add("--no-config");
                psi.ArgumentList.Add("-A");
            }
            psi.ArgumentList.Add(tempFile);

            using var proc = Process.Start(psi);
            if (proc == null) return emptyResults;

            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(10000) || proc.ExitCode != 0)
            {
                try { proc.Kill(); } catch { }
                return emptyResults;
            }

            var stdout = stdoutTask.GetAwaiter().GetResult();
            _ = stderrTask.GetAwaiter().GetResult();

            foreach (var line in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (!line.StartsWith(ResultMarker, StringComparison.Ordinal))
                    continue;

                if (TryParseResultPayload(line[ResultMarker.Length..], items.Count, out var parsed))
                    return parsed;

                return emptyResults;
            }

            return emptyResults;
        }
        catch
        {
            return emptyResults;
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    private static bool TryParseResultPayload(
        string jsonPayload,
        int expectedCount,
        out (string? DecipheredSig, string? DecipheredN)[] results)
    {
        using var doc = JsonDocument.Parse(jsonPayload);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            results = [];
            return false;
        }

        results = new (string? DecipheredSig, string? DecipheredN)[expectedCount];
        var idx = 0;
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (idx >= results.Length)
                break;

            string? sig = null;
            string? n = null;
            if (entry.ValueKind == JsonValueKind.Object)
            {
                if (entry.TryGetProperty("s", out var sEl) && sEl.ValueKind == JsonValueKind.String)
                {
                    var sVal = sEl.GetString();
                    if (!string.IsNullOrEmpty(sVal))
                        sig = sVal;
                }

                if (entry.TryGetProperty("n", out var nEl) && nEl.ValueKind == JsonValueKind.String)
                {
                    var nVal = nEl.GetString();
                    if (!string.IsNullOrEmpty(nVal))
                        n = nVal;
                }
            }

            results[idx++] = (sig, n);
        }

        return true;
    }

    private static bool TryGetPatchedJs(string baseJs, out string patchedJs)
    {
        var entry = PatchedJsCache.GetValue(baseJs, static js =>
            TryPatchUrlBuilder(js, out var patched)
                ? new PatchedJsEntry(true, patched)
                : new PatchedJsEntry(false, string.Empty));
        patchedJs = entry.PatchedJs;
        return entry.CanDecipher;
    }

    private static bool TryPatchUrlBuilder(string baseJs, out string patchedJs)
    {
        var assignMatch = UrlBuilderAssignRegex().Match(baseJs);
        if (assignMatch.Success)
        {
            var varGroup = assignMatch.Groups[1];
            var funcName = assignMatch.Groups[2].Value;
            patchedJs = varGroup.Success
                ? string.Concat(
                    baseJs.AsSpan(0, assignMatch.Index),
                    $"var {funcName};globalThis.__yt_om=",
                    baseJs.AsSpan(assignMatch.Index + varGroup.Length))
                : string.Concat(
                    baseJs.AsSpan(0, assignMatch.Index),
                    "globalThis.__yt_om=",
                    baseJs.AsSpan(assignMatch.Index));
            return true;
        }

        var declMatch = UrlBuilderDeclarationRegex().Match(baseJs);
        if (declMatch.Success)
        {
            var funcName = declMatch.Groups[1].Value;
            patchedJs = string.Concat(
                baseJs.AsSpan(0, declMatch.Index),
                $"globalThis.__yt_om={funcName};",
                baseJs.AsSpan(declMatch.Index));
            return true;
        }

        patchedJs = string.Empty;
        return false;
    }

    private static void WriteItemsJson(Stream stream, IReadOnlyList<(string? RawSig, string? RawN)> items)
    {
        using var writer = new Utf8JsonWriter(stream, RelaxedJsonWriterOptions);
        writer.WriteStartArray();
        foreach (var (rawSig, rawN) in items)
        {
            writer.WriteStartObject();
            writer.WriteString("s", rawSig ?? string.Empty);
            writer.WriteString("n", rawN ?? string.Empty);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.Flush();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    private sealed record PatchedJsEntry(bool CanDecipher, string PatchedJs);

    private sealed class PersistentJsWorker : IDisposable
    {
        private readonly Process _process;
        private readonly Task _stderrDrainTask;
        private bool _disposed;

        private PersistentJsWorker(string enginePath, string patchedJs, Process process, Task stderrDrainTask)
        {
            EnginePath = enginePath;
            PatchedJs = patchedJs;
            _process = process;
            _stderrDrainTask = stderrDrainTask;
        }

        public string EnginePath { get; }
        public string PatchedJs { get; }
        public bool IsAlive => !_disposed && !_process.HasExited;

        public static PersistentJsWorker? TryStart(string enginePath, string patchedJs)
        {
            var id = Guid.NewGuid().ToString("N");
            var workerFile = Path.Combine(Path.GetTempPath(), $"yt-worker-{id}.cjs");
            var playerFile = Path.Combine(Path.GetTempPath(), $"yt-player-{id}.js");
            Process? proc = null;

            try
            {
                File.WriteAllBytes(workerFile, PersistentWorkerScriptUtf8);
                File.WriteAllText(playerFile, patchedJs, Encoding.UTF8);

                var psi = new ProcessStartInfo
                {
                    FileName = enginePath,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(workerFile);
                psi.ArgumentList.Add(playerFile);

                proc = Process.Start(psi);
                if (proc == null)
                    return null;

                var stderrDrain = Task.Run(async () =>
                {
                    try
                    {
                        while (await proc.StandardError.ReadLineAsync().ConfigureAwait(false) != null)
                        {
                        }
                    }
                    catch
                    {
                        // Ignored on exit
                    }
                });

                var readyDeadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 10;
                while (Stopwatch.GetTimestamp() < readyDeadline)
                {
                    var remainingMs = (int)Math.Max(1,
                        (readyDeadline - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);
                    var readTask = proc.StandardOutput.ReadLineAsync();
                    if (!readTask.Wait(remainingMs))
                        break;

                    var line = readTask.Result;
                    if (line == null)
                        break;

                    if (string.Equals(line, ReadyMarker, StringComparison.Ordinal))
                    {
                        var worker = new PersistentJsWorker(enginePath, patchedJs, proc, stderrDrain);
                        proc = null; // Ownership transferred
                        return worker;
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (proc != null)
                {
                    try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    proc.Dispose();
                }

                TryDeleteFile(workerFile);
                TryDeleteFile(playerFile);
            }
        }

        public bool TrySolve(
            IReadOnlyList<(string? RawSig, string? RawN)> items,
            out IReadOnlyList<(string? DecipheredSig, string? DecipheredN)> results)
        {
            results = [];
            if (!IsAlive)
                return false;

            try
            {
                using (var ms = new MemoryStream())
                {
                    WriteItemsJson(ms, items);
                    ms.WriteByte((byte)'\n');
                    _process.StandardInput.BaseStream.Write(ms.GetBuffer(), 0, (int)ms.Length);
                    _process.StandardInput.BaseStream.Flush();
                }

                var deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 5;
                while (Stopwatch.GetTimestamp() < deadline)
                {
                    var remainingMs = (int)Math.Max(1,
                        (deadline - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);
                    var readTask = _process.StandardOutput.ReadLineAsync();
                    if (!readTask.Wait(remainingMs))
                        return false;

                    var line = readTask.Result;
                    if (line == null)
                        return false;

                    if (!line.StartsWith(ResultMarker, StringComparison.Ordinal))
                        continue;

                    if (TryParseResultPayload(line[ResultMarker.Length..], items.Count, out var parsed))
                    {
                        results = parsed;
                        return true;
                    }

                    return false;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            try { _process.StandardInput.Close(); } catch { }
            try
            {
                if (!_process.HasExited && !_process.WaitForExit(200))
                    _process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Ignored
            }

            _process.Dispose();
            _ = _stderrDrainTask;
        }
    }
}
