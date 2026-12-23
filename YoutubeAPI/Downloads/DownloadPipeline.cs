using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Clients;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Downloads;

internal sealed partial class DownloadPipeline
{
    private readonly HttpClient _http;
    private readonly Func<VideoId, CancellationToken, Task<Video>> _getVideo;
    private readonly Func<VideoId, CancellationToken, Task<StreamManifest>> _getManifest;
    private readonly Func<VideoId, CancellationToken, Task<StreamManifest>>? _getStockManifest;
    private readonly Func<VideoId, CancellationToken, Task<StoryboardManifest>>? _getStoryboardManifest;
    private readonly ILiveClient? _liveClient;
    private readonly TimeProvider _clock;

    internal DownloadPipeline(HttpClient httpClient, Func<VideoId, CancellationToken, Task<Video>> videoResolver,
        Func<VideoId, CancellationToken, Task<StreamManifest>> manifestResolver, TimeProvider timeProvider,
        Func<VideoId, CancellationToken, Task<StreamManifest>>? stockManifestResolver = null,
        Func<VideoId, CancellationToken, Task<StoryboardManifest>>? storyboardManifestResolver = null,
        ILiveClient? liveClient = null)
    {
        _http = httpClient;
        _getVideo = videoResolver;
        _getManifest = manifestResolver;
        _getStockManifest = stockManifestResolver;
        _getStoryboardManifest = storyboardManifestResolver;
        _liveClient = liveClient;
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
        Video video;
        StreamManifest manifest;
        if (options.Live?.WaitForLive == true && _liveClient is not null)
        {
            video = await _getVideo(id, token).ConfigureAwait(false);
            if (video.LiveState == LiveBroadcastState.Upcoming)
            {
                Report(DownloadState.WaitingForLive);
                await _liveClient.WaitUntilLiveAsync(id, new WaitUntilLiveOptions
                {
                    Timeout = options.Live.WaitTimeout
                }, token).ConfigureAwait(false);
                Report(DownloadState.Resolving);
                video = await _getVideo(id, token).ConfigureAwait(false);
            }
            manifest = await _getManifest(id, token).ConfigureAwait(false);
        }
        else
        {
            var videoTask = _getVideo(id, token);
            var manifestTask = _getManifest(id, token);
            video = await videoTask.ConfigureAwait(false);
            if (video.LiveState == LiveBroadcastState.Upcoming)
            {
                _ = manifestTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                var scheduleNote = video.LiveDetails?.ScheduledStartTime is { } sched
                    ? $" Scheduled for {sched:O}."
                    : string.Empty;
                throw new ResourceUnavailableException(
                    $"Live broadcast '{id}' has not started yet.{scheduleNote} Enable DownloadOptions.Live.WaitForLive to wait until it begins.");
            }
            manifest = await manifestTask.ConfigureAwait(false);
        }
        var ffmpeg = Ffmpeg.Find(options.FfmpegPath);
        if (manifest.IsLive || (manifest.MuxedStreams.Count + manifest.VideoOnlyStreams.Count + manifest.AudioOnlyStreams.Count == 0 &&
            (manifest.HlsManifestUrl is not null || manifest.DashManifestUrl is not null)))
        {
            if (_liveClient is null)
                throw new NotSupportedException("Live recording requires a live client.");
            var livePipeline = new LiveDownloadPipeline(_http, _liveClient, _clock);
            return await livePipeline.RecordAsync(
                job,
                video,
                options,
                ffmpeg,
                DownloadThumbnailAsync,
                ReserveOutput,
                (v, stream, ct) => JsonSerializer.SerializeAsync(stream, v, VideoMetadataJsonContext.Default.Video, ct),
                token).ConfigureAwait(false);
        }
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
            var work = Path.Combine(Path.GetDirectoryName(output)!, "." + Path.GetFileName(output) + ".work-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var artifacts = new List<string>();
            var published = new List<string>();
            try
            {
                await PrepareResumeAsync(metadataPath, id, files, token).ConfigureAwait(false);
                var lengths = files.Select(f => f.stream.ContentLength).ToArray();
                long? AggregateTotal() => lengths.All(length => length is not null)
                    ? lengths.Sum(length => length!.Value)
                    : null;
                var transfer = new MediaTransfer(_http, _clock);
                Task<StreamManifest> RefreshManifest(CancellationToken cancellationToken) => _getManifest(id, cancellationToken);
                Func<CancellationToken, Task<StreamManifest>>? refreshStock = _getStockManifest is { } getStock
                    ? cancellationToken => getStock(id, cancellationToken)
                    : null;
                if (files.Length == 1)
                {
                    var file = files[0];
                    var previousAt = _clock.GetTimestamp();
                    var previousBytes = 0L;
                    await transfer.DownloadAsync(file.path, file.stream, manifest,
                        RefreshManifest,
                        (bytes, reportedTotal) =>
                        {
                            var now = _clock.GetTimestamp();
                            var elapsed = _clock.GetElapsedTime(previousAt, now).TotalSeconds;
                            var rate = elapsed > 0 ? Math.Max(0, bytes - previousBytes) / elapsed : 0;
                            previousAt = now;
                            previousBytes = bytes;
                            if (reportedTotal is long currentTotal) lengths[0] = currentTotal;
                            Report(DownloadState.Downloading, bytes, AggregateTotal(), file.stream.Itag, rate);
                        }, options.MaxRetries, token, refreshStock).ConfigureAwait(false);
                    lengths[0] = File.Exists(file.path) ? new FileInfo(file.path).Length : 0;
                }
                else
                {
                    var sync = new object();
                    var currentBytes = new long[files.Length];
                    var rates = new double[files.Length];
                    var finished = new bool[files.Length];
                    var lastAt = files.Select(_ => _clock.GetTimestamp()).ToArray();
                    var lastBytes = new long[files.Length];
                    var activeItag = (int?)null;
                    Exception? firstFailure = null;
                    var failureSync = new object();
                    using var siblings = CancellationTokenSource.CreateLinkedTokenSource(token);
                    async Task DownloadOne(int index)
                    {
                        var current = files[index];
                        try
                        {
                            await transfer.DownloadAsync(current.path, current.stream, manifest,
                                RefreshManifest,
                                (bytes, reportedTotal) =>
                                {
                                    lock (sync)
                                    {
                                        var now = _clock.GetTimestamp();
                                        var elapsed = _clock.GetElapsedTime(lastAt[index], now).TotalSeconds;
                                        if (bytes > lastBytes[index])
                                        {
                                            activeItag = current.stream.Itag;
                                            rates[index] = elapsed > 0 ? (bytes - lastBytes[index]) / elapsed : 0;
                                        }
                                        lastAt[index] = now;
                                        lastBytes[index] = bytes;
                                        currentBytes[index] = bytes;
                                        if (reportedTotal is long currentTotal) lengths[index] = currentTotal;
                                        var sum = 0L;
                                        for (var i = 0; i < currentBytes.Length; i++) sum += currentBytes[i];
                                        Report(DownloadState.Downloading, sum, AggregateTotal(), activeItag, rates.Sum());
                                    }
                                }, options.MaxRetries, siblings.Token, refreshStock).ConfigureAwait(false);
                            lock (sync)
                            {
                                lengths[index] = File.Exists(current.path) ? new FileInfo(current.path).Length : 0;
                                currentBytes[index] = lengths[index]!.Value;
                                finished[index] = true;
                                rates[index] = 0;
                                if (activeItag == current.stream.Itag)
                                {
                                    activeItag = null;
                                    for (var i = 0; i < finished.Length; i++)
                                    {
                                        if (finished[i]) continue;
                                        activeItag = files[i].stream.Itag;
                                        break;
                                    }
                                }
                                Report(DownloadState.Downloading, currentBytes.Sum(), AggregateTotal(), activeItag, rates.Sum());
                            }
                        }
                        catch (Exception exception)
                        {
                            lock (failureSync) firstFailure ??= exception;
                            await siblings.CancelAsync().ConfigureAwait(false);
                            throw;
                        }
                    }
                    var downloads = files.Select((_, index) => DownloadOne(index)).ToArray();
                    try { await Task.WhenAll(downloads).ConfigureAwait(false); }
                    catch
                    {
                        if (firstFailure is not null)
                            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
                        throw;
                    }
                }
                var completed = lengths.Sum(length => length.GetValueOrDefault());
                var total = completed;
                Report(DownloadState.Downloading, completed, total);
                var subtitleTask = options.SubtitleLanguages is not null || options.EmbedSubtitles
                    ? DownloadSubtitlesAsync(manifest, work, options.SubtitleLanguages ?? ["*"], token)
                    : Task.FromResult<IReadOnlyList<(string Path, string Language)>>(Array.Empty<(string Path, string Language)>());
                var thumbnailTask = options.WriteThumbnail || options.EmbedThumbnail
                    ? DownloadThumbnailAsync(video, work, token)
                    : Task.FromResult<string?>(null);
                await Task.WhenAll(subtitleTask, thumbnailTask).ConfigureAwait(false);
                var subtitleFiles = await subtitleTask.ConfigureAwait(false);
                if (options.SubtitleLanguages is not null)
                    artifacts.AddRange(subtitleFiles.Select(x => x.Path));
                var thumbnail = await thumbnailTask.ConfigureAwait(false);
                if (thumbnail is not null && options.WriteThumbnail && !options.EmbedThumbnail)
                    artifacts.Add(thumbnail);
                if (options.WriteStoryboards)
                {
                    var resolve = _getStoryboardManifest ?? throw new InvalidOperationException("No storyboard resolver is available.");
                    var storyboards = await resolve(id, token).ConfigureAwait(false);
                    if (storyboards.Levels.Count > 0)
                    {
                        var archive = Path.Combine(work, "storyboards.zip");
                        await storyboards.DownloadAsync(archive, token).ConfigureAwait(false);
                        artifacts.Add(archive);
                    }
                }
                string? videoMetadata = null;
                if (options.WriteMetadata)
                {
                    videoMetadata = Path.Combine(work, "metadata.info.json");
                    await using var metadataStream = new FileStream(videoMetadata, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
                    await JsonSerializer.SerializeAsync(metadataStream, video, VideoMetadataJsonContext.Default.Video, token).ConfigureAwait(false);
                    artifacts.Add(videoMetadata);
                }
                if (options.Live?.WriteLiveChat == true && _liveClient is not null)
                {
                    var replayChatPath = Path.Combine(work, "live_chat.ndjson");
                    try
                    {
                        var replayEvents = _liveClient.GetChatReplayAsync(id,
                            new LiveChatOptions { Mode = options.Live.LiveChatMode }, token);
                        var count = await LiveChatArchive.WriteNdjsonAsync(replayEvents, replayChatPath, token)
                            .ConfigureAwait(false);
                        if (count > 0)
                            artifacts.Add(replayChatPath);
                    }
                    catch (ResourceUnavailableException)
                    {
                        // Replay chat unavailable for this video; skip sidecar gracefully.
                    }
                }
                if (options.ConflictPolicy == DownloadConflictPolicy.Rename && File.Exists(output))
                    throw new IOException("The reserved output path was created by another process.");
                string? tempOutput = null;
                if (selection.NeedsFfmpeg)
                {
                    tempOutput = Path.Combine(work, "output" + Path.GetExtension(output));
                    Report(DownloadState.Muxing, completed, total);
                    await Ffmpeg.RunAsync(ffmpeg!, selection, files.Select(file => file.path).ToArray(),
                        options.EmbedSubtitles ? subtitleFiles : Array.Empty<(string Path, string Language)>(),
                        options.EmbedThumbnail ? thumbnail : null, tempOutput, options, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                foreach (var artifact in artifacts)
                {
                    var isMetadata = string.Equals(artifact, videoMetadata, StringComparison.Ordinal);
                    var dest = isMetadata ? output + ".info.json" : output + "." + Path.GetFileName(artifact);
                    if (File.Exists(dest) && options.ConflictPolicy != DownloadConflictPolicy.Overwrite)
                        throw new IOException($"The requested sidecar already exists: {dest}");
                    File.Move(artifact, dest, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                    published.Add(dest);
                }
                Report(DownloadState.PostProcessing, completed, total);
                File.Move(tempOutput ?? files[0].path, output, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                foreach (var file in files) if (File.Exists(file.path)) File.Delete(file.path);
                if (File.Exists(metadataPath)) File.Delete(metadataPath);
                return new DownloadResult(id, output, false, published);
            }
            catch (OperationCanceledException) when (!options.KeepPartialOnInterruption && token.IsCancellationRequested)
            {
                DeleteParts(files, metadataPath);
                throw;
            }
            finally
            {
                Directory.Delete(work, recursive: true);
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
        var thumbnail = video.Thumbnails.MaxBy(item => item.Width * (long)item.Height);
        if (thumbnail is null) return null;
        return await DownloadFiles.DownloadImageAsync(_http, thumbnail.Url,
            extension => Path.Combine(output, "thumbnail." + extension), token).ConfigureAwait(false);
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
            // Keep the sentinel in a private per-user temp directory: deleting an opened lock file
            // can split cross-process reservations on Unix because another process can recreate it.
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localData)) throw new IOException("The per-user application data directory is unavailable.");
            var lockRoot = Path.Combine(localData, "YoutubeAPI", "download-locks");
            Directory.CreateDirectory(lockRoot);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(lockRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var lockIdentity = Path.GetFullPath(candidate);
            if (OperatingSystem.IsWindows()) lockIdentity = lockIdentity.ToUpperInvariant();
            var lockKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lockIdentity)));
            var lockPath = Path.Combine(lockRoot, lockKey + ".lock");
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

    [JsonSerializable(typeof(Video))]
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    private partial class VideoMetadataJsonContext : JsonSerializerContext;

    private static bool IsSharingViolation(IOException exception) =>
        OperatingSystem.IsWindows() ? (exception.HResult & 0xffff) is 32 or 33 :
        exception.HResult is 11 or 35; // EAGAIN/EWOULDBLOCK on Linux and macOS.
}
