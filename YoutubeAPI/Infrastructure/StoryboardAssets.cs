using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using YoutubeAPI.Downloads;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal sealed class StoryboardAssets(InnerTubeSession session)
{
    private const int MaxCachedSheetSize = 2 * 1024 * 1024;
    private readonly SingleflightTtlCache<Uri, byte[]> _sheetCache = new(12, TimeSpan.FromMinutes(5));

    internal async Task DownloadSheetAsync(StoryboardSheet sheet, Stream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ThrowIfUnavailable(sheet, token);
        using var response = await OpenSheetAsync(sheet, token).ConfigureAwait(false);
        await response.Content.CopyToAsync(destination, token).ConfigureAwait(false);
    }

    internal async Task DownloadFrameAsync(StoryboardFrame frame, Stream destination, string? ffmpegPath, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ThrowIfUnavailable(frame.Sheet, token);
        var executable = Ffmpeg.Find(ffmpegPath) ??
            throw new FileNotFoundException("ffmpeg was not found. Install it on PATH or specify ffmpegPath to extract storyboard frames.");
        var sheet = frame.Sheet;
        var clock = session.Options.TimeProvider;
        var bytes = await _sheetCache.GetOrAddAsync(sheet.Url, clock, async () =>
        {
            using var response = await OpenSheetAsync(sheet, CancellationToken.None).ConfigureAwait(false);
            var data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            return (data, data.Length <= MaxCachedSheetSize);
        }, token).ConfigureAwait(false);
        await CropAsync(executable, frame, bytes, destination, token).ConfigureAwait(false);
    }

    private void ThrowIfUnavailable(StoryboardSheet sheet, CancellationToken token)
    {
        session.ThrowIfDisposed();
        token.ThrowIfCancellationRequested();
        if (sheet.ExpiresAt <= session.Options.TimeProvider.GetUtcNow())
        {
            session.InvalidateVideoPlayerCache(sheet.VideoId);
            throw new ResourceUnavailableException("The storyboard sheet URL has expired. Fetch a new storyboard manifest.");
        }
    }

    private async Task<HttpResponseMessage> OpenSheetAsync(StoryboardSheet sheet, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, sheet.Url);
        request.Headers.TryAddWithoutValidation("User-Agent", InnerTubeSession.DefaultUserAgent);
        HttpResponseMessage response;
        try
        {
            response = await session.HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new YouTubeRequestException("Failed to retrieve the storyboard sheet.", "storyboard.sheet", ex.StatusCode, ex);
        }

        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        var retryAfter = response.Headers.RetryAfter?.Delta;
        response.Dispose();
        if (status is HttpStatusCode.Forbidden or HttpStatusCode.Gone)
        {
            session.InvalidateVideoPlayerCache(sheet.VideoId);
            throw new ResourceUnavailableException(
                $"The storyboard sheet is no longer accessible (HTTP {(int)status}). Fetch a new storyboard manifest.");
        }
        throw status switch
        {
            HttpStatusCode.NotFound => new ResourceNotFoundException("The requested storyboard sheet was not found."),
            HttpStatusCode.TooManyRequests => new RateLimitedException("Storyboard sheet requests were rate limited.", retryAfter),
            _ => new YouTubeRequestException($"Storyboard sheet request failed (HTTP {(int)status}).", "storyboard.sheet", status)
        };
    }

    private static async Task CropAsync(string executable, StoryboardFrame frame, byte[] bytes, Stream destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        string[] arguments = ["-hide_banner", "-loglevel", "error", "-nostdin", "-threads", "1", "-i", "pipe:0",
            "-filter_threads", "1", "-vf", string.Create(CultureInfo.InvariantCulture, $"format=rgba,crop={frame.Width}:{frame.Height}:{frame.X}:{frame.Y}:exact=1"),
            "-frames:v", "1", "-threads", "1", "-c:v", "png", "-f", "image2pipe", "pipe:1"];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start ffmpeg.");
        var diagnostics = process.StandardError.ReadToEndAsync(token);
        var input = TransferAsync(async () =>
        {
            await using var stdin = process.StandardInput.BaseStream;
            await stdin.WriteAsync(bytes, token).ConfigureAwait(false);
        });
        var output = TransferAsync(() => process.StandardOutput.BaseStream.CopyToAsync(destination, token));
        try
        {
            await Task.WhenAll(input, output, diagnostics, process.WaitForExitAsync(token)).ConfigureAwait(false);
        }
        catch
        {
            if (token.IsCancellationRequested) token.ThrowIfCancellationRequested();
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"ffmpeg could not extract the storyboard frame: {InnerTubeSession.Sanitize(await diagnostics.ConfigureAwait(false))}");

        async Task TransferAsync(Func<Task> transfer)
        {
            try { await transfer().ConfigureAwait(false); }
            catch
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                throw;
            }
        }
    }

    internal async Task DownloadArchiveAsync(StoryboardManifest manifest, Stream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        session.ThrowIfDisposed();
        token.ThrowIfCancellationRequested();
        if (manifest.Levels.Count == 0)
            throw new ResourceUnavailableException("No finite storyboard levels are available.");
        await using var archive = await ZipArchive.CreateAsync(destination, ZipArchiveMode.Create, leaveOpen: true,
            entryNameEncoding: null, cancellationToken: token).ConfigureAwait(false);
        foreach (var level in manifest.Levels)
        {
            foreach (var sheet in level.Sheets)
            {
                var entry = archive.CreateEntry(EntryPath(level, sheet), CompressionLevel.NoCompression);
                await using var output = await entry.OpenAsync(token).ConfigureAwait(false);
                await DownloadSheetAsync(sheet, output, token).ConfigureAwait(false);
            }
        }

        await using var metadata = await archive.CreateEntry("storyboard.json").OpenAsync(token).ConfigureAwait(false);
        await using var json = new Utf8JsonWriter(metadata);
        json.WriteStartObject();
        json.WriteString("videoId", manifest.VideoId.ToString());
        if (manifest.Duration is { } duration) json.WriteNumber("durationMilliseconds", duration.TotalMilliseconds);
        json.WriteStartArray("levels");
        foreach (var level in manifest.Levels)
        {
            json.WriteStartObject();
            json.WriteNumber("level", level.Level);
            json.WriteNumber("width", level.Width);
            json.WriteNumber("height", level.Height);
            json.WriteNumber("frameCount", level.FrameCount);
            json.WriteNumber("columns", level.Columns);
            json.WriteNumber("rows", level.Rows);
            json.WriteNumber("intervalMilliseconds", level.IntervalMilliseconds);
            if (level.FrameInterval is { } interval) json.WriteNumber("frameIntervalTicks", interval.Ticks);
            if (level.ExpiresAt is { } expiresAt) json.WriteString("expiresAt", expiresAt);
            json.WriteString("urlTemplate", level.UrlTemplate);
            json.WriteStartArray("sheets");
            foreach (var sheet in level.Sheets)
            {
                json.WriteStartObject();
                json.WriteNumber("index", sheet.Index);
                json.WriteNumber("firstFrameIndex", sheet.FirstFrameIndex);
                json.WriteNumber("frameCount", sheet.FrameCount);
                json.WriteString("path", EntryPath(level, sheet));
                json.WriteEndObject();
                if (json.BytesPending >= 8192) await json.FlushAsync(token).ConfigureAwait(false);
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        json.WriteEndArray();
        if (manifest.Live is { } live)
        {
            json.WriteStartObject("live");
            json.WriteString("urlTemplate", live.UrlTemplate);
            json.WriteNumber("width", live.Width);
            json.WriteNumber("height", live.Height);
            json.WriteNumber("columns", live.Columns);
            json.WriteNumber("rows", live.Rows);
            json.WriteEndObject();
        }
        json.WriteEndObject();
        await json.FlushAsync(token).ConfigureAwait(false);
    }

    private static string EntryPath(Storyboard level, StoryboardSheet sheet)
    {
        var extension = Path.GetExtension(sheet.Url.AbsolutePath).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".avif" or ".gif")) extension = ".img";
        return string.Create(CultureInfo.InvariantCulture, $"levels/{level.Level}/sheet-{sheet.Index}{extension}");
    }

    internal static async Task WriteFileAsync(string path, Func<Stream, CancellationToken, Task> write, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        token.ThrowIfCancellationRequested();
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".storyboard-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await write(stream, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, full, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
