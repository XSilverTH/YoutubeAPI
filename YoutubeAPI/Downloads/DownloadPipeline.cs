using System.Globalization;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Downloads;

internal sealed class DownloadPipeline
{
    private readonly HttpClient _http;
    private readonly Func<VideoId, CancellationToken, Task<Video>> _getVideo;
    private readonly Func<VideoId, CancellationToken, Task<StreamManifest>> _getManifest;
    private readonly TimeProvider _clock;

    internal DownloadPipeline(HttpClient httpClient, Func<VideoId, CancellationToken, Task<Video>> videoResolver,
        Func<VideoId, CancellationToken, Task<StreamManifest>> manifestResolver, TimeProvider timeProvider)
    {
        _http = httpClient;
        _getVideo = videoResolver;
        _getManifest = manifestResolver;
        _clock = timeProvider;
    }

    internal async Task<DownloadResult> RunAsync(DownloadJob job, DownloadOptions options, CancellationToken token)
    {
        var id = job.VideoId;
        void Report(DownloadState state, long bytes = 0, long? total = null, int? itag = null, double speed = 0)
        {
            var eta = total is long length && speed > 0 ? TimeSpan.FromSeconds(Math.Min(TimeSpan.FromDays(365).TotalSeconds, Math.Max(0, length - bytes) / speed)) : (TimeSpan?)null;
            job.Report(new DownloadProgress(id, state, bytes, total, speed, eta, itag));
        }
        Report(DownloadState.Resolving);
        var videoTask = _getVideo(id, token);
        var manifestTask = _getManifest(id, token);
        await Task.WhenAll(videoTask, manifestTask).ConfigureAwait(false);
        var video = await videoTask.ConfigureAwait(false);
        var manifest = await manifestTask.ConfigureAwait(false);
        if (manifest.IsLive || (manifest.MuxedStreams.Count + manifest.VideoOnlyStreams.Count + manifest.AudioOnlyStreams.Count == 0 &&
            (manifest.HlsManifestUrl is not null || manifest.DashManifestUrl is not null)))
            throw new NotSupportedException("Live and manifest-only streams are not supported by file downloads.");
        var ffmpeg = Ffmpeg.Find(options.FfmpegPath);
        var selection = MediaSelection.Select(manifest, options, ffmpeg is not null);
        var output = DownloadFiles.GetOutputPath(Directory.GetCurrentDirectory(), options.OutputTemplate, video.Title, id, selection.Extension);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var (reservedPath, reservation, skipped) = ReserveOutput(output, options.ConflictPolicy);
        output = reservedPath;
        if (skipped) return new DownloadResult(id, output, true, Array.Empty<string>());
        using (reservation)
        {
            var files = selection.Streams.Select((stream, index) => (stream, path: output + $".{index}.part")).ToArray();
            var metadataPath = output + ".part.json";
            await PrepareResumeAsync(metadataPath, id, files, token).ConfigureAwait(false);
            var work = Path.Combine(Path.GetDirectoryName(output)!, "." + Path.GetFileName(output) + ".work-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var artifacts = new List<string>();
            var published = new List<string>();
            try
            {
                long completed = 0;
                var totalKnown = files.All(f => f.stream.ContentLength is not null);
                long? total = totalKnown ? files.Sum(f => f.stream.ContentLength!.Value) : null;
                var transfer = new MediaTransfer(_http, _clock);
                for (var fileIndex = 0; fileIndex < files.Length; fileIndex++)
                {
                    var current = files[fileIndex];
                    var previousAt = _clock.GetTimestamp();
                    var previousBytes = 0L;
                    await transfer.DownloadAsync(current.path, current.stream, manifest, cancellationToken => _getManifest(id, cancellationToken),
                        (bytes, reportedTotal) =>
                        {
                            var now = _clock.GetTimestamp();
                            var elapsed = _clock.GetElapsedTime(previousAt, now).TotalSeconds;
                            var rate = elapsed > 0 ? Math.Max(0, bytes - previousBytes) / elapsed : 0;
                            previousAt = now;
                            previousBytes = bytes;
                            var aggregateTotal = totalKnown && reportedTotal is long currentTotal
                                ? completed + currentTotal + files.Skip(fileIndex + 1).Sum(f => f.stream.ContentLength!.Value)
                                : totalKnown ? total : null;
                            Report(DownloadState.Downloading, completed + bytes, aggregateTotal, current.stream.Itag, rate);
                        },
                        options.MaxRetries, token).ConfigureAwait(false);
                    completed += File.Exists(current.path) ? new FileInfo(current.path).Length : 0;
                }
                var subtitleFiles = options.SubtitleLanguages is not null || options.EmbedSubtitles
                    ? await DownloadSubtitlesAsync(manifest, work, options.SubtitleLanguages ?? ["*"], token).ConfigureAwait(false)
                    : Array.Empty<(string Path, string Language)>();
                artifacts.AddRange(subtitleFiles.Select(x => x.Path));
                string? thumbnail = null;
                if (options.WriteThumbnail || options.EmbedThumbnail)
                {
                    thumbnail = await DownloadThumbnailAsync(video, work, token).ConfigureAwait(false);
                    if (thumbnail is not null) artifacts.Add(thumbnail);
                }
                if (options.ConflictPolicy == DownloadConflictPolicy.Rename && File.Exists(output))
                    throw new IOException("The reserved output path was created by another process.");
                foreach (var artifact in artifacts)
                {
                    var publish = artifact.EndsWith(".vtt", StringComparison.Ordinal) ? options.SubtitleLanguages is not null :
                        options.WriteThumbnail && !options.EmbedThumbnail;
                    if (!publish) continue;
                    var dest = output + "." + Path.GetFileName(artifact);
                    if (File.Exists(dest) && options.ConflictPolicy != DownloadConflictPolicy.Overwrite)
                        throw new IOException($"The requested sidecar already exists: {dest}");
                    File.Move(artifact, dest, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                    published.Add(dest);
                }
                if (!selection.NeedsFfmpeg)
                {
                    token.ThrowIfCancellationRequested();
                    Report(DownloadState.PostProcessing, completed, total);
                    File.Move(files[0].path, output, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                }
                else
                {
                    var tempOutput = Path.Combine(work, "output" + Path.GetExtension(output));
                    Report(DownloadState.Muxing, completed, total);
                    await Ffmpeg.RunAsync(ffmpeg!, selection, files.Select(file => file.path).ToArray(),
                        options.EmbedSubtitles ? subtitleFiles : Array.Empty<(string Path, string Language)>(),
                        options.EmbedThumbnail ? thumbnail : null, tempOutput, options, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    Report(DownloadState.PostProcessing, completed, total);
                    File.Move(tempOutput, output, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                }
                foreach (var file in files) if (File.Exists(file.path)) File.Delete(file.path);
                if (File.Exists(metadataPath)) File.Delete(metadataPath);
                return new DownloadResult(id, output, false, published);
            }
            finally
            {
                foreach (var artifact in artifacts) if (File.Exists(artifact)) File.Delete(artifact);
                if (Directory.Exists(work)) Directory.Delete(work, true);
            }
        }
    }

    private async Task<IReadOnlyList<(string Path, string Language)>> DownloadSubtitlesAsync(StreamManifest manifest, string output,
        IReadOnlyList<string>? languages, CancellationToken token)
    {
        var result = new List<(string Path, string Language)>();
        if (languages is null) return result;
        var selected = manifest.ClosedCaptions
            .Where(track => languages.Contains("*", StringComparer.Ordinal) || languages.Contains(track.LanguageCode, StringComparer.OrdinalIgnoreCase))
            .GroupBy(track => track.LanguageCode, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderBy(track => track.IsAutoGenerated).First());
        foreach (var track in selected)
        {
            var path = Path.Combine(output, DownloadFiles.SanitizeComponent(track.LanguageCode) + ".vtt");
            await DownloadFiles.DownloadArtifactAsync(_http, new Uri(track.Url), path, token).ConfigureAwait(false);
            result.Add((path, track.LanguageCode));
        }
        return result;
    }

    private async Task<string?> DownloadThumbnailAsync(Video video, string output, CancellationToken token)
    {
        var thumbnail = video.Thumbnails.OrderByDescending(item => item.Width * (long)item.Height).FirstOrDefault();
        if (thumbnail is null) return null;
        using var response = await _http.GetAsync(thumbnail.Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var extension = DownloadFiles.ThumbnailExtension(response.Content.Headers.ContentType?.MediaType, thumbnail.Url);
        var path = Path.Combine(output, "thumbnail." + extension);
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        await source.CopyToAsync(destination, token).ConfigureAwait(false);
        return path;
    }

    private static async Task PrepareResumeAsync(string metadataPath, VideoId id, (IStreamInfo stream, string path)[] files, CancellationToken token)
    {
        if (File.Exists(metadataPath))
        {
            try
            {
                var saved = System.Text.Json.JsonSerializer.Deserialize<DownloadFiles.ResumeMetadata>(
                    await File.ReadAllTextAsync(metadataPath, token).ConfigureAwait(false), DownloadFiles.ResumeMetadataContext.Default.ResumeMetadata);
                if (saved is null || saved.VideoId != id.ToString() || !saved.Streams.SequenceEqual(GetFingerprints(files)))
                    DeleteParts(files, metadataPath);
            }
            catch (System.Text.Json.JsonException) { DeleteParts(files, metadataPath); }
        }
        else DeleteParts(files, metadataPath);
        await WriteResumeAsync(metadataPath, id, files, token).ConfigureAwait(false);
    }

    private static DownloadFiles.StreamFingerprint[] GetFingerprints((IStreamInfo stream, string path)[] files) => files.Select(file =>
        new DownloadFiles.StreamFingerprint(file.stream.Itag, (file.stream as IAudioStreamInfo)?.AudioLanguage, file.stream.ContentLength, file.stream.Codecs)).ToArray();

    private static Task WriteResumeAsync(string metadataPath, VideoId id, (IStreamInfo stream, string path)[] files, CancellationToken token) =>
        DownloadFiles.WriteResumeMetadataAsync(metadataPath, new DownloadFiles.ResumeMetadata(id.ToString(), GetFingerprints(files)), token);

    private static void DeleteParts((IStreamInfo stream, string path)[] files, string metadataPath)
    {
        foreach (var file in files) if (File.Exists(file.path)) File.Delete(file.path);
        if (File.Exists(metadataPath)) File.Delete(metadataPath);
    }


    private static (string Path, FileStream? Reservation, bool Skipped) ReserveOutput(string path, DownloadConflictPolicy policy)
    {
        var directory = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var index = 0; ; index++)
        {
            var candidate = index == 0 ? path : Path.Combine(directory, name + " (" + index.ToString(CultureInfo.InvariantCulture) + ")" + extension);
            if (File.Exists(candidate))
            {
                if (policy == DownloadConflictPolicy.Skip) return (candidate, null, true);
                if (policy == DownloadConflictPolicy.Rename) continue;
            }
            var lockPath = Path.Combine(directory, "." + Path.GetFileName(candidate) + ".download.lock");
            try
            {
                var reservation = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                if (File.Exists(candidate) && policy == DownloadConflictPolicy.Rename)
                {
                    reservation.Dispose();
                    continue;
                }
                return (candidate, reservation, false);
            }
            catch (IOException exception) when (policy == DownloadConflictPolicy.Rename && IsSharingViolation(exception)) { }
        }
    }

    private static bool IsSharingViolation(IOException exception) =>
        OperatingSystem.IsWindows() ? (exception.HResult & 0xffff) is 32 or 33 :
        exception.HResult is 11 or 35; // EAGAIN/EWOULDBLOCK on Linux and macOS.
}
