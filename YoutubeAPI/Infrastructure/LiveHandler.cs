using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed class LiveHandler(InnerTubeSession session, LiveChatHandler chatHandler)
{
    private static readonly TimeSpan MinWaitPollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxWaitPollInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultWaitPollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultMetadataPollInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MinMetadataPollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxMetadataPollInterval = TimeSpan.FromSeconds(60);

    public async Task<LiveStatusSnapshot> GetStatusAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();

        var playerTask = PostFreshPlayerAsync(videoId, cancellationToken);
        var nextTask = PostFreshNextAsync(videoId, cancellationToken);
        await Task.WhenAll(playerTask, nextTask).ConfigureAwait(false);

        using var playerDoc = await playerTask.ConfigureAwait(false);
        using var nextDoc = await nextTask.ConfigureAwait(false);

        if (playerDoc is null && nextDoc is null)
            throw new ResourceNotFoundException($"Video '{videoId}' was not found or is unavailable.");

        var playerRoot = playerDoc?.RootElement ?? default;
        JsonElement? nextRoot = nextDoc?.RootElement;
        return VideosHandler.ParseLiveStatusSnapshot(
            videoId,
            playerRoot,
            nextRoot,
            session.Options.TimeProvider.GetUtcNow());
    }

    public async Task<LiveStatusSnapshot> WaitUntilLiveAsync(
        VideoId videoId,
        WaitUntilLiveOptions? options,
        CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();
        options ??= new WaitUntilLiveOptions();

        var clock = session.Options.TimeProvider;
        var deadline = options.Timeout is { } timeout ? clock.GetUtcNow() + timeout : (DateTimeOffset?)null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var status = await GetStatusAsync(videoId, cancellationToken).ConfigureAwait(false);
            options.Progress?.Report(status);

            if (status.State == LiveBroadcastState.Live)
                return status;

            if (status.State == LiveBroadcastState.Ended)
                throw new ResourceUnavailableException($"Live broadcast '{videoId}' has already ended.");

            if (status.State == LiveBroadcastState.None)
                throw new ResourceUnavailableException($"Video '{videoId}' is not an upcoming or active live broadcast.");

            var delay = ResolveWaitInterval(status, options, clock.GetUtcNow());
            if (deadline is { } limit)
            {
                var remaining = limit - clock.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                    throw new TimeoutException($"Timed out waiting for live broadcast '{videoId}' to start.");
                if (delay > remaining)
                    delay = remaining;
            }

            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<LiveMetadataUpdate> GetMetadataUpdateAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();
        using var doc = await session.PostInnerTubeAsync(
            "updated_metadata",
            writer => writer.WriteString("videoId", videoId.Value),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var (update, _, _) = ParseUpdatedMetadataResponse(videoId, doc.RootElement, session.Options.TimeProvider.GetUtcNow());
        return update;
    }

    public async IAsyncEnumerable<LiveMetadataUpdate> WatchMetadataUpdatesAsync(
        VideoId videoId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();

        string? continuation = null;
        var clock = session.Options.TimeProvider;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var doc = await session.PostInnerTubeAsync(
                "updated_metadata",
                writer =>
                {
                    if (string.IsNullOrWhiteSpace(continuation))
                        writer.WriteString("videoId", videoId.Value);
                    else
                        writer.WriteString("continuation", continuation);
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var (update, nextContinuation, timeout) = ParseUpdatedMetadataResponse(videoId, doc.RootElement, clock.GetUtcNow());
            yield return update;

            if (update.IsLive == false || string.IsNullOrWhiteSpace(nextContinuation))
                yield break;

            continuation = nextContinuation;
            var delay = Clamp(timeout ?? DefaultMetadataPollInterval, MinMetadataPollInterval, MaxMetadataPollInterval);
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, clock, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<LiveStreamManifest> GetStreamManifestAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();

        var manifest = await StreamManifestExtractor
            .ExtractAsync(session, videoId, enableExperimentalFastStartup: false, cancellationToken)
            .ConfigureAwait(false);

        var hlsUri = Uri.TryCreate(manifest.HlsManifestUrl, UriKind.Absolute, out var parsedHls) ? parsedHls : null;
        var dashUri = Uri.TryCreate(manifest.DashManifestUrl, UriKind.Absolute, out var parsedDash) ? parsedDash : null;

        if (!manifest.IsLive && hlsUri is null && dashUri is null)
            throw new ResourceUnavailableException($"Video '{videoId}' does not expose live HLS or DASH stream manifests.");

        var videoVariants = new List<LiveVideoVariant>();
        var audioVariants = new List<LiveAudioVariant>();
        TimeSpan? dvrWindow = null;
        TimeSpan? targetSegmentDuration = null;

        var hlsTask = hlsUri is not null
            ? TryFetchTextAsync(hlsUri, manifest.UserAgent, cancellationToken)
            : Task.FromResult<string?>(null);
        var dashTask = dashUri is not null
            ? TryFetchTextAsync(dashUri, manifest.UserAgent, cancellationToken)
            : Task.FromResult<string?>(null);

        await Task.WhenAll(hlsTask, dashTask).ConfigureAwait(false);

        var hlsText = await hlsTask.ConfigureAwait(false);
        var dashText = await dashTask.ConfigureAwait(false);

        if (hlsUri is not null && !string.IsNullOrWhiteSpace(hlsText))
        {
            var (hlsVideos, hlsAudios) = LiveManifestParser.ParseHlsMaster(hlsText, hlsUri);
            videoVariants.AddRange(hlsVideos);
            audioVariants.AddRange(hlsAudios);
        }

        if (dashUri is not null && !string.IsNullOrWhiteSpace(dashText))
        {
            var (dashVideos, dashAudios, parsedDvr, parsedSegDur) = LiveManifestParser.ParseDashMpd(dashText, dashUri);
            videoVariants.AddRange(dashVideos);
            audioVariants.AddRange(dashAudios);
            dvrWindow ??= parsedDvr;
            targetSegmentDuration ??= parsedSegDur;
        }

        // Also enrich DVR/low-latency flags from cached player details if available without extra network calls if possible.
        var isDvrEnabled = dvrWindow is { TotalSeconds: > 30 } ||
                           (hlsUri?.AbsoluteUri.Contains("/playlist_type/DVR", StringComparison.OrdinalIgnoreCase) == true);
        var isLowLatency = hlsUri?.AbsoluteUri.Contains("/source/yt_live_broadcast", StringComparison.OrdinalIgnoreCase) == true &&
                           hlsUri.AbsoluteUri.Contains("/keepalive/yes", StringComparison.OrdinalIgnoreCase);

        var result = new LiveStreamManifest(
            videoId,
            hlsUri,
            dashUri,
            videoVariants,
            audioVariants,
            manifest.ClosedCaptions,
            manifest.UserAgent,
            manifest.ExpiresAt,
            isDvrEnabled,
            dvrWindow,
            targetSegmentDuration,
            isLowLatency);

        return ModelBinding.Attach(session.Owner, result);
    }

    public async Task<LiveMediaPlaylist> GetMediaPlaylistAsync(
        Uri playlistUrl,
        string? userAgent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(playlistUrl);
        session.ThrowIfDisposed();

        var text = await FetchTextRequiredAsync(playlistUrl, userAgent, "live.playlist", cancellationToken)
            .ConfigureAwait(false);
        return LiveManifestParser.ParseHlsMediaPlaylist(text, playlistUrl);
    }

    public Task<LiveChatSession> ConnectChatAsync(VideoId videoId, LiveChatOptions? options, CancellationToken cancellationToken) =>
        chatHandler.ConnectAsync(videoId, options, expectReplay: null, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamChatAsync(VideoId videoId, LiveChatOptions? options, CancellationToken cancellationToken) =>
        chatHandler.StreamChatAsync(videoId, options, expectReplay: false, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(VideoId videoId, LiveChatOptions? options, CancellationToken cancellationToken) =>
        chatHandler.StreamChatAsync(videoId, options, expectReplay: true, cancellationToken);

    public Task<LiveChatTextMessage?> SendChatMessageAsync(VideoId videoId, string message, CancellationToken cancellationToken) =>
        chatHandler.SendMessageAsync(videoId, message, cancellationToken);

    internal static (LiveMetadataUpdate Update, string? NextContinuation, TimeSpan? Timeout) ParseUpdatedMetadataResponse(
        VideoId videoId,
        JsonElement root,
        DateTimeOffset observedAt)
    {
        long? concurrentViewers = null;
        string? viewCountText = null;
        long? likeCount = null;
        string? title = null;
        string? description = null;
        string? dateText = null;
        bool? isLive = null;

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (action.TryGetProperty("updateViewershipAction", out var viewership) &&
                    viewership.TryGetProperty("viewCount", out var vcWrapper) &&
                    vcWrapper.TryGetProperty("videoViewCountRenderer", out var vvcr))
                {
                    if (vvcr.TryGetProperty("isLive", out var ilEl) &&
                        ilEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        isLive = ilEl.GetBoolean();
                    }

                    var text = vvcr.GetText("viewCount");
                    if (!string.IsNullOrWhiteSpace(text))
                        viewCountText = text;

                    if (vvcr.TryGetProperty("originalViewCount", out var ovcEl) &&
                        long.TryParse(ovcEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ovc))
                    {
                        concurrentViewers = ovc;
                    }
                    else if (!string.IsNullOrWhiteSpace(text))
                    {
                        concurrentViewers = InnerTubeElement.ParseCount(text);
                    }
                }
                else if (action.TryGetProperty("updateTitleAction", out var titleAction))
                {
                    var t = titleAction.GetText("title");
                    if (!string.IsNullOrWhiteSpace(t))
                        title = t;
                }
                else if (action.TryGetProperty("updateDescriptionAction", out var descAction))
                {
                    var d = descAction.GetText("description");
                    if (!string.IsNullOrEmpty(d))
                        description = d;
                }
                else if (action.TryGetProperty("updateDateTextAction", out var dateAction))
                {
                    var dt = dateAction.GetText("dateText");
                    if (!string.IsNullOrWhiteSpace(dt))
                        dateText = dt;
                }
                else if (action.TryGetProperty("updateToggleButtonTextAction", out var toggleAction))
                {
                    var buttonId = toggleAction.TryGetProperty("buttonId", out var bidEl) ? bidEl.GetString() : null;
                    if (string.IsNullOrWhiteSpace(buttonId) ||
                        buttonId.Contains("LIKE", StringComparison.OrdinalIgnoreCase))
                    {
                        var defaultText = toggleAction.GetText("defaultText");
                        var toggledText = toggleAction.GetText("toggledText");
                        var parsed = InnerTubeElement.ParseCount(defaultText) ?? InnerTubeElement.ParseCount(toggledText);
                        if (parsed.HasValue)
                            likeCount = parsed;
                    }
                }
            }
        }

        string? nextContinuation = null;
        TimeSpan? timeout = null;
        if (root.TryGetProperty("continuation", out var cont) &&
            cont.TryGetProperty("timedContinuationData", out var timed))
        {
            if (timed.TryGetProperty("continuation", out var tokEl) && tokEl.ValueKind == JsonValueKind.String)
                nextContinuation = tokEl.GetString();

            if (timed.TryGetProperty("timeoutMs", out var tmEl))
            {
                if (tmEl.ValueKind == JsonValueKind.Number && tmEl.TryGetInt64(out var ms) && ms > 0)
                    timeout = TimeSpan.FromMilliseconds(ms);
                else if (tmEl.ValueKind == JsonValueKind.String &&
                         long.TryParse(tmEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMs) &&
                         parsedMs > 0)
                    timeout = TimeSpan.FromMilliseconds(parsedMs);
            }
        }

        var update = new LiveMetadataUpdate(
            videoId,
            concurrentViewers,
            viewCountText,
            likeCount,
            title,
            description,
            dateText,
            isLive,
            observedAt);

        return (update, nextContinuation, timeout);
    }

    private async Task<JsonDocument?> PostFreshPlayerAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            return await session.PostInnerTubeAsync(
                "player",
                writer =>
                {
                    writer.WriteString("videoId", videoId.Value);
                    writer.WriteBoolean("contentCheckOk", true);
                    writer.WriteBoolean("racyCheckOk", true);
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (ResourceNotFoundException) { return null; }
        catch (ResourceUnavailableException) { return null; }
    }

    private async Task<JsonDocument?> PostFreshNextAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            return await session.PostInnerTubeAsync(
                "next",
                writer => writer.WriteString("videoId", videoId.Value),
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    private async Task<string?> TryFetchTextAsync(Uri url, string? userAgent, CancellationToken cancellationToken)
    {
        try
        {
            return await FetchTextRequiredAsync(url, userAgent, "live.manifest", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string> FetchTextRequiredAsync(Uri url, string? userAgent, string operation, CancellationToken cancellationToken)
    {
        using var request = session.CreateRequest(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", userAgent ?? InnerTubeSession.DefaultUserAgent);

        using var response = await session.HttpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        var status = response.StatusCode;
        var retryAfter = response.Headers.RetryAfter?.Delta;
        throw status switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Gone => new ResourceUnavailableException(
                $"Live manifest or playlist is no longer accessible (HTTP {(int)status}). Refresh the manifest."),
            HttpStatusCode.NotFound => new ResourceNotFoundException("The requested live playlist or manifest was not found."),
            HttpStatusCode.TooManyRequests => new RateLimitedException("Live manifest requests were rate limited.", retryAfter),
            _ => new YouTubeRequestException($"Live manifest request failed (HTTP {(int)status}).", operation, status)
        };
    }

    private static TimeSpan ResolveWaitInterval(LiveStatusSnapshot status, WaitUntilLiveOptions options, DateTimeOffset utcNow)
    {
        if (options.PollInterval is { } explicitInterval)
            return explicitInterval < TimeSpan.Zero ? TimeSpan.Zero : explicitInterval;

        var suggested = status.SuggestedPollInterval ?? DefaultWaitPollInterval;
        if (status.ScheduledStartTime is { } scheduled)
        {
            var untilStart = scheduled - utcNow;
            if (untilStart > TimeSpan.FromMinutes(2))
                suggested = TimeSpan.FromSeconds(Math.Min(MaxWaitPollInterval.TotalSeconds, Math.Max(suggested.TotalSeconds, 30)));
            else if (untilStart > TimeSpan.Zero && untilStart < suggested)
                suggested = untilStart;
        }

        return Clamp(suggested, MinWaitPollInterval, MaxWaitPollInterval);
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
