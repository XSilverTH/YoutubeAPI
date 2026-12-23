using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class VideosHandler(InnerTubeSession session) : IYouTubeVideosHandler
{
    private StoryboardAssets? _storyboardAssets;

    public async Task<StoryboardManifest> GetStoryboardManifestAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        using var document = await session.GetCachedVideoPlayerDocumentAsync(videoId, cancellationToken).ConfigureAwait(false);
        var assets = LazyInitializer.EnsureInitialized(ref _storyboardAssets, () => new StoryboardAssets(session));
        var root = document.RootElement;
        var manifest = StoryboardParser.Parse(videoId, root, assets);
        if (manifest.Levels.Count > 0 || manifest.Live is not null)
            return manifest;

        var playability = root.GetPropertyOrDefault("playabilityStatus");
        var status = playability.GetPropertyOrDefault("status");
        var code = status.ValueKind == JsonValueKind.String ? status.GetString() : null;
        var message = playability.GetPropertyOrDefault("reason");
        var reason = message.ValueKind == JsonValueKind.String
            ? InnerTubeSession.Sanitize(message.GetString() ?? code ?? "") : code;
        if (code == "LOGIN_REQUIRED")
        {
            if (session.Options.Authentication is not null)
                throw new AuthenticationExpiredException(reason ?? "This video requires login.");
            throw new AuthenticationRequiredException(reason ?? "This video requires login.");
        }

        // Some player responses omit storyboards that are present in the initial watch page response.
        using var watch = await session.GetWatchPlayerDocumentAsync(videoId, cancellationToken).ConfigureAwait(false);
        if (watch is not null)
        {
            var watchManifest = StoryboardParser.Parse(videoId, watch.RootElement, assets);
            if (watchManifest.Levels.Count > 0 || watchManifest.Live is not null)
                return watchManifest;
        }

        if (code is not (null or "OK"))
            throw new ResourceUnavailableException($"Video '{videoId}' is unavailable: {reason}");
        return manifest;
    }

    [GeneratedRegex("\"captionTracks\"\\s*:\\s*(\\[[^\\]]+\\])")]
    private static partial Regex CaptionTracksRegex();
    public async Task<Video> GetAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            var playerTask = FetchPlayerDataAsync(videoId, cancellationToken);
            var nextTask = FetchNextAsync(videoId, cancellationToken, includeReplayHeatmap: true);

            await Task.WhenAll(playerTask, nextTask).ConfigureAwait(false);

            var playerData = await playerTask.ConfigureAwait(false);
            var nextData = await nextTask.ConfigureAwait(false);

            if (playerData == null && nextData == null)
                throw new ResourceNotFoundException($"Video '{videoId}' was not found or is unavailable.");

            var title = playerData?.Title ?? nextData?.Title;
            if (string.IsNullOrWhiteSpace(title))
            {
                if (playerData?.PlayabilityStatus is { } status &&
                    !string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(status, "LOGIN_REQUIRED", StringComparison.OrdinalIgnoreCase))
                    {
                        if (session.Options.Authentication != null)
                            throw new AuthenticationExpiredException(
                                playerData.PlayabilityReason ?? "This video requires login.");
                        throw new AuthenticationRequiredException(
                            playerData.PlayabilityReason ?? "This video requires login.");
                    }

                    throw new ResourceUnavailableException(
                        $"Video '{videoId}' is unavailable: {InnerTubeSession.Sanitize(playerData.PlayabilityReason ?? status)}");
                }

                throw new ResourceNotFoundException($"Video '{videoId}' was not found or is unavailable.");
            }

            var channelId = playerData?.ChannelId ?? nextData?.ChannelId ?? new ChannelId("UC0000000000000000000000");
            var hasCollaborators = nextData?.Channels is { Count: > 1 };
            var channelTitle = hasCollaborators && !string.IsNullOrWhiteSpace(nextData?.ChannelTitle)
                ? nextData.ChannelTitle
                : playerData?.ChannelTitle ?? nextData?.ChannelTitle ?? "Unknown";
            var channelUrl = playerData?.ChannelUrl ??
                             (!string.IsNullOrWhiteSpace(channelId.Value)
                                 ? new Uri($"https://www.youtube.com/channel/{channelId}")
                                 : new Uri("https://www.youtube.com"));

            var channelSummary = new ChannelSummary(
                channelId,
                channelTitle,
                nextData?.ChannelHandle,
                channelUrl,
                nextData?.ChannelThumbnails ?? [],
                nextData?.IsVerified ?? false,
                nextData?.SubscriberCount);

            IReadOnlyList<ChannelSummary> channels = nextData?.Channels is { Count: > 0 } collabChannels
                ? collabChannels
                : channelId.Value != "UC0000000000000000000000"
                    ? [channelSummary]
                    : [];

            var thumbs = new List<Thumbnail>();
            if (playerData?.Thumbnails != null && playerData.Thumbnails.Count > 0)
                thumbs.AddRange(playerData.Thumbnails);
            if (thumbs.Count == 0 && nextData?.Thumbnails != null && nextData.Thumbnails.Count > 0)
                thumbs.AddRange(nextData.Thumbnails);
            if (thumbs.Count == 0)
                thumbs.Add(new Thumbnail(new Uri($"https://i.ytimg.com/vi/{videoId}/hqdefault.jpg"), 480, 360));

            var stats = new VideoStatistics(
                playerData?.ViewCount ?? nextData?.ViewCount,
                playerData?.LikeCount ?? nextData?.LikeCount,
                nextData?.CommentCount);

            var duration = playerData?.Duration ?? nextData?.Duration;
            var keywords = playerData?.Keywords ?? nextData?.Keywords ?? [];

            var isShort = (nextData?.IsShort == true) ||
                          (duration is { TotalSeconds: > 0 and <= 60 } &&
                           (title.Contains("#shorts", StringComparison.OrdinalIgnoreCase) ||
                            title.Contains("#short", StringComparison.OrdinalIgnoreCase) ||
                            keywords.Any(k => k.Contains("shorts", StringComparison.OrdinalIgnoreCase))));

            var description = playerData?.Description ?? nextData?.Description ?? string.Empty;
            var uploadDate = playerData?.UploadDate ?? nextData?.UploadDate;
            var liveDetails = BuildLiveBroadcastDetails(playerData, nextData, session.Options.TimeProvider.GetUtcNow());
            var liveState = liveDetails?.State ?? LiveBroadcastState.None;

            var structuredMetadata = new VideoStructuredMetadata(
                playerData?.Category ?? nextData?.Category,
                nextData?.Hashtags ?? [],
                nextData?.Games ?? [],
                nextData?.Music ?? [],
                playerData?.IsFamilySafe,
                playerData?.IsUnlisted);

            var interactivity = VideoInteractivityParser.Merge(playerData?.Interactivity, nextData?.Interactivity);
            VideoSuggestions? cachedSuggestions = nextData is not null
                ? new VideoSuggestions
                {
                    VideoId = videoId,
                    Autoplay = nextData.Autoplay,
                    EndScreen = interactivity.EndScreen,
                    Cards = interactivity.Cards,
                    FeaturedPromotions = playerData?.FeaturedPromotions ?? [],
                    AfterVideo = nextData.AfterVideo,
                    Sidebar = nextData.Sidebar,
                    LinkedVideo = nextData.LinkedVideo
                }
                : null;

            var video = new Video(
                videoId,
                title,
                channelSummary,
                duration,
                new Uri($"https://www.youtube.com/watch?v={videoId}"),
                thumbs,
                nextData?.PublishedText,
                playerData?.PublishedAt ?? nextData?.PublishedAt,
                isShort,
                stats,
                description,
                keywords,
                uploadDate,
                liveState)
            {
                Channels = channels,
                PlaybackProgress = nextData?.PlaybackProgress,
                StructuredMetadata = structuredMetadata,
                Chapters = nextData?.Chapters ?? [],
                Interactivity = interactivity,
                LiveDetails = liveDetails,
                ReplayHeatmap = nextData?.ReplayHeatmap,
                HypeBadge = nextData?.HypeBadge,
                HasReplayHeatmapResult = new(nextData is not null),
                Tracking = new(playerData?.PlaybackTracking),
                CachedSuggestions = new(cachedSuggestions)
            };

            return ModelBinding.Attach(session.Owner, video);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}", "video.get", null, ex);
        }
    }

    public async Task<VideoSuggestions> GetSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            var playerTask = FetchPlayerDocAsync(videoId, cancellationToken);
            var nextTask = session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken);

            JsonDocument? playerDoc = null;
            JsonDocument? nextDoc = null;
            try
            {
                await Task.WhenAll((Task)playerTask, nextTask).ConfigureAwait(false);
                playerDoc = await playerTask.ConfigureAwait(false);
                nextDoc = await nextTask.ConfigureAwait(false);

                ValidateNextRoot(nextDoc.RootElement, videoId);

                var suggestions = VideoSuggestionsParser.Parse(
                    videoId,
                    playerDoc?.RootElement,
                    nextDoc.RootElement);

                var hasSuggestions = suggestions.Autoplay is not null ||
                                     suggestions.EndScreen is not null ||
                                     suggestions.Cards is not null ||
                                     suggestions.FeaturedPromotions.Count > 0 ||
                                     suggestions.AfterVideo is not null ||
                                     suggestions.Sidebar.Items.Count > 0 ||
                                     suggestions.LinkedVideo is not null;

                if (!hasSuggestions && playerDoc is not null)
                {
                    var playability = playerDoc.RootElement.GetPropertyOrDefault("playabilityStatus");
                    var status = playability.GetPropertyOrDefault("status").ValueKind == JsonValueKind.String
                        ? playability.GetPropertyOrDefault("status").GetString()
                        : null;
                    if (!string.IsNullOrEmpty(status) && !string.Equals(status, "OK", StringComparison.OrdinalIgnoreCase))
                    {
                        var reason = playability.GetText("reason");
                        if (string.Equals(status, "LOGIN_REQUIRED", StringComparison.OrdinalIgnoreCase))
                        {
                            if (session.Options.Authentication is not null)
                                throw new AuthenticationExpiredException(
                                    string.IsNullOrWhiteSpace(reason) ? "This video requires login." : reason);
                            throw new AuthenticationRequiredException(
                                string.IsNullOrWhiteSpace(reason) ? "This video requires login." : reason);
                        }

                        var sanitizedReason = InnerTubeSession.Sanitize(string.IsNullOrWhiteSpace(reason) ? status : reason);
                        throw new ResourceUnavailableException($"Video '{videoId}' is unavailable: {sanitizedReason}");
                    }
                }

                return ModelBinding.Attach(session.Owner, suggestions);
            }
            finally
            {
                playerDoc?.Dispose();
                nextDoc?.Dispose();
                if (playerTask.IsCompletedSuccessfully && playerDoc is null)
                    playerTask.Result?.Dispose();
                if (nextTask.IsCompletedSuccessfully && nextDoc is null)
                    nextTask.Result.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load suggestions for video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.suggestions", null, ex);
        }
    }

    public async Task<AutoplaySuggestion?> GetAutoplayAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            using var nextDoc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
                .ConfigureAwait(false);
            ValidateNextRoot(nextDoc.RootElement, videoId);
            var autoplay = VideoSuggestionsParser.ParseAutoplay(nextDoc.RootElement, videoId);
            return autoplay is null ? null : ModelBinding.Attach(session.Owner, autoplay);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load autoplay suggestion for video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.autoplay", null, ex);
        }
    }

    public async Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(
        VideoId videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var nextDoc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
                .ConfigureAwait(false);
            ValidateNextRoot(nextDoc.RootElement, videoId);
            var afterVideo = VideoSuggestionsParser.ParseAfterVideo(nextDoc.RootElement);
            return afterVideo is null ? null : ModelBinding.Attach(session.Owner, afterVideo);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load post-video suggestions for video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.afterVideo", null, ex);
        }
    }

    public async Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        VideoId videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var nextDoc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
                .ConfigureAwait(false);
            ValidateNextRoot(nextDoc.RootElement, videoId);
            var sidebar = VideoSuggestionsParser.ParseSidebar(nextDoc.RootElement, videoId);
            return ModelBinding.AttachPage(
                session.Owner,
                new Page<VideoSuggestionItem, RelatedSuggestionsContinuation>(sidebar.Items, sidebar.Next));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load sidebar suggestions for video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.related", null, ex);
        }
    }

    public async Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionFilter filter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var target = filter.Target.Value;
        if (string.IsNullOrWhiteSpace(target.ContinuationToken))
        {
            if (string.IsNullOrWhiteSpace(target.VideoId.Value))
                throw new InvalidOperationException(
                    "This suggestion filter is not associated with a fetched video. Fetch suggestions first and pass one of its filters.");
            return await GetRelatedPageAsync(target.VideoId, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var doc = await session.PostInnerTubeAsync(
                "next",
                writer => writer.WriteString("continuation", target.ContinuationToken),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            ValidateNextRoot(doc.RootElement, target.VideoId);
            var page = VideoSuggestionsParser.ParseSidebarContinuation(
                doc.RootElement,
                string.IsNullOrWhiteSpace(target.VideoId.Value) ? null : target.VideoId.Value,
                filter.Title);
            return ModelBinding.AttachPage(session.Owner, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load filtered sidebar suggestions '{filter.Title}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.related", null, ex);
        }
    }

    public async Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        try
        {
            using var doc = await session.PostInnerTubeAsync(
                "next",
                writer => writer.WriteString("continuation", continuation.Token),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || doc.RootElement.TryGetProperty("error", out _))
                throw new YouTubeProtocolException("Unexpected watch continuation response.");
            var page = VideoSuggestionsParser.ParseSidebarContinuation(
                doc.RootElement,
                continuation.VideoId,
                continuation.FilterTitle);
            return ModelBinding.AttachPage(session.Owner, page);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load next sidebar suggestions page: {InnerTubeSession.Sanitize(ex.Message)}",
                "video.related", null, ex);
        }
    }

    private static void ValidateNextRoot(JsonElement root, VideoId videoId)
    {
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _))
            throw new YouTubeProtocolException($"Unexpected watch response for video '{videoId}'.");
    }

    public async Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        using var doc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken).ConfigureAwait(false);
        return ReadReplayHeatmap(doc.RootElement, videoId);
    }

    private static VideoReplayHeatmap? ReadReplayHeatmap(JsonElement root, VideoId videoId)
    {
        if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("error", out _))
            throw new YouTubeProtocolException($"Unexpected watch response for video '{videoId}'.");

        return ReplayHeatmapParser.Parse(root, videoId);
    }

    public async Task<StreamManifest> GetStreamManifestAsync(
        VideoId videoId, bool enableExperimentalFastStartup, CancellationToken cancellationToken)
    {
        try
        {
            return await StreamManifestExtractor.ExtractAsync(session, videoId, enableExperimentalFastStartup, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to resolve streams for video '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "video.streams", null, ex);
        }
    }

    public async Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(VideoId videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            var nextTask = FetchNextAsync(videoId, cancellationToken);
            var playerTask = FetchPlaybackProgressCoreAsync(videoId, cancellationToken);
            await Task.WhenAll(nextTask, playerTask).ConfigureAwait(false);

            return MergePlaybackProgress(
                await playerTask.ConfigureAwait(false),
                (await nextTask.ConfigureAwait(false))?.PlaybackProgress);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load playback progress for '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "playback.progress", null, ex);
        }
    }

    private static VideoPlaybackProgress? MergePlaybackProgress(
        VideoPlaybackProgress? primary,
        VideoPlaybackProgress? secondary)
    {
        if (primary == null)
            return secondary;
        if (secondary == null)
            return primary;

        return new VideoPlaybackProgress(
            primary.WatchedFraction ?? secondary.WatchedFraction,
            primary.ResumePosition ?? secondary.ResumePosition,
            primary.IsCompleted || secondary.IsCompleted);
    }

    private async Task<VideoPlaybackProgress?> FetchPlaybackProgressCoreAsync(VideoId videoId,
        CancellationToken cancellationToken)
    {
        using var playerDoc = await FetchPlayerDocAsync(videoId, cancellationToken).ConfigureAwait(false);
        if (playerDoc == null)
            return null;

        var overlays = InnerTubeElement.ParsePlaybackProgress(
            playerDoc.RootElement.GetPropertyOrDefault("playerOverlays"));
        var endpoint = InnerTubeElement.ParsePlaybackProgress(
            playerDoc.RootElement.GetPropertyOrDefault("currentVideoEndpoint"));
        return MergePlaybackProgress(overlays, endpoint);
    }

    public async Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(VideoId videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var playerDoc = await FetchPlayerDocAsync(videoId, cancellationToken).ConfigureAwait(false);
            if (playerDoc != null)
            {
                var tracks = ParseCaptionTracks(playerDoc.RootElement);
                if (tracks.Count > 0)
                    return tracks;
            }

            using var watchDoc = await FetchWatchHtmlCaptionsDocAsync(videoId, cancellationToken).ConfigureAwait(false);
            if (watchDoc != null)
            {
                var tracks = ParseCaptionTracks(watchDoc.RootElement);
                if (tracks.Count > 0)
                    return tracks;
            }

            return [];
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load transcript tracks for '{videoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "transcripts.list", null, ex);
        }
    }

    public async Task<Transcript> GetTranscriptAsync(VideoId videoId, TranscriptTrackId trackId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var playerDoc = await FetchPlayerDocAsync(videoId, cancellationToken).ConfigureAwait(false);
            if (playerDoc != null)
            {
                var directTrack = FindCaptionTrackElement(playerDoc.RootElement, trackId.Value);
                if (directTrack.HasValue && TryGetCaptionTrackBaseUrl(directTrack.Value, out var baseUrl, out var track))
                {
                    var cues = await FetchCuesFromBaseUrlAsync(baseUrl, cancellationToken).ConfigureAwait(false);
                    return new Transcript(videoId, track, cues);
                }
            }

            using var watchDoc = await FetchWatchHtmlCaptionsDocAsync(videoId, cancellationToken).ConfigureAwait(false);
            if (watchDoc != null)
            {
                var watchTrack = FindCaptionTrackElement(watchDoc.RootElement, trackId.Value);
                if (watchTrack.HasValue && TryGetCaptionTrackBaseUrl(watchTrack.Value, out var baseUrl, out var track))
                {
                    var cues = await FetchCuesFromBaseUrlAsync(baseUrl, cancellationToken).ConfigureAwait(false);
                    return new Transcript(videoId, track, cues);
                }
            }

            throw new ResourceNotFoundException(
                $"Transcript track '{trackId}' was not found for video '{videoId}'.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new YouTubeRequestException(
                $"Failed to load transcript for '{videoId}' track '{trackId}': {InnerTubeSession.Sanitize(ex.Message)}",
                "transcript.get", null, ex);
        }
    }

    private static bool TryGetCaptionTrackBaseUrl(JsonElement trackElement, out string baseUrl, out TranscriptTrack track)
    {
        baseUrl = trackElement.TryGetProperty("baseUrl", out var bu) ? bu.GetString() ?? "" : "";
        if (string.IsNullOrEmpty(baseUrl))
        {
            track = null!;
            return false;
        }

        var vssId = trackElement.TryGetProperty("vssId", out var vi) ? vi.GetString() : null;
        var langCode = trackElement.TryGetProperty("languageCode", out var lc) ? lc.GetString() ?? "" : "";
        var displayName = trackElement.GetText("name");
        var kind = trackElement.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
        var isAuto = kind.Equals("asr", StringComparison.OrdinalIgnoreCase) ||
                     vssId?.StartsWith("a.", StringComparison.OrdinalIgnoreCase) == true;

        var idValue = !string.IsNullOrEmpty(vssId) ? vssId : langCode;
        if (!TranscriptTrackId.TryParse(idValue, out var trackId))
            trackId = new TranscriptTrackId("default");

        track = new TranscriptTrack(trackId, langCode, displayName, isAuto);
        return true;
    }

    private async Task<PlayerVideoData?> FetchPlayerDataAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        using var playerDoc = await FetchPlayerDocAsync(videoId, cancellationToken).ConfigureAwait(false);
        return playerDoc == null ? null : ParsePlayerResponse(playerDoc.RootElement, session.Options.TimeProvider.GetUtcNow());
    }

    private async Task<NextVideoData?> FetchNextAsync(
        VideoId videoId, CancellationToken cancellationToken, bool includeReplayHeatmap = false)
    {
        try
        {
            using var doc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
                .ConfigureAwait(false);

            var data = ParseNextResponse(doc.RootElement, videoId);
            if (includeReplayHeatmap)
                data.ReplayHeatmap = ReadReplayHeatmap(doc.RootElement, videoId);
            return data;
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

    internal static YoutubeAPI.Models.Hype.HypeBadge? ParseHypeBadge(JsonElement primary)
    {
        var link = primary.GetPropertyOrDefault("superTitleLink");
        var runs = link.GetPropertyOrDefault("runs");
        if (runs.ValueKind != JsonValueKind.Array) return null;
        foreach (var run in runs.EnumerateArray())
            if (IsHypeLink(run) && HypeBadgeParser.ParseLabel(run.GetText("text")) is { } badge)
                return badge;
        return null;
    }

    private static bool IsHypeLink(JsonElement run) =>
        run.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata").GetText("url") == "/feed/hype";

    private static NextVideoData ParseNextResponse(JsonElement root, VideoId videoId)
    {
        var overlays = root.GetPropertyOrDefault("playerOverlays");
        var progressFromOverlays = InnerTubeElement.ParsePlaybackProgress(overlays);
        var progressFromEndpoint = InnerTubeElement.ParsePlaybackProgress(
            root.GetPropertyOrDefault("currentVideoEndpoint"));
        var currentEndpoint = root.GetPropertyOrDefault("currentVideoEndpoint");
        var isShort = IsShortEndpoint(currentEndpoint) ||
                      root.TryGetProperty("reelWatchEndpoint", out _) ||
                      overlays.GetPropertyOrDefault("reelPlayerOverlayRenderer").ValueKind == JsonValueKind.Object ||
                      overlays.GetPropertyOrDefault("reelPlayerHeaderRenderer").ValueKind == JsonValueKind.Object;
        var afterVideo = VideoSuggestionsParser.ParseAfterVideo(root);
        var sidebar = VideoSuggestionsParser.ParseSidebar(root, videoId, out var legacyAutoplay);
        var autoplay = VideoSuggestionsParser.ParseAutoplay(root, sidebar, afterVideo, legacyAutoplay);
        var linkedVideo = VideoSuggestionsParser.ParseLinkedVideo(root);
        var data = new NextVideoData
        {
            PlaybackProgress = MergePlaybackProgress(progressFromOverlays, progressFromEndpoint),
            IsShort = isShort,
            Interactivity = VideoInteractivityParser.Parse(root, watchNext: true),
            AfterVideo = afterVideo,
            Sidebar = sidebar,
            Autoplay = autoplay,
            LinkedVideo = linkedVideo
        };

        if (root.TryGetProperty("contents", out var contents) &&
            contents.TryGetProperty("twoColumnWatchNextResults", out var watchNext) &&
            watchNext.TryGetProperty("results", out var results) &&
            results.TryGetProperty("results", out var innerResults) &&
            innerResults.TryGetProperty("contents", out var resultItems) &&
            resultItems.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in resultItems.EnumerateArray())
                if (item.TryGetProperty("videoPrimaryInfoRenderer", out var primary))
                {
                    data.Title = primary.GetText("title");
                    data.HypeBadge = ParseHypeBadge(primary);
                    var viewText = primary.GetText("viewCount");
                    data.ViewCount = InnerTubeElement.ParseCount(viewText);
                    if (primary.TryGetProperty("viewCount", out var vcProp) &&
                        vcProp.TryGetProperty("videoViewCountRenderer", out var vvcr))
                    {
                        var isLiveView = vvcr.TryGetProperty("isLive", out var ilEl) && ilEl.ValueKind == JsonValueKind.True;
                        if (isLiveView)
                        {
                            data.LiveState = LiveBroadcastState.Live;
                            if (vvcr.TryGetProperty("originalViewCount", out var ovcEl) &&
                                long.TryParse(ovcEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ovc))
                            {
                                data.ConcurrentViewers = ovc;
                            }
                            else
                            {
                                data.ConcurrentViewers = InnerTubeElement.ParseCount(vvcr.GetText("viewCount"));
                            }
                        }
                        else if (viewText.Contains("waiting", StringComparison.OrdinalIgnoreCase))
                        {
                            data.LiveState = LiveBroadcastState.Upcoming;
                            data.ConcurrentViewers = InnerTubeElement.ParseCount(viewText);
                        }
                    }

                    var relDate = primary.GetText("dateText");
                    data.PublishedText = relDate;
                    data.PublishedAt = InnerTubeElement.ParseRelativeDate(relDate);
                    if (!string.IsNullOrWhiteSpace(relDate))
                    {
                        if (relDate.Contains("Premiere", StringComparison.OrdinalIgnoreCase))
                            data.IsPremiere = true;
                        if (data.LiveState == LiveBroadcastState.None)
                        {
                            if (relDate.StartsWith("Started streaming", StringComparison.OrdinalIgnoreCase))
                                data.LiveState = LiveBroadcastState.Live;
                            else if (relDate.StartsWith("Scheduled for", StringComparison.OrdinalIgnoreCase) ||
                                     relDate.StartsWith("Premieres", StringComparison.OrdinalIgnoreCase))
                                data.LiveState = LiveBroadcastState.Upcoming;
                            else if (relDate.StartsWith("Streamed", StringComparison.OrdinalIgnoreCase))
                                data.LiveState = LiveBroadcastState.Ended;
                        }
                    }
                    ParseSuperTitleHashtags(primary, data.Hashtags);
                }
                else if (item.TryGetProperty("videoSecondaryInfoRenderer", out var secondary))
                {
                    if (secondary.TryGetProperty("owner", out var owner) &&
                        owner.TryGetProperty("videoOwnerRenderer", out var vor))
                    {
                        data.ChannelTitle = vor.GetText("title");
                        if (string.IsNullOrWhiteSpace(data.ChannelTitle))
                            data.ChannelTitle = vor.GetText("attributedTitle");
                        var subText = vor.GetText("subscriberCountText");
                        data.SubscriberCount = InnerTubeElement.ParseCount(subText);
                        data.ChannelThumbnails = vor.GetThumbnails("thumbnail");
                        data.IsVerified = vor.IsVerified();

                        var collaborators = vor.ParseCollaboratorChannels();
                        if (collaborators.Count > 0)
                            data.Channels = collaborators;

                        if (vor.TryGetProperty("navigationEndpoint", out var nav) &&
                            nav.TryGetProperty("browseEndpoint", out var be) &&
                            be.TryGetProperty("browseId", out var bid) &&
                            ChannelId.TryParse(bid.GetString(), out var cid))
                        {
                            data.ChannelId = cid;
                        }
                        else if (collaborators.Count > 0)
                        {
                            data.ChannelId = collaborators[0].Id;
                        }
                        else if (vor.FindBrowseId() is { } foundId && ChannelId.TryParse(foundId, out var parsedCid))
                        {
                            data.ChannelId = parsedCid;
                        }
                    }
                    var desc = secondary.GetText("description");
                    if (string.IsNullOrEmpty(desc)) desc = secondary.GetText("attributedDescription");
                    data.Description = desc;
                }
        }

        ParseLiveChatMetadataFromNext(root, data);
        ParseStructuredDescriptionPanels(root, data);
        ParseChapters(root, data);
        return data;
    }

    private static void ParseLiveChatMetadataFromNext(JsonElement root, NextVideoData data)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnWatchNextResults", out var watchNext) ||
            !watchNext.TryGetProperty("conversationBar", out var conversationBar) ||
            !conversationBar.TryGetProperty("liveChatRenderer", out var lcr) ||
            lcr.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var isReplay = lcr.TryGetProperty("isReplay", out var replayEl) && replayEl.ValueKind == JsonValueKind.True;
        var hasContinuation = lcr.TryGetProperty("continuations", out var conts) &&
                              conts.ValueKind == JsonValueKind.Array &&
                              conts.GetArrayLength() > 0;
        if (!hasContinuation)
            return;

        if (isReplay)
            data.HasLiveChatReplay = true;
        else
            data.HasLiveChat = true;
    }

    private static bool IsShortEndpoint(JsonElement endpoint)
    {
        if (endpoint.ValueKind != JsonValueKind.Object)
            return false;

        if (endpoint.TryGetProperty("reelWatchEndpoint", out _))
            return true;

        if (endpoint.TryGetProperty("commandMetadata", out var cmdMeta) &&
            cmdMeta.TryGetProperty("webCommandMetadata", out var webCmd))
        {
            if (webCmd.TryGetProperty("url", out var urlEl) &&
                urlEl.GetString() is { } url &&
                url.Contains("/shorts/", StringComparison.OrdinalIgnoreCase))
                return true;

            if (webCmd.TryGetProperty("webPageType", out var wptEl) &&
                wptEl.GetString() is { } wpt &&
                wpt.Contains("SHORTS", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (endpoint.TryGetProperty("url", out var directUrl) &&
            directUrl.GetString() is { } dUrl &&
            dUrl.Contains("/shorts/", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private async Task<JsonDocument?> FetchPlayerDocAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        try
        {
            return await session.GetCachedVideoPlayerDocumentAsync(videoId, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ResourceNotFoundException)
        {
            return null;
        }
        catch (ResourceUnavailableException)
        {
            return null;
        }
    }

    private static List<TranscriptTrack> ParseCaptionTracks(JsonElement root)
    {
        var tracks = root;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("captions", out var captions) &&
                captions.TryGetProperty("playerCaptionsTracklistRenderer", out var pctr) &&
                pctr.TryGetProperty("captionTracks", out var ct))
            {
                tracks = ct;
            }
            else if (root.TryGetProperty("captionTracks", out var directCt))
            {
                tracks = directCt;
            }
            else
            {
                return [];
            }
        }

        if (tracks.ValueKind != JsonValueKind.Array) return [];

        var list = new List<TranscriptTrack>();
        foreach (var track in tracks.EnumerateArray())
        {
            var vssId = track.TryGetProperty("vssId", out var vi) ? vi.GetString() : null;
            var langCode = track.TryGetProperty("languageCode", out var lc) ? lc.GetString() : null;
            var name = track.GetText("name");
            var kind = track.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            var isAuto = kind.Equals("asr", StringComparison.OrdinalIgnoreCase) ||
                         vssId?.StartsWith("a.", StringComparison.OrdinalIgnoreCase) == true;

            var idValue = !string.IsNullOrEmpty(vssId) ? vssId : langCode ?? "default";
            if (TranscriptTrackId.TryParse(idValue, out var trackId))
                list.Add(new TranscriptTrack(trackId, langCode ?? "en", name, isAuto));
        }

        return list;
    }

    private static JsonElement? FindCaptionTrackElement(JsonElement root, string trackIdValue)
    {
        var tracks = root;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("captions", out var captions) &&
                captions.TryGetProperty("playerCaptionsTracklistRenderer", out var pctr) &&
                pctr.TryGetProperty("captionTracks", out var ct))
            {
                tracks = ct;
            }
            else if (root.TryGetProperty("captionTracks", out var directCt))
            {
                tracks = directCt;
            }
            else
            {
                return null;
            }
        }

        if (tracks.ValueKind != JsonValueKind.Array) return null;

        foreach (var track in tracks.EnumerateArray())
        {
            var vssId = track.TryGetProperty("vssId", out var vi) ? vi.GetString() : null;
            var langCode = track.TryGetProperty("languageCode", out var lc) ? lc.GetString() : null;

            if (string.Equals(vssId, trackIdValue, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(langCode, trackIdValue, StringComparison.OrdinalIgnoreCase))
                return track;
        }

        foreach (var track in tracks.EnumerateArray())
        {
            var vssId = track.TryGetProperty("vssId", out var vi) ? vi.GetString() : null;
            var langCode = track.TryGetProperty("languageCode", out var lc) ? lc.GetString() : null;

            if (langCode?.StartsWith(trackIdValue, StringComparison.OrdinalIgnoreCase) == true ||
                vssId?.EndsWith(trackIdValue, StringComparison.OrdinalIgnoreCase) == true)
                return track;
        }

        return null;
    }

    private async Task<JsonDocument?> FetchWatchHtmlCaptionsDocAsync(VideoId videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = session.CreateRequest(HttpMethod.Get,
                $"https://www.youtube.com/watch?v={videoId}&bpctr=9999999999&hl={session.Options.Language}");
            request.Headers.UserAgent.ParseAdd(InnerTubeSession.DefaultUserAgent);

            using var response = await session.HttpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return null;

            var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var match = CaptionTracksRegex().Match(html);
            if (!match.Success)
                return null;

            return JsonDocument.Parse(match.Groups[1].Value);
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

    private async Task<IReadOnlyList<TranscriptCue>> FetchCuesFromBaseUrlAsync(string baseUrl,
        CancellationToken cancellationToken)
    {
        var list = new List<TranscriptCue>();
        Exception? lastException = null;

        // Try JSON3 format first.
        var jsonUrl = baseUrl.Contains('?') ? $"{baseUrl}&fmt=json3" : $"{baseUrl}?fmt=json3";
        try
        {
            using var req = session.CreateRequest(HttpMethod.Get, jsonUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", InnerTubeSession.DefaultUserAgent);
            using var res = await session.HttpClient
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
            {
                await using var stream = await res.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var jsonDoc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (jsonDoc.RootElement.TryGetProperty("events", out var events) &&
                    events.ValueKind == JsonValueKind.Array)
                {
                    foreach (var evt in events.EnumerateArray())
                        if (evt.TryGetProperty("segs", out var segs) && segs.ValueKind == JsonValueKind.Array)
                        {
                            var sb = new StringBuilder();
                            foreach (var seg in segs.EnumerateArray())
                                if (seg.TryGetProperty("utf8", out var u))
                                    sb.Append(u.GetString());

                            var text = sb.ToString();
                            if (string.IsNullOrWhiteSpace(text)) continue;
                            var startMs = evt.TryGetProperty("tStartMs", out var st) && st.TryGetInt64(out var stVal)
                                ? stVal
                                : 0;
                            var durMs = evt.TryGetProperty("dDurationMs", out var dur) &&
                                        dur.TryGetInt64(out var durVal)
                                ? durVal
                                : 0;
                            list.Add(new TranscriptCue(text.Trim(), TimeSpan.FromMilliseconds(startMs),
                                TimeSpan.FromMilliseconds(durMs)));
                        }

                    return list;
                }
            }
            else
            {
                lastException = new HttpRequestException($"Transcript request returned HTTP {(int)res.StatusCode}.");
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            lastException = ex;
        }

        // XML fallback.
        try
        {
            using var req = session.CreateRequest(HttpMethod.Get, baseUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", InnerTubeSession.DefaultUserAgent);
            using var res = await session.HttpClient
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (res.IsSuccessStatusCode)
            {
                var xml = await res.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var xdoc = XDocument.Parse(xml);
                foreach (var el in xdoc.Descendants("text"))
                {
                    var text = WebUtility.HtmlDecode(el.Value);
                    var startSec = double.TryParse(el.Attribute("start")?.Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var s) ? s : 0;
                    var durSec = double.TryParse(el.Attribute("dur")?.Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var d) ? d : 0;
                    list.Add(new TranscriptCue(text.Trim(), TimeSpan.FromSeconds(startSec),
                        TimeSpan.FromSeconds(durSec)));
                }

                return list;
            }

            lastException = new HttpRequestException($"Transcript request returned HTTP {(int)res.StatusCode}.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            lastException = ex;
        }

        throw new YouTubeRequestException(
            "Failed to retrieve transcript captions.", "transcript.captions", null, lastException);
    }

    private sealed class NextVideoData
    {
        public string? Title { get; set; }
        public string? Description { get; set; }
        public ChannelId? ChannelId { get; set; }
        public string? ChannelTitle { get; set; }
        public string? ChannelHandle { get; set; }
        public IReadOnlyList<Thumbnail>? ChannelThumbnails { get; set; }
        public IReadOnlyList<ChannelSummary>? Channels { get; set; }
        public bool IsVerified { get; set; }
        public long? SubscriberCount { get; set; }
        public TimeSpan? Duration { get; set; }
        public IReadOnlyList<Thumbnail>? Thumbnails { get; set; }
        public string? PublishedText { get; set; }
        public DateTimeOffset? PublishedAt { get; set; }
        public DateOnly? UploadDate { get; set; }
        public long? ViewCount { get; set; }
        public long? LikeCount { get; set; }
        public long? CommentCount { get; set; }
        public IReadOnlyList<string>? Keywords { get; set; }
        public VideoPlaybackProgress? PlaybackProgress { get; set; }
        public LiveBroadcastState LiveState { get; set; } = LiveBroadcastState.None;
        public bool IsPremiere { get; set; }
        public long? ConcurrentViewers { get; set; }
        public bool HasLiveChat { get; set; }
        public bool HasLiveChatReplay { get; set; }
        public bool IsShort { get; set; }
        public string? Category { get; set; }
        public List<string> Hashtags { get; } = [];
        public List<VideoAttributeItem> Games { get; } = [];
        public List<VideoAttributeItem> Music { get; } = [];
        public List<VideoChapter> Chapters { get; } = [];
        public VideoInteractivity? Interactivity { get; init; }
        public AutoplaySuggestion? Autoplay { get; init; }
        public PostVideoSuggestions? AfterVideo { get; init; }
        public SidebarSuggestions Sidebar { get; init; } = SidebarSuggestions.Empty;
        public RelatedVideoLink? LinkedVideo { get; init; }
        public VideoReplayHeatmap? ReplayHeatmap { get; set; }
        public YoutubeAPI.Models.Hype.HypeBadge? HypeBadge { get; set; }
    }

    private static void ParseSuperTitleHashtags(JsonElement primary, List<string> hashtags)
    {
        if (!primary.TryGetProperty("superTitleLink", out var stl) ||
            !stl.TryGetProperty("runs", out var runs) ||
            runs.ValueKind != JsonValueKind.Array)
            return;

        foreach (var run in runs.EnumerateArray())
        {
            var text = run.GetPropertyOrDefault("text") is { ValueKind: JsonValueKind.String } value
                ? value.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(text) || !text.StartsWith('#') || IsHypeLink(run))
                continue;
            var tag = text.TrimStart('#').Trim();
            if (!string.IsNullOrWhiteSpace(tag) &&
                !hashtags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                hashtags.Add(tag);
        }
    }

    internal static (IReadOnlyList<VideoAttributeItem> Games, IReadOnlyList<VideoAttributeItem> Music)
        ParseStructuredDescriptionAttributes(JsonElement root)
    {
        var data = new NextVideoData();
        ParseStructuredDescriptionPanels(root, data);
        return (data.Games, data.Music);
    }

    private static void ParseStructuredDescriptionPanels(JsonElement root, NextVideoData data)
    {
        if (!root.TryGetProperty("engagementPanels", out var panels) ||
            panels.ValueKind != JsonValueKind.Array)
            return;

        foreach (var panel in panels.EnumerateArray())
        {
            if (!panel.TryGetProperty("engagementPanelSectionListRenderer", out var renderer))
                continue;
            var pid = renderer.TryGetProperty("panelIdentifier", out var pidEl) ? pidEl.GetString() : null;
            if (!string.Equals(pid, "engagement-panel-structured-description", StringComparison.Ordinal))
                continue;
            if (!renderer.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("structuredDescriptionContentRenderer", out var sdcr) ||
                !sdcr.TryGetProperty("items", out var items) ||
                items.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("videoAttributesSectionViewModel", out var attrSection))
                    ParseVideoAttributesSection(attrSection, data);

                if (item.TryGetProperty("horizontalCardListRenderer", out var cardList))
                    ParseHorizontalCardList(cardList, data);

                if (item.TryGetProperty("videoDescriptionMusicSectionRenderer", out var musicSection))
                    ParseLegacyMusicSection(musicSection, data);

                if (item.TryGetProperty("itemSectionRenderer", out var itemSection))
                    ParseItemSection(itemSection, data);
            }
        }
    }

    private static void ParseChapters(JsonElement root, NextVideoData data)
    {
        var chapters = ParsePlayerBarChapters(root);
        if (chapters.Count == 0)
            chapters = ParseMacroMarkersPanels(root);

        if (chapters.Count == 0)
            return;

        chapters.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        foreach (var chapter in chapters)
        {
            if (data.Chapters.Count > 0 && chapter.Start <= data.Chapters[^1].Start)
                continue;
            data.Chapters.Add(chapter);
        }
    }

    private static List<VideoChapter> ParsePlayerBarChapters(JsonElement root)
    {
        if (!root.TryGetProperty("playerOverlays", out var overlays) ||
            !overlays.TryGetProperty("playerOverlayRenderer", out var overlayRenderer) ||
            !overlayRenderer.TryGetProperty("decoratedPlayerBarRenderer", out var outerBar) ||
            !outerBar.TryGetProperty("decoratedPlayerBarRenderer", out var innerBar) ||
            !innerBar.TryGetProperty("playerBar", out var playerBar) ||
            !playerBar.TryGetProperty("multiMarkersPlayerBarRenderer", out var multiBar) ||
            !multiBar.TryGetProperty("markersMap", out var markersMap) ||
            markersMap.ValueKind != JsonValueKind.Array)
            return [];

        List<VideoChapter>? autoChapters = null;

        foreach (var entry in markersMap.EnumerateArray())
        {
            var keyElement = entry.GetPropertyOrDefault("key");
            var key = keyElement.ValueKind == JsonValueKind.String ? keyElement.GetString() : null;
            var isDescription = string.Equals(key, "DESCRIPTION_CHAPTERS", StringComparison.Ordinal) ||
                                string.Equals(key, "CHAPTERS", StringComparison.Ordinal);
            var isAuto = string.Equals(key, "AUTO_CHAPTERS", StringComparison.Ordinal);
            if (!isDescription && !isAuto)
                continue;

            if (!entry.TryGetProperty("value", out var value) ||
                !value.TryGetProperty("chapters", out var chaptersArr) ||
                chaptersArr.ValueKind != JsonValueKind.Array)
                continue;

            var parsed = new List<VideoChapter>();
            foreach (var item in chaptersArr.EnumerateArray())
            {
                if (!item.TryGetProperty("chapterRenderer", out var cr))
                    continue;
                if (!TryReadMilliseconds(cr, "timeRangeStartMillis", out var start))
                    continue;
                var title = cr.GetText("title") ?? string.Empty;
                parsed.Add(new VideoChapter(start, title.Trim()));
            }

            if (parsed.Count == 0)
                continue;

            if (isDescription)
                return parsed;

            autoChapters ??= parsed;
        }

        return autoChapters ?? [];
    }

    private static List<VideoChapter> ParseMacroMarkersPanels(JsonElement root)
    {
        if (!root.TryGetProperty("engagementPanels", out var panels) ||
            panels.ValueKind != JsonValueKind.Array)
            return [];

        List<VideoChapter>? autoChapters = null;

        foreach (var panel in panels.EnumerateArray())
        {
            if (!panel.TryGetProperty("engagementPanelSectionListRenderer", out var renderer))
                continue;

            var pid = renderer.TryGetProperty("panelIdentifier", out var pidEl) ? pidEl.GetString() : null;
            var isAutoPanel = pid?.Contains("auto-chapters", StringComparison.OrdinalIgnoreCase) == true;

            if (!renderer.TryGetProperty("content", out var content))
                continue;

            if (content.TryGetProperty("macroMarkersListRenderer", out var listRenderer) &&
                listRenderer.TryGetProperty("contents", out var contents) &&
                contents.ValueKind == JsonValueKind.Array)
            {
                var parsed = ParseMacroMarkersItems(contents);
                if (parsed.Count > 0)
                {
                    if (!isAutoPanel)
                        return parsed;
                    autoChapters ??= parsed;
                }
            }
            else if (content.TryGetProperty("structuredDescriptionContentRenderer", out var sdcr) &&
                     sdcr.TryGetProperty("items", out var items) &&
                     items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("horizontalCardListRenderer", out var cardList) &&
                        cardList.TryGetProperty("cards", out var cards) &&
                        cards.ValueKind == JsonValueKind.Array)
                    {
                        var parsed = ParseMacroMarkersItems(cards);
                        if (parsed.Count > 0)
                            autoChapters ??= parsed;
                    }
                }
            }
        }

        return autoChapters ?? [];
    }

    private static List<VideoChapter> ParseMacroMarkersItems(JsonElement items)
    {
        var result = new List<VideoChapter>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("macroMarkersListItemRenderer", out var marker))
                continue;

            TimeSpan start;
            if (TryReadWatchEndpointStartSeconds(marker, out var endpointStart))
                start = endpointStart;
            else if (TryParseClockTimestamp(marker.GetText("timeDescription"), out var parsedClock))
                start = parsedClock;
            else
                continue;

            var title = marker.GetText("title") ?? string.Empty;
            result.Add(new VideoChapter(start, title.Trim()));
        }

        return result;
    }

    private static bool TryReadMilliseconds(JsonElement element, string propertyName, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (!element.TryGetProperty(propertyName, out var prop))
            return false;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var ms) && ms >= 0)
        {
            result = TimeSpan.FromMilliseconds(ms);
            return true;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMs) &&
            parsedMs >= 0)
        {
            result = TimeSpan.FromMilliseconds(parsedMs);
            return true;
        }

        return false;
    }

    private static bool TryReadWatchEndpointStartSeconds(JsonElement marker, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (!marker.TryGetProperty("onTap", out var onTap) ||
            !onTap.TryGetProperty("watchEndpoint", out var endpoint) ||
            !endpoint.TryGetProperty("startTimeSeconds", out var secProp))
            return false;

        if (secProp.ValueKind == JsonValueKind.Number && secProp.TryGetDouble(out var sec) && sec >= 0)
        {
            result = TimeSpan.FromSeconds(sec);
            return true;
        }

        if (secProp.ValueKind == JsonValueKind.String &&
            double.TryParse(secProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedSec) &&
            parsedSec >= 0)
        {
            result = TimeSpan.FromSeconds(parsedSec);
            return true;
        }

        return false;
    }

    private static bool TryParseClockTimestamp(string? text, out TimeSpan result)
    {
        result = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Trim().Split(':');
        if (parts.Length is < 2 or > 3)
            return false;

        if (parts.Length == 2 &&
            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) &&
            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) &&
            m >= 0 && s is >= 0 and < 60)
        {
            result = new TimeSpan(0, m, s);
            return true;
        }

        if (parts.Length == 3 &&
            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) &&
            int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m3) &&
            int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s3) &&
            h >= 0 && m3 is >= 0 and < 60 && s3 is >= 0 and < 60)
        {
            result = new TimeSpan(h, m3, s3);
            return true;
        }

        return false;
    }

    private static void ParseVideoAttributesSection(JsonElement section, NextVideoData data)
    {
        var header = section.TryGetProperty("headerTitle", out var ht) ? ht.GetString() : null;
        if (!section.TryGetProperty("videoAttributeViewModels", out var vms) ||
            vms.ValueKind != JsonValueKind.Array)
            return;

        var isGameSection = header?.Contains("Game", StringComparison.OrdinalIgnoreCase) == true;
        var isMusicSection = header?.Contains("Music", StringComparison.OrdinalIgnoreCase) == true ||
                             header?.Contains("Song", StringComparison.OrdinalIgnoreCase) == true;
        if (!isGameSection && !isMusicSection)
            return;

        foreach (var vmWrapper in vms.EnumerateArray())
        {
            if (!vmWrapper.TryGetProperty("videoAttributeViewModel", out var vm))
                continue;
            if (ParseVideoAttributeViewModel(vm) is not { } attr)
                continue;

            if (isGameSection)
                AddUniqueAttribute(data.Games, attr);
            else
                AddUniqueAttribute(data.Music, attr);
        }
    }

    private static void ParseHorizontalCardList(JsonElement cardList, NextVideoData data)
    {
        var header = cardList.TryGetProperty("header", out var hdr) &&
                     hdr.TryGetProperty("richListHeaderRenderer", out var rlhr)
            ? rlhr.GetText("title")
            : null;
        var isGame = header?.Contains("Game", StringComparison.OrdinalIgnoreCase) == true;
        var isMusic = header?.Contains("Music", StringComparison.OrdinalIgnoreCase) == true ||
                      header?.Contains("Song", StringComparison.OrdinalIgnoreCase) == true ||
                      string.IsNullOrWhiteSpace(header);
        if (!isGame && !isMusic)
            return;

        if (!cardList.TryGetProperty("cards", out var cards) ||
            cards.ValueKind != JsonValueKind.Array)
            return;

        foreach (var card in cards.EnumerateArray())
        {
            if (!card.TryGetProperty("videoAttributeViewModel", out var vm))
                continue;
            if (ParseVideoAttributeViewModel(vm) is not { } attr)
                continue;

            if (isGame)
                AddUniqueAttribute(data.Games, attr);
            else if (!attr.IsPortrait)
                AddUniqueAttribute(data.Music, attr);
        }
    }

    private static void ParseLegacyMusicSection(JsonElement musicSection, NextVideoData data)
    {
        if (!musicSection.TryGetProperty("carouselLockups", out var lockups) ||
            lockups.ValueKind != JsonValueKind.Array)
            return;

        foreach (var lockup in lockups.EnumerateArray())
        {
            if (!lockup.TryGetProperty("carouselLockupRenderer", out var clr))
                continue;

            string? song = null;
            string? artist = null;
            string? album = null;
            Uri? targetUrl = null;
            Uri? imageUrl = null;

            if (clr.TryGetProperty("videoLockup", out var vl) &&
                vl.TryGetProperty("compactVideoRenderer", out var cvr))
            {
                song = cvr.GetText("title");
                var thumbs = cvr.GetThumbnails("thumbnail");
                if (thumbs.Count > 0)
                    imageUrl = thumbs[^1].Url;
                if (cvr.TryGetProperty("videoId", out var vidEl) && vidEl.GetString() is { } vid &&
                    !string.IsNullOrWhiteSpace(vid))
                    targetUrl = new Uri($"https://www.youtube.com/watch?v={vid}");
            }

            if (clr.TryGetProperty("infoRows", out var rows) && rows.ValueKind == JsonValueKind.Array)
            {
                foreach (var row in rows.EnumerateArray())
                {
                    if (!row.TryGetProperty("infoRowRenderer", out var irr))
                        continue;
                    var rowTitle = irr.GetText("title");
                    var rowVal = irr.GetText("defaultMetadata");
                    if (string.IsNullOrWhiteSpace(rowVal))
                        rowVal = irr.GetText("expandedMetadata");
                    if (string.IsNullOrWhiteSpace(rowVal))
                        continue;

                    if (rowTitle.Contains("Song", StringComparison.OrdinalIgnoreCase))
                        song ??= rowVal;
                    else if (rowTitle.Contains("Artist", StringComparison.OrdinalIgnoreCase))
                        artist ??= rowVal;
                    else if (rowTitle.Contains("Album", StringComparison.OrdinalIgnoreCase))
                        album ??= rowVal;
                }
            }

            if (!string.IsNullOrWhiteSpace(song))
                AddUniqueAttribute(data.Music, new VideoAttributeItem(song, artist, album, imageUrl, targetUrl, IsPortrait: false));
        }
    }

    private static void ParseItemSection(JsonElement itemSection, NextVideoData data)
    {
        if (!itemSection.TryGetProperty("contents", out var contents) ||
            contents.ValueKind != JsonValueKind.Array)
            return;

        foreach (var content in contents.EnumerateArray())
        {
            if (content.TryGetProperty("cardViewModel", out var cardVm))
                ParseHeroCardViewModel(cardVm, data);

            if (content.TryGetProperty("videoAttributesSectionViewModel", out var attrSection))
                ParseVideoAttributesSection(attrSection, data);

            if (content.TryGetProperty("horizontalCardListRenderer", out var cardList))
                ParseHorizontalCardList(cardList, data);

            if (content.TryGetProperty("videoDescriptionMusicSectionRenderer", out var musicSection))
                ParseLegacyMusicSection(musicSection, data);
        }
    }

    private static void ParseHeroCardViewModel(JsonElement cardVm, NextVideoData data)
    {
        if (!cardVm.TryGetProperty("bodyContent", out var bodyContent) ||
            !bodyContent.TryGetProperty("heroCardBodyViewModel", out var heroBody))
            return;

        var a11yId = cardVm.TryGetProperty("accessibilityId", out var a11yEl) &&
                     a11yEl.ValueKind == JsonValueKind.String
            ? a11yEl.GetString()
            : null;

        string? badgeText = null;
        string? badgeIconName = null;
        if (heroBody.TryGetProperty("topContent", out var topContent) &&
            topContent.TryGetProperty("thumbnailBadgeViewModel", out var badge))
        {
            if (badge.TryGetProperty("text", out var badgeTextEl) &&
                badgeTextEl.ValueKind == JsonValueKind.String)
                badgeText = badgeTextEl.GetString();

            if (badge.TryGetProperty("icon", out var iconEl) &&
                iconEl.TryGetProperty("sources", out var iconSources) &&
                iconSources.ValueKind == JsonValueKind.Array)
            {
                foreach (var src in iconSources.EnumerateArray())
                {
                    if (src.TryGetProperty("clientResource", out var res) &&
                        res.TryGetProperty("imageName", out var imgName) &&
                        imgName.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(imgName.GetString()))
                    {
                        badgeIconName = imgName.GetString();
                        break;
                    }
                }
            }
        }

        var isGame = a11yId?.Contains("gaming", StringComparison.OrdinalIgnoreCase) == true ||
                     a11yId?.Contains("game", StringComparison.OrdinalIgnoreCase) == true ||
                     badgeIconName?.Contains("GAME", StringComparison.OrdinalIgnoreCase) == true;
        var isMusic = a11yId?.Contains("music", StringComparison.OrdinalIgnoreCase) == true ||
                      a11yId?.Contains("song", StringComparison.OrdinalIgnoreCase) == true ||
                      a11yId?.Contains("album", StringComparison.OrdinalIgnoreCase) == true ||
                      badgeIconName?.Contains("AUDIO", StringComparison.OrdinalIgnoreCase) == true ||
                      badgeIconName?.Contains("MUSIC", StringComparison.OrdinalIgnoreCase) == true;

        if (!isGame && !isMusic &&
            string.IsNullOrWhiteSpace(a11yId) &&
            string.IsNullOrWhiteSpace(badgeIconName))
        {
            isGame = badgeText?.Contains("Game", StringComparison.OrdinalIgnoreCase) == true;
            isMusic = badgeText?.Contains("Album", StringComparison.OrdinalIgnoreCase) == true ||
                      badgeText?.Contains("Music", StringComparison.OrdinalIgnoreCase) == true ||
                      badgeText?.Contains("Song", StringComparison.OrdinalIgnoreCase) == true;
        }

        if (!isGame && !isMusic)
            return;

        var rowTexts = new List<string>();
        if (heroBody.TryGetProperty("bodyContent", out var innerBody) &&
            innerBody.TryGetProperty("linearLayoutViewModel", out var layout) &&
            layout.TryGetProperty("items", out var layoutItems) &&
            layoutItems.ValueKind == JsonValueKind.Array)
        {
            foreach (var layoutItem in layoutItems.EnumerateArray())
            {
                if (!layoutItem.TryGetProperty("contentMetadataViewModel", out var metaVm) ||
                    !metaVm.TryGetProperty("metadataRows", out var rows) ||
                    rows.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var row in rows.EnumerateArray())
                {
                    if (!row.TryGetProperty("metadataParts", out var parts) ||
                        parts.ValueKind != JsonValueKind.Array)
                        continue;

                    var partTexts = new List<string>();
                    foreach (var part in parts.EnumerateArray())
                    {
                        if (part.TryGetProperty("text", out var textObj) &&
                            textObj.TryGetProperty("content", out var contentEl) &&
                            contentEl.ValueKind == JsonValueKind.String)
                        {
                            var text = contentEl.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(text))
                                partTexts.Add(text);
                        }
                    }

                    if (partTexts.Count > 0)
                        rowTexts.Add(string.Join(" · ", partTexts));
                }
            }
        }

        if (rowTexts.Count == 0)
            return;

        var title = rowTexts[0];
        var subtitle = rowTexts.Count > 1 ? rowTexts[1] : null;
        var secondarySubtitle = rowTexts.Count > 2 ? rowTexts[2] : null;

        Uri? imageUrl = null;
        var imageWidth = 0;
        var imageHeight = 0;
        if (cardVm.TryGetProperty("background", out var bg) &&
            bg.TryGetProperty("heroCardBackgroundViewModel", out var heroBg) &&
            heroBg.TryGetProperty("image", out var imgEl) &&
            imgEl.TryGetProperty("sources", out var sources) &&
            sources.ValueKind == JsonValueKind.Array)
        {
            foreach (var src in sources.EnumerateArray())
            {
                if (src.TryGetProperty("url", out var urlEl) &&
                    Uri.TryCreate(urlEl.GetString(), UriKind.Absolute, out var parsedUrl))
                {
                    imageUrl = parsedUrl;
                    imageWidth = src.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w) ? w : 0;
                    imageHeight = src.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var h) ? h : 0;
                }
            }
        }

        Uri? targetUrl = null;
        if (cardVm.TryGetProperty("rendererContext", out var rCtx) &&
            rCtx.TryGetProperty("commandContext", out var cmdCtx) &&
            cmdCtx.TryGetProperty("onTap", out var onTap) &&
            onTap.TryGetProperty("innertubeCommand", out var cmd))
        {
            targetUrl = TryExtractCommandUrl(cmd);
        }

        var isPortrait = isGame || (imageWidth > 0 && imageHeight > imageWidth);
        var attr = new VideoAttributeItem(title, subtitle, secondarySubtitle, imageUrl, targetUrl, isPortrait);
        if (isGame)
            AddUniqueAttribute(data.Games, attr);
        else
            AddUniqueAttribute(data.Music, attr);
    }

    private static void AddUniqueAttribute(List<VideoAttributeItem> list, VideoAttributeItem item)
    {
        foreach (var existing in list)
        {
            if (string.Equals(existing.Title, item.Title, StringComparison.OrdinalIgnoreCase) &&
                existing.TargetUrl == item.TargetUrl)
                return;
        }

        list.Add(item);
    }

    private static VideoAttributeItem? ParseVideoAttributeViewModel(JsonElement vm)
    {
        var title = vm.TryGetProperty("title", out var tEl) ? tEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var subtitle = vm.TryGetProperty("subtitle", out var sEl) ? sEl.GetString() : null;
        var secondarySubtitle = vm.TryGetProperty("secondarySubtitle", out var ssEl) &&
                                ssEl.TryGetProperty("content", out var sscEl)
            ? sscEl.GetString()
            : null;
        var imageStyle = vm.TryGetProperty("imageStyle", out var isEl) ? isEl.GetString() : null;
        var isPortrait = string.Equals(imageStyle, "VIDEO_ATTRIBUTE_IMAGE_STYLE_PORTRAIT", StringComparison.Ordinal);

        Uri? imageUrl = null;
        if (vm.TryGetProperty("image", out var imgEl) &&
            imgEl.TryGetProperty("sources", out var sources) &&
            sources.ValueKind == JsonValueKind.Array)
        {
            foreach (var src in sources.EnumerateArray())
            {
                if (src.TryGetProperty("url", out var urlEl) &&
                    Uri.TryCreate(urlEl.GetString(), UriKind.Absolute, out var parsedUrl))
                    imageUrl = parsedUrl;
            }
        }

        Uri? targetUrl = null;
        if (vm.TryGetProperty("onTap", out var onTap) &&
            onTap.TryGetProperty("innertubeCommand", out var cmd))
        {
            targetUrl = TryExtractCommandUrl(cmd);
        }

        return new VideoAttributeItem(title, subtitle, secondarySubtitle, imageUrl, targetUrl, isPortrait);
    }

    private static Uri? TryExtractCommandUrl(JsonElement cmd)
    {
        if (cmd.TryGetProperty("commandMetadata", out var cm) &&
            cm.TryGetProperty("webCommandMetadata", out var wcm) &&
            wcm.TryGetProperty("url", out var relUrl) &&
            relUrl.GetString() is { } rel &&
            !string.IsNullOrWhiteSpace(rel) &&
            Uri.TryCreate(new Uri("https://www.youtube.com"), rel, out var parsedUrl))
        {
            return parsedUrl;
        }

        if (cmd.TryGetProperty("browseEndpoint", out var be) &&
            be.TryGetProperty("browseId", out var bid) &&
            bid.GetString() is { } b &&
            !string.IsNullOrWhiteSpace(b))
        {
            return new Uri($"https://www.youtube.com/channel/{b}");
        }

        if (cmd.TryGetProperty("watchEndpoint", out var we) &&
            we.TryGetProperty("videoId", out var wid) &&
            wid.GetString() is { } w &&
            !string.IsNullOrWhiteSpace(w))
        {
            return new Uri($"https://www.youtube.com/watch?v={w}");
        }

        if (cmd.TryGetProperty("watchPlaylistEndpoint", out var wpe) &&
            wpe.TryGetProperty("playlistId", out var pid) &&
            pid.GetString() is { } p &&
            !string.IsNullOrWhiteSpace(p))
        {
            return new Uri($"https://www.youtube.com/playlist?list={p}");
        }

        return null;
    }

    internal static LiveStatusSnapshot ParseLiveStatusSnapshot(
        VideoId videoId,
        JsonElement playerRoot,
        JsonElement? nextRoot,
        DateTimeOffset utcNow)
    {
        var playerData = ParsePlayerResponse(playerRoot, utcNow);
        var nextData = nextRoot.HasValue ? ParseNextResponse(nextRoot.Value, videoId) : null;
        var details = BuildLiveBroadcastDetails(playerData, nextData, utcNow);
        var state = details?.State ?? LiveBroadcastState.None;
        var isPlayable = string.IsNullOrEmpty(playerData.PlayabilityStatus) ||
                         string.Equals(playerData.PlayabilityStatus, "OK", StringComparison.OrdinalIgnoreCase);

        return new LiveStatusSnapshot(
            videoId,
            state,
            details?.IsPremiere ?? false,
            details?.ScheduledStartTime,
            details?.StartedAt,
            details?.EndedAt,
            details?.ConcurrentViewers,
            details?.HeartbeatInterval,
            details?.OfflineMessage,
            isPlayable);
    }

    private static LiveBroadcastDetails? BuildLiveBroadcastDetails(
        PlayerVideoData? playerData,
        NextVideoData? nextData,
        DateTimeOffset utcNow)
    {
        var state = ResolveLiveState(playerData, nextData, utcNow);
        var hasChat = nextData?.HasLiveChat == true;
        var hasChatReplay = nextData?.HasLiveChatReplay == true;
        var isPremiere = playerData?.IsPremiere == true || nextData?.IsPremiere == true;

        if (state == LiveBroadcastState.None && !isPremiere && !hasChat && !hasChatReplay &&
            playerData?.ScheduledStartTime is null && playerData?.StartedAt is null && playerData?.EndedAt is null)
        {
            return null;
        }

        var concurrentViewers = nextData?.ConcurrentViewers
                                ?? (state == LiveBroadcastState.Live ? playerData?.ViewCount : null);
        var scheduledStart = state == LiveBroadcastState.Upcoming
            ? playerData?.ScheduledStartTime ?? playerData?.StartedAt
            : playerData?.ScheduledStartTime;
        var startedAt = state is LiveBroadcastState.Live or LiveBroadcastState.Ended
            ? playerData?.StartedAt
            : null;

        return new LiveBroadcastDetails(
            state,
            isPremiere,
            concurrentViewers,
            scheduledStart,
            startedAt,
            playerData?.EndedAt,
            playerData?.IsDvrEnabled ?? false,
            playerData?.MaxDvrDuration,
            playerData?.IsLowLatency ?? false,
            playerData?.LatencyMode ?? LiveLatencyMode.Unknown,
            hasChat,
            hasChatReplay,
            playerData?.HeartbeatInterval,
            playerData?.OfflineMessage);
    }

    private static LiveBroadcastState ResolveLiveState(
        PlayerVideoData? playerData,
        NextVideoData? nextData,
        DateTimeOffset utcNow)
    {
        if (playerData is { LiveState: not LiveBroadcastState.None })
            return playerData.LiveState;

        if (nextData is { LiveState: not LiveBroadcastState.None })
            return nextData.LiveState;

        if (playerData?.EndedAt is not null)
            return LiveBroadcastState.Ended;

        if (playerData?.ScheduledStartTime is { } scheduled && scheduled > utcNow)
            return LiveBroadcastState.Upcoming;

        if (nextData?.HasLiveChatReplay == true)
            return LiveBroadcastState.Ended;

        return LiveBroadcastState.None;
    }

    private static PlayerVideoData ParsePlayerResponse(JsonElement root, DateTimeOffset utcNow)
    {
        var data = new PlayerVideoData
        {
            Interactivity = VideoInteractivityParser.Parse(root),
            FeaturedPromotions = VideoSuggestionsParser.ParseFeaturedPromotions(root)
        };
        bool? isLiveNow = null;
        bool isLiveContent = false;
        bool isUpcoming = false;
        bool isOfflinePlayability = false;

        if (root.TryGetProperty("playabilityStatus", out var playability))
        {
            data.PlayabilityStatus = playability.TryGetProperty("status", out var st) ? st.GetString() : null;
            data.PlayabilityReason = playability.TryGetProperty("reason", out var re)
                ? re.GetString()
                : playability.GetText("reason");
            isOfflinePlayability = string.Equals(data.PlayabilityStatus, "LIVE_STREAM_OFFLINE", StringComparison.OrdinalIgnoreCase);

            if (playability.TryGetProperty("liveStreamability", out var liveStreamability) &&
                liveStreamability.TryGetProperty("liveStreamabilityRenderer", out var lsr) &&
                lsr.ValueKind == JsonValueKind.Object)
            {
                if (TryGetLongFlexible(lsr, "pollDelayMs", out var pollMs) && pollMs > 0)
                    data.HeartbeatInterval = TimeSpan.FromMilliseconds(pollMs);

                if (lsr.TryGetProperty("offlineSlate", out var offlineSlate) &&
                    offlineSlate.TryGetProperty("liveStreamOfflineSlateRenderer", out var slate) &&
                    slate.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetLongFlexible(slate, "scheduledStartTime", out var schedEpoch) && schedEpoch > 0)
                        data.ScheduledStartTime = DateTimeOffset.FromUnixTimeSeconds(schedEpoch);

                    var mainText = slate.GetText("mainText");
                    var subText = slate.GetText("subtitleText");
                    var combined = string.IsNullOrWhiteSpace(mainText)
                        ? subText
                        : string.IsNullOrWhiteSpace(subText) ? mainText : $"{mainText} — {subText}";
                    if (!string.IsNullOrWhiteSpace(combined))
                    {
                        data.OfflineMessage = combined;
                        if (combined.Contains("Premiere", StringComparison.OrdinalIgnoreCase))
                            data.IsPremiere = true;
                    }
                }
            }
        }

        if (root.TryGetProperty("videoDetails", out var details))
        {
            data.Title = details.TryGetProperty("title", out var titleEl) ? titleEl.GetString() : null;
            data.ChannelTitle = details.TryGetProperty("author", out var authorEl) ? authorEl.GetString() : null;

            if (details.TryGetProperty("channelId", out var cidEl) &&
                ChannelId.TryParse(cidEl.GetString(), out var parsedCid))
            {
                data.ChannelId = parsedCid;
            }

            if (details.TryGetProperty("lengthSeconds", out var lsEl) &&
                long.TryParse(lsEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sec) &&
                sec > 0)
            {
                data.Duration = TimeSpan.FromSeconds(sec);
            }

            data.Description = details.TryGetProperty("shortDescription", out var descEl) ? descEl.GetString() : null;

            if (details.TryGetProperty("keywords", out var kwArr) && kwArr.ValueKind == JsonValueKind.Array)
            {
                var kws = new List<string>();
                foreach (var kw in kwArr.EnumerateArray())
                {
                    var s = kw.GetString();
                    if (!string.IsNullOrEmpty(s))
                        kws.Add(s);
                }
                data.Keywords = kws;
            }

            if (details.TryGetProperty("viewCount", out var vcEl) &&
                long.TryParse(vcEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var vc))
            {
                data.ViewCount = vc;
            }

            var thumbs = details.GetThumbnails("thumbnail");
            if (thumbs.Count > 0)
            {
                data.Thumbnails = thumbs;
            }

            if (details.TryGetProperty("isLive", out var isLiveEl) && isLiveEl.ValueKind == JsonValueKind.True)
                isLiveNow = true;
            if (details.TryGetProperty("isUpcoming", out var isUpcomingEl) && isUpcomingEl.ValueKind == JsonValueKind.True)
                isUpcoming = true;
            if (details.TryGetProperty("isLiveContent", out var lcEl) && lcEl.ValueKind == JsonValueKind.True)
                isLiveContent = true;
            if (details.TryGetProperty("isLiveDvrEnabled", out var dvrEl) && dvrEl.ValueKind == JsonValueKind.True)
                data.IsDvrEnabled = true;
            if (details.TryGetProperty("isLowLatencyLiveStream", out var lowLatEl) && lowLatEl.ValueKind == JsonValueKind.True)
                data.IsLowLatency = true;
            if (details.TryGetProperty("latencyClass", out var latEl) && latEl.ValueKind == JsonValueKind.String)
                data.LatencyMode = ParseLatencyMode(latEl.GetString(), data.IsLowLatency);
            else if (data.IsLowLatency)
                data.LatencyMode = LiveLatencyMode.Low;
            if (TryGetLongFlexible(details, "maxDvrDurationSec", out var maxDvrSec) && maxDvrSec > 0)
                data.MaxDvrDuration = TimeSpan.FromSeconds(maxDvrSec);
        }

        if (root.TryGetProperty("streamingData", out var streamingData) &&
            streamingData.ValueKind == JsonValueKind.Object &&
            data.MaxDvrDuration is null &&
            TryGetLongFlexible(streamingData, "maxDvrDurationSec", out var sdMaxDvr) && sdMaxDvr > 0)
        {
            data.MaxDvrDuration = TimeSpan.FromSeconds(sdMaxDvr);
        }

        if (root.TryGetProperty("microformat", out var mf) &&
            mf.TryGetProperty("playerMicroformatRenderer", out var pmr))
        {
            if (string.IsNullOrWhiteSpace(data.Title))
                data.Title = pmr.GetText("title");

            if (string.IsNullOrWhiteSpace(data.Description))
                data.Description = pmr.GetText("description");

            if (data.Thumbnails == null || data.Thumbnails.Count == 0)
            {
                var thumbs = pmr.GetThumbnails("thumbnail");
                if (thumbs.Count > 0)
                    data.Thumbnails = thumbs;
            }

            if (data.Duration == null &&
                pmr.TryGetProperty("lengthSeconds", out var lsEl) &&
                long.TryParse(lsEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sec) &&
                sec > 0)
            {
                data.Duration = TimeSpan.FromSeconds(sec);
            }

            if (pmr.TryGetProperty("uploadDate", out var udEl) &&
                DateTimeOffset.TryParse(udEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var udDto))
            {
                data.UploadDate = DateOnly.FromDateTime(udDto.UtcDateTime);
                data.PublishedAt ??= udDto;
            }
            else if (pmr.TryGetProperty("publishDate", out var pdEl) &&
                     DateTimeOffset.TryParse(pdEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var pdDto))
            {
                data.UploadDate = DateOnly.FromDateTime(pdDto.UtcDateTime);
                data.PublishedAt ??= pdDto;
            }

            if (pmr.TryGetProperty("ownerProfileUrl", out var opuEl) &&
                Uri.TryCreate(opuEl.GetString(), UriKind.Absolute, out var opuUri))
            {
                data.ChannelUrl = opuUri;
            }

            if (string.IsNullOrWhiteSpace(data.ChannelTitle))
                data.ChannelTitle = pmr.TryGetProperty("ownerChannelName", out var ocnEl) ? ocnEl.GetString() : null;

            if (data.ChannelId == null &&
                pmr.TryGetProperty("externalChannelId", out var ecidEl) &&
                ChannelId.TryParse(ecidEl.GetString(), out var parsedEcid))
            {
                data.ChannelId = parsedEcid;
            }

            if (data.LikeCount == null &&
                pmr.TryGetProperty("likeCount", out var lcEl) &&
                long.TryParse(lcEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var lc))
            {
                data.LikeCount = lc;
            }

            if (pmr.TryGetProperty("category", out var catEl) && catEl.GetString() is { } category &&
                !string.IsNullOrWhiteSpace(category))
            {
                data.Category = category;
            }

            if (pmr.TryGetProperty("isFamilySafe", out var ifsEl) &&
                (ifsEl.ValueKind == JsonValueKind.True || ifsEl.ValueKind == JsonValueKind.False))
            {
                data.IsFamilySafe = ifsEl.GetBoolean();
            }

            if (pmr.TryGetProperty("isUnlisted", out var iuEl) &&
                (iuEl.ValueKind == JsonValueKind.True || iuEl.ValueKind == JsonValueKind.False))
            {
                data.IsUnlisted = iuEl.GetBoolean();
            }

            if (pmr.TryGetProperty("isLiveBroadcast", out var ilbEl) && ilbEl.ValueKind == JsonValueKind.True)
            {
                isLiveContent = true;
            }

            if (pmr.TryGetProperty("liveBroadcastDetails", out var lbd) && lbd.ValueKind == JsonValueKind.Object)
            {
                if (lbd.TryGetProperty("isLiveNow", out var ilnEl) &&
                    ilnEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    isLiveNow = ilnEl.GetBoolean();
                }

                if (lbd.TryGetProperty("startTimestamp", out var stEl) &&
                    DateTimeOffset.TryParse(stEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var stDto))
                {
                    data.StartedAt = stDto;
                    data.ScheduledStartTime ??= stDto;
                }

                if (lbd.TryGetProperty("endTimestamp", out var etEl) &&
                    DateTimeOffset.TryParse(etEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var etDto))
                {
                    data.EndedAt = etDto;
                }
            }
        }

        // Resolve canonical LiveBroadcastState with accurate priority:
        // Live > Upcoming > Ended > None.
        if (isLiveNow == true)
        {
            data.LiveState = LiveBroadcastState.Live;
        }
        else if (isUpcoming || isOfflinePlayability ||
                 (isLiveNow != true && data.EndedAt is null && data.ScheduledStartTime is { } sched && sched > utcNow))
        {
            data.LiveState = LiveBroadcastState.Upcoming;
        }
        else if (data.EndedAt is not null || isLiveContent)
        {
            data.LiveState = LiveBroadcastState.Ended;
        }

        // A video with a known non-zero length that is marked upcoming or has premiere metadata is a Premiere.
        if (!data.IsPremiere && data.Duration is { TotalSeconds: > 0 } &&
            (isUpcoming || (data.LiveState == LiveBroadcastState.Live && !isLiveContent)))
        {
            data.IsPremiere = true;
        }

        if (root.TryGetProperty("playbackTracking", out var tracking) &&
            tracking.ValueKind == JsonValueKind.Object)
        {
            var playbackUrl = TryGetTrackingUrl(tracking, "videostatsPlaybackUrl", "/api/stats/playback");
            var watchtimeUrl = TryGetTrackingUrl(tracking, "videostatsWatchtimeUrl", "/api/stats/watchtime");
            var delayplayUrl = TryGetTrackingUrl(tracking, "videostatsDelayplayUrl", "/api/stats/delayplay");
            var atrUrl = TryGetTrackingUrl(tracking, "atrUrl", "/api/stats/atr");
            var atrAfterSeconds = TryGetAtrAfterSeconds(tracking);
            if (playbackUrl != null || watchtimeUrl != null || delayplayUrl != null || atrUrl != null)
                data.PlaybackTracking = new PlaybackTrackingInfo(playbackUrl, watchtimeUrl, delayplayUrl, atrUrl, atrAfterSeconds);
        }

        return data;
    }

    private static Uri? TryGetTrackingUrl(JsonElement tracking, string propertyName, string expectedPath)
    {
        if (!tracking.TryGetProperty(propertyName, out var endpoint) ||
            endpoint.ValueKind != JsonValueKind.Object ||
            !endpoint.TryGetProperty("baseUrl", out var baseUrl) ||
            baseUrl.ValueKind != JsonValueKind.String)
            return null;

        var raw = baseUrl.GetString();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.AbsolutePath != expectedPath)
            return null;

        return uri.Host is "s.youtube.com" or "www.youtube.com" or "youtube.com" ? uri : null;
    }

    private static double TryGetAtrAfterSeconds(JsonElement tracking)
    {
        if (!tracking.TryGetProperty("atrUrl", out var endpoint) ||
            endpoint.ValueKind != JsonValueKind.Object ||
            !endpoint.TryGetProperty("elapsedMediaTimeSeconds", out var elapsed))
            return 5;

        double seconds;
        if (elapsed.ValueKind == JsonValueKind.Number)
        {
            if (!elapsed.TryGetDouble(out seconds))
                return 5;
        }
        else if (elapsed.ValueKind == JsonValueKind.String)
        {
            if (!double.TryParse(elapsed.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds))
                return 5;
        }
        else
        {
            return 5;
        }

        return double.IsFinite(seconds) && seconds > 0 ? seconds : 5;
    }

    private sealed class PlayerVideoData
    {
        public string? Title { get; set; }
        public string? Description { get; set; }
        public ChannelId? ChannelId { get; set; }
        public string? ChannelTitle { get; set; }
        public Uri? ChannelUrl { get; set; }
        public TimeSpan? Duration { get; set; }
        public IReadOnlyList<Thumbnail>? Thumbnails { get; set; }
        public IReadOnlyList<string>? Keywords { get; set; }
        public long? ViewCount { get; set; }
        public long? LikeCount { get; set; }
        public DateOnly? UploadDate { get; set; }
        public DateTimeOffset? PublishedAt { get; set; }
        public LiveBroadcastState LiveState { get; set; } = LiveBroadcastState.None;
        public bool IsPremiere { get; set; }
        public DateTimeOffset? ScheduledStartTime { get; set; }
        public DateTimeOffset? StartedAt { get; set; }
        public DateTimeOffset? EndedAt { get; set; }
        public bool IsDvrEnabled { get; set; }
        public TimeSpan? MaxDvrDuration { get; set; }
        public bool IsLowLatency { get; set; }
        public LiveLatencyMode LatencyMode { get; set; } = LiveLatencyMode.Unknown;
        public TimeSpan? HeartbeatInterval { get; set; }
        public string? OfflineMessage { get; set; }
        public string? PlayabilityStatus { get; set; }
        public string? PlayabilityReason { get; set; }
        public PlaybackTrackingInfo? PlaybackTracking { get; set; }
        public VideoInteractivity? Interactivity { get; init; }
        public IReadOnlyList<FeaturedPromotion> FeaturedPromotions { get; init; } = [];
        public string? Category { get; set; }
        public bool? IsFamilySafe { get; set; }
        public bool? IsUnlisted { get; set; }
    }

    private static LiveLatencyMode ParseLatencyMode(string? raw, bool isLowLatency)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return isLowLatency ? LiveLatencyMode.Low : LiveLatencyMode.Unknown;
        if (raw.Contains("ULTRA_LOW", StringComparison.OrdinalIgnoreCase))
            return LiveLatencyMode.UltraLow;
        if (raw.Contains("LOW", StringComparison.OrdinalIgnoreCase))
            return LiveLatencyMode.Low;
        if (raw.Contains("NORMAL", StringComparison.OrdinalIgnoreCase))
            return LiveLatencyMode.Normal;
        return isLowLatency ? LiveLatencyMode.Low : LiveLatencyMode.Unknown;
    }

    private static bool TryGetLongFlexible(JsonElement element, string propertyName, out long value)
    {
        value = 0;
        if (!element.TryGetProperty(propertyName, out var prop))
            return false;
        if (prop.ValueKind == JsonValueKind.Number)
            return prop.TryGetInt64(out value);
        if (prop.ValueKind == JsonValueKind.String)
            return long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        return false;
    }
}