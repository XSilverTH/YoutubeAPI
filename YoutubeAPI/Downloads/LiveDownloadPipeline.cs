using System.Net;
using System.Text.Json;
using YoutubeAPI.Clients;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Downloads;

internal sealed class LiveDownloadPipeline(
    HttpClient http,
    ILiveClient liveClient,
    TimeProvider clock)
{
    private const int MaxConsecutiveEmptyRefreshes = 6;
    private static readonly TimeSpan RefreshSafetyMargin = TimeSpan.FromMinutes(2);

    internal async Task<DownloadResult> RecordAsync(
        DownloadJob job,
        Video video,
        DownloadOptions options,
        string? ffmpegPath,
        Func<Video, string, CancellationToken, Task<string?>> downloadThumbnail,
        Func<string, DownloadConflictPolicy, (string Path, FileStream? Reservation, bool Skipped)> reserveOutput,
        Func<Video, Stream, CancellationToken, Task> writeMetadata,
        CancellationToken token)
    {
        var id = job.VideoId;
        var liveOpts = options.Live ?? new LiveDownloadOptions();

        void Report(DownloadState state, long bytes = 0, int? itag = null, double speed = 0, TimeSpan? recorded = null)
        {
            job.Report(new DownloadProgress(id, state, bytes, null, speed, null, itag, recorded));
        }

        Report(DownloadState.Resolving);
        var manifest = await liveClient.GetStreamManifestAsync(id, token).ConfigureAwait(false);
        var (videoVariant, audioVariant, extension, needsFfmpeg, isAudioOnly) =
            SelectLiveTracks(manifest, options, ffmpegPath is not null);

        var output = DownloadFiles.GetOutputPath(Directory.GetCurrentDirectory(), options.OutputTemplate, video.Title, id, extension);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var (reservedPath, reservation, skipped) = reserveOutput(output, options.ConflictPolicy);
        output = reservedPath;
        if (skipped)
            return new DownloadResult(id, output, true, Array.Empty<string>());

        using (reservation)
        {
            var work = Path.Combine(Path.GetDirectoryName(output)!, "." + Path.GetFileName(output) + ".live-work-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            var artifacts = new List<string>();
            var published = new List<string>();

            using var stopOrCancel = CancellationTokenSource.CreateLinkedTokenSource(token, job.StopRecordingToken);
            using var chatStop = CancellationTokenSource.CreateLinkedTokenSource(token);

            Task? chatTask = null;
            string? chatTempPath = null;
            if (liveOpts.WriteLiveChat)
            {
                chatTempPath = Path.Combine(work, "live_chat.ndjson");
                chatTask = RunBackgroundLiveChatArchiveAsync(id, chatTempPath, liveOpts.LiveChatMode, chatStop.Token);
            }

            try
            {
                var videoPart = videoVariant is not null ? Path.Combine(work, "video.part") : null;
                var audioPart = audioVariant is not null ? Path.Combine(work, "audio.part") : null;
                var activeItag = videoVariant?.Itag ?? audioVariant?.Itag;

                var sync = new object();
                var totalBytes = 0L;
                var maxRecorded = TimeSpan.Zero;
                var lastReportAt = clock.GetTimestamp();
                var lastReportBytes = 0L;

                void OnChunkProgress(long deltaBytes, TimeSpan trackRecorded)
                {
                    lock (sync)
                    {
                        totalBytes += deltaBytes;
                        if (trackRecorded > maxRecorded)
                            maxRecorded = trackRecorded;
                        var now = clock.GetTimestamp();
                        var elapsed = clock.GetElapsedTime(lastReportAt, now).TotalSeconds;
                        var rate = elapsed > 0.05 ? Math.Max(0, totalBytes - lastReportBytes) / elapsed : 0;
                        if (elapsed > 0.05)
                        {
                            lastReportAt = now;
                            lastReportBytes = totalBytes;
                        }
                        Report(DownloadState.Downloading, totalBytes, activeItag, rate, maxRecorded);
                    }
                }

                var currentManifest = manifest;
                var recordTasks = new List<Task>(2);
                if (videoVariant is not null && videoPart is not null)
                {
                    recordTasks.Add(RecordHlsTrackAsync(
                        videoVariant.Url,
                        videoVariant.Itag,
                        isVideo: true,
                        videoPart,
                        () => currentManifest,
                        async ct =>
                        {
                            currentManifest = await liveClient.GetStreamManifestAsync(id, ct).ConfigureAwait(false);
                            var (v, _, _, _, _) = SelectLiveTracks(currentManifest, options, ffmpegPath is not null);
                            return (v?.Url ?? throw new ResourceUnavailableException("Live video variant is no longer available."), currentManifest.UserAgent, currentManifest.ExpiresAt);
                        },
                        liveOpts,
                        options.MaxRetries,
                        OnChunkProgress,
                        stopOrCancel.Token,
                        token));
                }

                if (audioVariant is not null && audioPart is not null)
                {
                    recordTasks.Add(RecordHlsTrackAsync(
                        audioVariant.Url,
                        audioVariant.Itag,
                        isVideo: false,
                        audioPart,
                        () => currentManifest,
                        async ct =>
                        {
                            currentManifest = await liveClient.GetStreamManifestAsync(id, ct).ConfigureAwait(false);
                            var (_, a, _, _, _) = SelectLiveTracks(currentManifest, options, ffmpegPath is not null);
                            return (a?.Url ?? throw new ResourceUnavailableException("Live audio variant is no longer available."), currentManifest.UserAgent, currentManifest.ExpiresAt);
                        },
                        liveOpts,
                        options.MaxRetries,
                        OnChunkProgress,
                        stopOrCancel.Token,
                        token));
                }

                await Task.WhenAll(recordTasks).ConfigureAwait(false);

                // Stop background chat archiver gracefully once media recording finishes.
                if (chatTask is not null)
                {
                    await chatStop.CancelAsync().ConfigureAwait(false);
                    try { await chatTask.ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                    if (chatTempPath is not null && File.Exists(chatTempPath) && new FileInfo(chatTempPath).Length > 0)
                        artifacts.Add(chatTempPath);
                }

                token.ThrowIfCancellationRequested();

                string? thumbnail = null;
                if (options.WriteThumbnail || options.EmbedThumbnail)
                {
                    thumbnail = await downloadThumbnail(video, work, token).ConfigureAwait(false);
                    if (thumbnail is not null && options.WriteThumbnail && !options.EmbedThumbnail)
                        artifacts.Add(thumbnail);
                }

                string? videoMetadata = null;
                if (options.WriteMetadata)
                {
                    videoMetadata = Path.Combine(work, "metadata.info.json");
                    await using var metadataStream = new FileStream(videoMetadata, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
                    await writeMetadata(video, metadataStream, token).ConfigureAwait(false);
                    artifacts.Add(videoMetadata);
                }

                if (options.ConflictPolicy == DownloadConflictPolicy.Rename && File.Exists(output))
                    throw new IOException("The reserved output path was created by another process.");

                var inputFiles = new List<string>(2);
                if (videoPart is not null) inputFiles.Add(videoPart);
                if (audioPart is not null) inputFiles.Add(audioPart);

                string? tempOutput = null;
                if (needsFfmpeg)
                {
                    tempOutput = Path.Combine(work, "output." + extension);
                    Report(DownloadState.Muxing, totalBytes, activeItag, 0, maxRecorded);
                    await Ffmpeg.RunLiveRemuxAsync(
                        ffmpegPath!,
                        inputFiles,
                        extension,
                        isAudioOnly,
                        options.AudioFormat,
                        options.EmbedThumbnail ? thumbnail : null,
                        tempOutput,
                        token).ConfigureAwait(false);
                }

                token.ThrowIfCancellationRequested();

                foreach (var artifact in artifacts)
                {
                    var dest = string.Equals(artifact, videoMetadata, StringComparison.Ordinal)
                        ? output + ".info.json"
                        : output + "." + Path.GetFileName(artifact);
                    if (File.Exists(dest) && options.ConflictPolicy != DownloadConflictPolicy.Overwrite)
                        throw new IOException($"The requested sidecar already exists: {dest}");
                    File.Move(artifact, dest, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                    published.Add(dest);
                }

                Report(DownloadState.PostProcessing, totalBytes, activeItag, 0, maxRecorded);
                File.Move(tempOutput ?? inputFiles[0], output, options.ConflictPolicy == DownloadConflictPolicy.Overwrite);
                return new DownloadResult(id, output, false, published);
            }
            finally
            {
                if (chatTask is not null && !chatTask.IsCompleted)
                {
                    try { await chatStop.CancelAsync().ConfigureAwait(false); } catch { }
                    try { await chatTask.ConfigureAwait(false); } catch { }
                }
                if (Directory.Exists(work))
                    Directory.Delete(work, recursive: true);
            }
        }
    }

    private async Task RunBackgroundLiveChatArchiveAsync(
        VideoId videoId,
        string outputPath,
        LiveChatMode mode,
        CancellationToken cancellationToken)
    {
        try
        {
            var events = liveClient.StreamChatAsync(videoId, new LiveChatOptions { Mode = mode }, cancellationToken);
            await LiveChatArchive.WriteNdjsonAsync(events, outputPath, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when recording stops.
        }
        catch (ResourceUnavailableException)
        {
            // Chat disabled or unavailable; don't fail the media recording.
        }
    }

    private async Task RecordHlsTrackAsync(
        Uri initialPlaylistUrl,
        int? itag,
        bool isVideo,
        string outputPartPath,
        Func<LiveStreamManifest> getManifest,
        Func<CancellationToken, Task<(Uri Url, string? UserAgent, DateTimeOffset? ExpiresAt)>> refreshPlaylistUrl,
        LiveDownloadOptions liveOpts,
        int maxRetries,
        Action<long, TimeSpan> onProgress,
        CancellationToken stopToken,
        CancellationToken hardCancelToken)
    {
        var playlistUrl = initialPlaylistUrl;
        var current = getManifest();
        var userAgent = current.UserAgent;
        var expiresAt = current.ExpiresAt;

        var initialized = false;
        long? lastSequence = null;
        var initWritten = false;
        var recordedDuration = TimeSpan.Zero;
        var emptyRefreshes = 0;

        await using var outputStream = new FileStream(
            outputPartPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            64 * 1024,
            FileOptions.Asynchronous);

        while (!stopToken.IsCancellationRequested)
        {
            if (expiresAt is { } exp && exp - clock.GetUtcNow() <= RefreshSafetyMargin)
            {
                var refreshed = await refreshPlaylistUrl(hardCancelToken).ConfigureAwait(false);
                playlistUrl = refreshed.Url;
                userAgent = refreshed.UserAgent;
                expiresAt = refreshed.ExpiresAt;
            }

            LiveMediaPlaylist playlist;
            try
            {
                playlist = await liveClient.GetMediaPlaylistAsync(playlistUrl, userAgent, stopToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!hardCancelToken.IsCancellationRequested && stopToken.IsCancellationRequested)
            {
                break;
            }
            catch (ResourceUnavailableException)
            {
                var refreshed = await refreshPlaylistUrl(hardCancelToken).ConfigureAwait(false);
                playlistUrl = refreshed.Url;
                userAgent = refreshed.UserAgent;
                expiresAt = refreshed.ExpiresAt;
                playlist = await liveClient.GetMediaPlaylistAsync(playlistUrl, userAgent, stopToken)
                    .ConfigureAwait(false);
            }

            if (!initWritten && playlist.InitializationSegmentUrl is { } initUrl)
            {
                var initBytes = await DownloadSegmentAsync(initUrl, userAgent, maxRetries, outputStream, stopToken)
                    .ConfigureAwait(false);
                initWritten = true;
                onProgress(initBytes, recordedDuration);
            }

            var startIndex = 0;
            if (!initialized)
            {
                initialized = true;
                if (!liveOpts.FromStart && playlist.Segments.Count > 3)
                    startIndex = playlist.Segments.Count - 3;
            }

            var downloadedAny = false;
            var hitMaxDuration = false;

            for (var i = startIndex; i < playlist.Segments.Count; i++)
            {
                if (stopToken.IsCancellationRequested)
                    break;

                var segment = playlist.Segments[i];
                if (lastSequence.HasValue && segment.Sequence <= lastSequence.Value)
                    continue;

                long written;
                try
                {
                    written = await DownloadSegmentAsync(segment.Url, userAgent, maxRetries, outputStream, stopToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!hardCancelToken.IsCancellationRequested && stopToken.IsCancellationRequested)
                {
                    break;
                }

                lastSequence = segment.Sequence;
                recordedDuration += segment.Duration;
                downloadedAny = true;
                onProgress(written, recordedDuration);

                if (liveOpts.MaxDuration is { } maxDur && recordedDuration >= maxDur)
                {
                    hitMaxDuration = true;
                    break;
                }
            }

            if (hitMaxDuration || playlist.IsEnded || stopToken.IsCancellationRequested)
                break;

            if (!downloadedAny)
            {
                emptyRefreshes++;
                if (emptyRefreshes >= MaxConsecutiveEmptyRefreshes)
                    break;
            }
            else
            {
                emptyRefreshes = 0;
            }

            var pollDelay = playlist.TargetDuration > TimeSpan.Zero
                ? TimeSpan.FromMilliseconds(Math.Clamp(playlist.TargetDuration.TotalMilliseconds / 2.0, 500, 4000))
                : TimeSpan.FromSeconds(1);

            try
            {
                await Task.Delay(pollDelay, clock, stopToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!hardCancelToken.IsCancellationRequested && stopToken.IsCancellationRequested)
            {
                break;
            }
        }

        await outputStream.FlushAsync(hardCancelToken).ConfigureAwait(false);
        if (outputStream.Length == 0)
            throw new ResourceUnavailableException($"No live media segments were recorded for stream track (itag {itag}, video={isVideo}).");
    }

    private async Task<long> DownloadSegmentAsync(
        Uri url,
        string? userAgent,
        int maxRetries,
        Stream destination,
        CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (!string.IsNullOrWhiteSpace(userAgent))
                    request.Headers.TryAddWithoutValidation("User-Agent", userAgent);

                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    var before = destination.Length;
                    await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    await body.CopyToAsync(destination, token).ConfigureAwait(false);
                    return destination.Length - before;
                }

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone)
                    throw new ResourceUnavailableException($"Live segment URL expired (HTTP {(int)response.StatusCode}).");

                if (attempt >= maxRetries)
                    throw new HttpRequestException($"Live segment download failed (HTTP {(int)response.StatusCode}).");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ResourceUnavailableException)
            {
                throw;
            }
            catch when (attempt < maxRetries)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), clock, token).ConfigureAwait(false);
            }
        }
    }

    private static (LiveVideoVariant? Video, LiveAudioVariant? Audio, string Extension, bool NeedsFfmpeg, bool IsAudioOnly)
        SelectLiveTracks(LiveStreamManifest manifest, DownloadOptions options, bool hasFfmpeg)
    {
        var requestedAudioFormat = MediaSelection.NormalizeAudioFormat(options.AudioFormat);
        var isAudioOnly = options.Mode == DownloadMode.AudioOnly || requestedAudioFormat is not null;

        if (isAudioOnly)
        {
            var hlsAudio = manifest.GetBestAudioVariant(protocol: LiveStreamProtocol.Hls);
            if (hlsAudio is not null)
            {
                var ext = requestedAudioFormat ?? (hasFfmpeg ? "m4a" : "ts");
                var needsFfmpeg = requestedAudioFormat is not null || options.EmbedThumbnail || hasFfmpeg;
                if ((requestedAudioFormat is not null || options.EmbedThumbnail) && !hasFfmpeg)
                    throw new FileNotFoundException("ffmpeg is required to transcode audio or embed thumbnails in live recordings.");
                return (null, hlsAudio, ext, needsFfmpeg && hasFfmpeg, true);
            }

            // Fall back to muxed HLS variant and extract audio with ffmpeg.
            var muxedFallback = manifest.GetBestVideoVariant(maxHeight: options.MaxHeight, protocol: LiveStreamProtocol.Hls, preferMuxed: true);
            if (muxedFallback is null)
                throw new ResourceUnavailableException("No playable HLS live stream variant was found.");
            if (!hasFfmpeg)
                throw new FileNotFoundException("ffmpeg is required to extract audio-only recordings from a muxed live HLS stream.");

            return (muxedFallback, null, requestedAudioFormat ?? "m4a", true, true);
        }

        var hlsVideo = manifest.GetBestVideoVariant(
            maxHeight: options.MaxHeight,
            protocol: LiveStreamProtocol.Hls,
            preferMuxed: options.PreferMuxed || !hasFfmpeg);
        if (hlsVideo is null)
            throw new ResourceUnavailableException("No playable HLS live video variant was found.");

        LiveAudioVariant? separateAudio = null;
        if (!hlsVideo.IsMuxed && !string.IsNullOrWhiteSpace(hlsVideo.AudioGroupId))
        {
            separateAudio = manifest.GetBestAudioVariant(protocol: LiveStreamProtocol.Hls, groupId: hlsVideo.AudioGroupId)
                            ?? manifest.GetBestAudioVariant(protocol: LiveStreamProtocol.Hls);
            if (separateAudio is not null && !hasFfmpeg)
                throw new FileNotFoundException("ffmpeg is required to mux separate live video and audio HLS tracks.");
        }

        if (options.EmbedThumbnail && !hasFfmpeg)
            throw new FileNotFoundException("ffmpeg is required to embed thumbnails in live recordings.");

        var outputExt = hasFfmpeg ? "mp4" : "ts";
        return (hlsVideo, separateAudio, outputExt, hasFfmpeg, false);
    }
}
