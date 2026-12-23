using System.Diagnostics;
using System.Text;
using YoutubeAPI.Models.Streams;

namespace YoutubeAPI.Downloads;

internal static class Ffmpeg
{
    internal static string? Find(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath)) return ResolveExecutable(explicitPath);
        var configured = Environment.GetEnvironmentVariable("YTAPI_FFMPEG_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var found = FindExecutable(configured);
            if (found is not null) return found;
        }
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var local = Path.Combine(AppContext.BaseDirectory, name);
        if (File.Exists(local)) return local;
        return FindExecutable(name);
    }

    private static string ResolveExecutable(string path) => FindExecutable(path) ??
        throw new FileNotFoundException($"ffmpeg executable '{path}' was not found. Set --ffmpeg-path, DownloadOptions.FfmpegPath, or YTAPI_FFMPEG_PATH, or install ffmpeg on PATH. Otherwise use a muxed stream and avoid embedding or transcoding.", path);

    private static string? FindExecutable(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains(Path.DirectorySeparatorChar) || path.Contains(Path.AltDirectorySeparatorChar))
            return File.Exists(path) ? Path.GetFullPath(path) : null;
        var directories = Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) ?? [];
        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory.Trim('"'), path);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal static List<string> BuildArguments(MediaSelection selection, IReadOnlyList<string> inputs,
        IReadOnlyList<(string Path, string Language)> subtitles, string? thumbnail, string output, DownloadOptions options)
    {
        if (inputs.Count != selection.Streams.Count) throw new ArgumentException("Each selected stream requires one input.", nameof(inputs));
        var format = selection.Extension.ToLowerInvariant();
        if (format is not ("mp4" or "m4a" or "mp3" or "opus" or "flac" or "mkv" or "webm"))
            throw new ArgumentException($"Unsupported ffmpeg output container '{selection.Extension}'.", nameof(selection));
        var args = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error", "-y" };
        foreach (var input in inputs) { args.Add("-i"); args.Add(input); }
        var subtitleStart = inputs.Count;
        foreach (var subtitle in subtitles) { args.Add("-i"); args.Add(subtitle.Path); }
        var thumbnailIndex = subtitleStart + subtitles.Count;
        if (!string.IsNullOrWhiteSpace(thumbnail) && format != "mkv") { args.Add("-i"); args.Add(thumbnail); }

        var videoIndex = options.Mode == DownloadMode.AudioOnly ? -1 : FindIndex(selection.Streams, s => s is IVideoStreamInfo);
        var audioIndex = FindIndex(selection.Streams, s => s is IAudioStreamInfo);
        if (videoIndex >= 0) { args.Add("-map"); args.Add($"{videoIndex}:v:0"); }
        if (audioIndex >= 0) { args.Add("-map"); args.Add($"{audioIndex}:a:0"); }
        for (var i = 0; i < subtitles.Count; i++)
        {
            args.Add("-map"); args.Add($"{subtitleStart + i}:0");
            args.Add($"-metadata:s:s:{i}"); args.Add("language=" + subtitles[i].Language);
        }
        if (videoIndex >= 0) { args.Add("-c:v:0"); args.Add("copy"); }
        if (audioIndex >= 0)
        {
            var requested = MediaSelection.NormalizeAudioFormat(options.AudioFormat);
            var sourceAudio = (IAudioStreamInfo)selection.Streams[audioIndex];
            args.Add("-c:a");
            args.Add(requested switch
            {
                null => "copy",
                "m4a" when sourceAudio.AudioCodec?.StartsWith("mp4a", StringComparison.OrdinalIgnoreCase) == true => "copy",
                "opus" when sourceAudio.AudioCodec?.Equals("opus", StringComparison.OrdinalIgnoreCase) == true => "copy",
                "mp3" => "libmp3lame", "m4a" => "aac", "opus" => "libopus", "flac" => "flac",
                _ => throw new ArgumentException("Unsupported audio format.", nameof(options))
            });
        }
        if (subtitles.Count > 0)
        {
            args.Add("-c:s");
            args.Add(format is "mp4" or "m4a" ? "mov_text" : format == "webm" ? "webvtt" : "srt");
        }
        if (!string.IsNullOrWhiteSpace(thumbnail))
        {
            if (format == "mkv")
            {
                args.Add("-attach"); args.Add(thumbnail);
                args.Add("-metadata:s:t:0");
                args.Add("mimetype=" + (Path.GetExtension(thumbnail).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".png" => "image/png",
                    ".webp" => "image/webp",
                    ".gif" => "image/gif",
                    ".avif" => "image/avif",
                    _ => "application/octet-stream"
                }));
            }
            else if (format is "mp4" or "m4a" or "mp3" or "flac")
            {
                args.Add("-map"); args.Add($"{thumbnailIndex}:0");
                var attachedVideoIndex = videoIndex >= 0 ? 1 : 0;
                args.Add($"-c:v:{attachedVideoIndex}"); args.Add("mjpeg");
                args.Add($"-disposition:v:{attachedVideoIndex}"); args.Add("attached_pic");
            }
        }
        args.Add("-f"); args.Add(format switch { "m4a" => subtitles.Count > 0 ? "mp4" : "ipod", "mkv" => "matroska", _ => format });
        args.Add(output);
        return args;
    }

    internal static async Task RunAsync(string executable, MediaSelection selection, IReadOnlyList<string> inputs,
        IReadOnlyList<(string Path, string Language)> subtitles, string? thumbnail, string output, DownloadOptions options, CancellationToken token)
    {
        await ExecuteProcessAsync(executable, BuildArguments(selection, inputs, subtitles, thumbnail, output, options), token)
            .ConfigureAwait(false);
    }

    internal static async Task RunLiveRemuxAsync(
        string executable,
        IReadOnlyList<string> inputs,
        string extension,
        bool audioOnly,
        string? audioFormat,
        string? thumbnail,
        string output,
        CancellationToken token)
    {
        var format = extension.ToLowerInvariant();
        var args = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error", "-y" };
        foreach (var input in inputs)
        {
            args.Add("-i");
            args.Add(input);
        }

        var thumbnailIndex = inputs.Count;
        if (!string.IsNullOrWhiteSpace(thumbnail) && format != "mkv")
        {
            args.Add("-i");
            args.Add(thumbnail);
        }

        if (audioOnly)
        {
            args.Add("-vn");
            args.Add("-map");
            args.Add(inputs.Count == 1 ? "0:a:0" : "1:a:0");
        }
        else if (inputs.Count == 1)
        {
            args.Add("-map"); args.Add("0:v:0?");
            args.Add("-map"); args.Add("0:a:0?");
            args.Add("-c:v:0"); args.Add("copy");
        }
        else
        {
            args.Add("-map"); args.Add("0:v:0");
            args.Add("-map"); args.Add("1:a:0");
            args.Add("-c:v:0"); args.Add("copy");
        }

        var requestedAudio = MediaSelection.NormalizeAudioFormat(audioFormat);
        args.Add("-c:a");
        args.Add(requestedAudio switch
        {
            null => "copy",
            "mp3" => "libmp3lame",
            "m4a" => "aac",
            "opus" => "libopus",
            "flac" => "flac",
            _ => throw new ArgumentException("Unsupported audio format.", nameof(audioFormat))
        });

        if (format is "mp4" or "m4a" && requestedAudio is null)
        {
            args.Add("-bsf:a");
            args.Add("aac_adtstoasc");
        }

        if (format is "mp4" or "m4a")
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        if (!string.IsNullOrWhiteSpace(thumbnail) && format is "mp4" or "m4a" or "mp3" or "flac")
        {
            args.Add("-map"); args.Add($"{thumbnailIndex}:0");
            var attachedIdx = audioOnly ? 0 : 1;
            args.Add($"-c:v:{attachedIdx}"); args.Add("mjpeg");
            args.Add($"-disposition:v:{attachedIdx}"); args.Add("attached_pic");
        }

        args.Add("-f");
        args.Add(format switch { "m4a" => "ipod", "mkv" => "matroska", _ => format });
        args.Add(output);

        await ExecuteProcessAsync(executable, args, token).ConfigureAwait(false);
    }

    private static async Task ExecuteProcessAsync(string executable, IReadOnlyList<string> arguments, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true
        };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw new InvalidOperationException("Could not start ffmpeg.");
        var diagnostics = new StringBuilder();
        var stderrTask = DrainAsync(process.StandardError, diagnostics);
        var stdoutTask = DrainAsync(process.StandardOutput, null);
        using var registration = token.Register(static state =>
        {
            var child = (Process)state!;
            try { child.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }, process);
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(stderrTask, stdoutTask).ConfigureAwait(false);
            throw;
        }
        await Task.WhenAll(stderrTask, stdoutTask).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg exited with code {process.ExitCode}: {diagnostics}");
    }

    private static int FindIndex(IReadOnlyList<IStreamInfo> streams, Func<IStreamInfo, bool> predicate)
    {
        for (var i = 0; i < streams.Count; i++)
            if (predicate(streams[i])) return i;
        return -1;
    }

    private static async Task DrainAsync(StreamReader reader, StringBuilder? capture)
    {
        var buffer = new char[1024];
        while (true)
        {
            var count = await reader.ReadAsync(buffer).ConfigureAwait(false);
            if (count == 0) return;
            if (capture is null) continue;
            lock (capture) if (capture.Length < 8192) capture.Append(buffer, 0, Math.Min(count, 8192 - capture.Length));
        }
    }
}
