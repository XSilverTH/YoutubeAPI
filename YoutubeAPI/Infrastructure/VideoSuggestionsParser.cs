using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal static class VideoSuggestionsParser
{
    private static readonly ChannelId UnknownChannelId = new("UC0000000000000000000000");

    private static readonly HashSet<string> AdRenderers = new(StringComparer.Ordinal)
    {
        "adSlotRenderer",
        "promotedSparklesWebRenderer",
        "compactPromotedItemRenderer",
        "compactPromotedVideoRenderer",
        "displayAdRenderer",
        "companionAdRenderer",
        "inFeedAdLayoutRenderer",
        "statementBannerRenderer"
    };

    internal static VideoSuggestions Parse(
        VideoId videoId,
        JsonElement? playerRoot,
        JsonElement? nextRoot,
        VideoInteractivity? preParsedInteractivity = null)
    {
        var interactivity = preParsedInteractivity ?? MergeInteractivity(playerRoot, nextRoot);
        var featured = playerRoot is { ValueKind: JsonValueKind.Object } pr
            ? ParseFeaturedPromotions(pr)
            : [];

        AutoplaySuggestion? autoplay = null;
        PostVideoSuggestions? afterVideo = null;
        var sidebar = SidebarSuggestions.Empty;
        RelatedVideoLink? linkedVideo = null;

        if (nextRoot is { ValueKind: JsonValueKind.Object } nr)
        {
            afterVideo = ParseAfterVideo(nr);
            sidebar = ParseSidebar(nr, videoId, out var legacyAutoplayVideo);
            autoplay = ParseAutoplay(nr, sidebar, afterVideo, legacyAutoplayVideo);
            linkedVideo = ParseLinkedVideo(nr);
        }

        return new VideoSuggestions
        {
            VideoId = videoId,
            Autoplay = autoplay,
            EndScreen = interactivity.EndScreen,
            Cards = interactivity.Cards,
            FeaturedPromotions = featured,
            AfterVideo = afterVideo,
            Sidebar = sidebar,
            LinkedVideo = linkedVideo
        };
    }

    internal static AutoplaySuggestion? ParseAutoplay(JsonElement nextRoot, VideoId videoId)
    {
        var afterVideo = ParseAfterVideo(nextRoot);
        var sidebar = ParseSidebar(nextRoot, videoId, out var legacyAutoplayVideo);
        return ParseAutoplay(nextRoot, sidebar, afterVideo, legacyAutoplayVideo);
    }

    internal static PostVideoSuggestions? ParseAfterVideo(JsonElement nextRoot)
    {
        var wnes = nextRoot.GetPropertyOrDefault("playerOverlays")
            .GetPropertyOrDefault("playerOverlayRenderer")
            .GetPropertyOrDefault("endScreen")
            .GetPropertyOrDefault("watchNextEndScreenRenderer");

        if (wnes.ValueKind != JsonValueKind.Object)
            return null;

        var title = ReadOptionalText(wnes, "title");
        var items = new List<VideoSuggestionItem>();

        if (wnes.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in results.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                    continue;

                if (entry.TryGetProperty("endScreenVideoRenderer", out var videoEl))
                {
                    if (ParseEndScreenVideo(videoEl) is { } videoItem)
                        items.Add(videoItem);
                }
                else if (entry.TryGetProperty("endScreenPlaylistRenderer", out var playlistEl))
                {
                    if (ParseEndScreenPlaylist(playlistEl) is { } playlistItem)
                        items.Add(playlistItem);
                }
                else if (TryParseSuggestionLeaf(entry, shelfTitle: null) is { } genericItem)
                {
                    items.Add(genericItem);
                }
            }
        }

        return items.Count == 0 && title is null ? null : new PostVideoSuggestions(title, items);
    }

    internal static SidebarSuggestions ParseSidebar(JsonElement nextRoot, VideoId videoId) =>
        ParseSidebar(nextRoot, videoId, out _);

    internal static SidebarSuggestions ParseSidebar(
        JsonElement nextRoot,
        VideoId videoId,
        out VideoSummary? legacyAutoplayVideo)
    {
        legacyAutoplayVideo = null;
        var secondaryResults = nextRoot.GetPropertyOrDefault("contents")
            .GetPropertyOrDefault("twoColumnWatchNextResults")
            .GetPropertyOrDefault("secondaryResults")
            .GetPropertyOrDefault("secondaryResults");

        var results = secondaryResults.GetPropertyOrDefault("results");
        var topChipCloud = secondaryResults.GetPropertyOrDefault("relatedChipCloudRenderer");

        if (results.ValueKind != JsonValueKind.Array && topChipCloud.ValueKind != JsonValueKind.Object)
            return SidebarSuggestions.Empty;

        var items = new List<VideoSuggestionItem>();
        var filters = new List<RelatedSuggestionFilter>();
        string? continuationToken = null;
        string? trackingParams = null;

        if (topChipCloud.ValueKind == JsonValueKind.Object)
            ParseRelatedChips(topChipCloud, videoId, filters);

        if (results.ValueKind == JsonValueKind.Array)
        {
            CollectSidebarNodes(
                results,
                videoId,
                items,
                filters,
                ref continuationToken,
                ref trackingParams,
                ref legacyAutoplayVideo,
                shelfTitle: null,
                captureContinuation: true);
        }

        var selectedFilter = filters.FirstOrDefault(f => f.IsSelected)?.Title;
        var next = !string.IsNullOrEmpty(continuationToken)
            ? new RelatedSuggestionsContinuation(continuationToken, videoId.Value, selectedFilter, trackingParams)
            : null;

        return new SidebarSuggestions(items, filters, next);
    }

    internal static Page<VideoSuggestionItem, RelatedSuggestionsContinuation> ParseSidebarContinuation(
        JsonElement root,
        string? videoIdText,
        string? filterTitle)
    {
        var items = new List<VideoSuggestionItem>();
        var ignoredFilters = new List<RelatedSuggestionFilter>();
        string? continuationToken = null;
        string? trackingParams = null;
        VideoSummary? ignoredAutoplay = null;
        var parsedVideoId = VideoId.TryParse(videoIdText, out var vid) ? vid : default;

        CollectContinuationEndpoints(root, "onResponseReceivedEndpoints", parsedVideoId, items, ignoredFilters,
            ref continuationToken, ref trackingParams, ref ignoredAutoplay);
        CollectContinuationEndpoints(root, "onResponseReceivedActions", parsedVideoId, items, ignoredFilters,
            ref continuationToken, ref trackingParams, ref ignoredAutoplay);

        var legacyResults = root.GetPropertyOrDefault("continuationContents")
            .GetPropertyOrDefault("watchNextSecondaryResultsContinuation")
            .GetPropertyOrDefault("results");
        if (legacyResults.ValueKind == JsonValueKind.Array)
        {
            CollectSidebarNodes(
                legacyResults,
                parsedVideoId,
                items,
                ignoredFilters,
                ref continuationToken,
                ref trackingParams,
                ref ignoredAutoplay,
                shelfTitle: null,
                captureContinuation: true);
        }

        if (continuationToken is null)
        {
            var legacyCont = root.GetPropertyOrDefault("continuationContents")
                .GetPropertyOrDefault("watchNextSecondaryResultsContinuation")
                .GetPropertyOrDefault("continuations");
            if (legacyCont.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in legacyCont.EnumerateArray())
                {
                    var (tok, trk) = entry.ExtractContinuation();
                    if (!string.IsNullOrEmpty(tok))
                    {
                        continuationToken = tok;
                        trackingParams = trk;
                        break;
                    }
                }
            }
        }

        var next = !string.IsNullOrEmpty(continuationToken)
            ? new RelatedSuggestionsContinuation(continuationToken, videoIdText, filterTitle, trackingParams)
            : null;

        return new Page<VideoSuggestionItem, RelatedSuggestionsContinuation>(items, next);
    }

    internal static IReadOnlyList<FeaturedPromotion> ParseFeaturedPromotions(JsonElement playerRoot)
    {
        if (!playerRoot.TryGetProperty("annotations", out var annotations) || annotations.ValueKind != JsonValueKind.Array)
            return [];

        var list = new List<FeaturedPromotion>();
        foreach (var entry in annotations.EnumerateArray())
        {
            var expanded = entry.GetPropertyOrDefault("playerAnnotationsExpandedRenderer");
            if (expanded.ValueKind != JsonValueKind.Object)
                continue;

            var id = ReadOptionalText(expanded, "annotationId");
            var allowDismiss = ReadOptionalBool(expanded, "allowSwipeDismiss");

            if (expanded.TryGetProperty("featuredVideo", out var featuredVideo) &&
                featuredVideo.ValueKind == JsonValueKind.Object)
            {
                list.Add(ParseFeaturedEntry(FeaturedPromotionKind.Video, featuredVideo, id, allowDismiss));
            }

            if (expanded.TryGetProperty("featuredPlaylist", out var featuredPlaylist) &&
                featuredPlaylist.ValueKind == JsonValueKind.Object)
            {
                list.Add(ParseFeaturedEntry(FeaturedPromotionKind.Playlist, featuredPlaylist, id, allowDismiss));
            }

            if (expanded.TryGetProperty("featuredChannel", out var featuredChannel) &&
                featuredChannel.ValueKind == JsonValueKind.Object)
            {
                list.Add(ParseFeaturedChannel(featuredChannel, id, allowDismiss));
            }
        }

        return list;
    }

    internal static RelatedVideoLink? ParseLinkedVideo(JsonElement nextRoot)
    {
        var reelOverlay = nextRoot.GetPropertyOrDefault("overlay").GetPropertyOrDefault("reelPlayerOverlayRenderer");
        if (reelOverlay.ValueKind != JsonValueKind.Object)
            reelOverlay = nextRoot.GetPropertyOrDefault("playerOverlays").GetPropertyOrDefault("reelPlayerOverlayRenderer");
        if (reelOverlay.ValueKind != JsonValueKind.Object)
            return null;

        // 1. Direct relatedVideo / reelRelatedVideoRenderer
        var related = reelOverlay.GetPropertyOrDefault("relatedVideo");
        if (related.ValueKind == JsonValueKind.Object && TryExtractLinkedVideo(related) is { } fromRelated)
            return fromRelated;

        // 2. multiFormatLink (creator-pinned related video pill on Shorts)
        var multiFormat = reelOverlay.GetPropertyOrDefault("multiFormatLink");
        if (multiFormat.ValueKind == JsonValueKind.Object && TryExtractLinkedVideo(multiFormat) is { } fromMulti)
            return fromMulti;

        // 3. suggestedAction (only if it explicitly points to a watchEndpoint/reelWatchEndpoint video)
        var suggested = reelOverlay.GetPropertyOrDefault("suggestedAction");
        if (suggested.ValueKind == JsonValueKind.Object && TryExtractLinkedVideo(suggested) is { } fromAction)
            return fromAction;

        return null;
    }

    private static VideoInteractivity MergeInteractivity(JsonElement? playerRoot, JsonElement? nextRoot)
    {
        var playerInteractivity = playerRoot is { ValueKind: JsonValueKind.Object } pr
            ? VideoInteractivityParser.Parse(pr)
            : null;
        var nextInteractivity = nextRoot is { ValueKind: JsonValueKind.Object } nr
            ? VideoInteractivityParser.Parse(nr, watchNext: true)
            : null;
        return VideoInteractivityParser.Merge(playerInteractivity, nextInteractivity);
    }

    internal static AutoplaySuggestion? ParseAutoplay(
        JsonElement nextRoot,
        SidebarSuggestions sidebar,
        PostVideoSuggestions? afterVideo,
        VideoSummary? legacyAutoplayVideo)
    {
        var playerOverlay = nextRoot.GetPropertyOrDefault("playerOverlays").GetPropertyOrDefault("playerOverlayRenderer");
        var overlayAutoplay = playerOverlay.GetPropertyOrDefault("autoplay").GetPropertyOrDefault("playerOverlayAutoplayRenderer");

        bool? isEnabled = null;
        var autonavToggle = playerOverlay.GetPropertyOrDefault("autonavToggle")
            .GetPropertyOrDefault("autoplaySwitchButtonRenderer");
        if (autonavToggle.ValueKind == JsonValueKind.Object)
            isEnabled = ReadOptionalBool(autonavToggle, "enabled");

        var tcAutoplay = nextRoot.GetPropertyOrDefault("contents")
            .GetPropertyOrDefault("twoColumnWatchNextResults")
            .GetPropertyOrDefault("autoplay")
            .GetPropertyOrDefault("autoplay");

        var tcCountdown = ReadSeconds(tcAutoplay, "countDownSecs");
        var tcWatchEndpoint = ExtractAutoplaySetWatchEndpoint(tcAutoplay);

        VideoId? videoId = null;
        PlaylistId? playlistId = null;
        int? playlistIndex = null;
        TimeSpan? startOffset = null;
        string? label = null;
        TimeSpan? countdown = null;
        TimeSpan? fullscreenCountdown = null;
        bool? preferImmediate = null;

        VideoSummary? overlaySummary = null;

        if (overlayAutoplay.ValueKind == JsonValueKind.Object)
        {
            label = ReadOptionalText(overlayAutoplay, "title");
            countdown = ReadSeconds(overlayAutoplay, "countDownSecs");
            fullscreenCountdown = ReadSeconds(overlayAutoplay, "countDownSecsForFullscreen");
            preferImmediate = ReadOptionalBool(overlayAutoplay, "preferImmediateRedirect");

            var nextEndpoint = overlayAutoplay.GetPropertyOrDefault("nextButton")
                .GetPropertyOrDefault("buttonRenderer")
                .GetPropertyOrDefault("navigationEndpoint")
                .GetPropertyOrDefault("watchEndpoint");
            if (nextEndpoint.ValueKind != JsonValueKind.Object)
                nextEndpoint = overlayAutoplay.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");

            var rawVideoId = ReadOptionalText(overlayAutoplay, "videoId") ?? ReadOptionalText(nextEndpoint, "videoId");
            if (VideoId.TryParse(rawVideoId, out var parsedId))
                videoId = parsedId;

            ExtractWatchEndpointContext(nextEndpoint, ref playlistId, ref playlistIndex, ref startOffset);

            if (videoId is { } vid)
            {
                var title = ReadOptionalText(overlayAutoplay, "videoTitle") ?? string.Empty;
                var thumbnails = overlayAutoplay.GetThumbnails("background");
                if (thumbnails.Count == 0)
                    thumbnails = overlayAutoplay.GetThumbnails("thumbnail");

                var channel = ParseBylineChannel(overlayAutoplay.GetPropertyOrDefault("byline"));
                var duration = InnerTubeElement.ParseVideoDuration(overlayAutoplay);
                var publishedText = ReadOptionalText(overlayAutoplay, "publishedTimeText");
                var publishedAt = publishedText is null ? null : InnerTubeElement.ParseRelativeDate(publishedText);
                var viewText = ReadOptionalText(overlayAutoplay, "shortViewCountText") ??
                               ReadOptionalText(overlayAutoplay, "viewCountText");
                var viewCount = viewText is null ? null : InnerTubeElement.ParseCount(viewText);

                overlaySummary = new VideoSummary(
                    vid,
                    title,
                    channel,
                    duration,
                    new Uri($"https://www.youtube.com/watch?v={vid}"),
                    thumbnails,
                    publishedText,
                    publishedAt,
                    false,
                    new VideoStatistics(viewCount, null, null))
                {
                    Channels = channel.Id != UnknownChannelId ? [channel] : []
                };
            }
        }

        if (tcWatchEndpoint.ValueKind == JsonValueKind.Object)
        {
            if (videoId is null && VideoId.TryParse(ReadOptionalText(tcWatchEndpoint, "videoId"), out var tcVid))
                videoId = tcVid;
            ExtractWatchEndpointContext(tcWatchEndpoint, ref playlistId, ref playlistIndex, ref startOffset);
        }

        countdown ??= tcCountdown;

        VideoSummary? matched = null;
        if (videoId is { } targetId)
        {
            matched = FindMatchingVideo(targetId, sidebar.Items)
                      ?? (afterVideo is null ? null : FindMatchingVideo(targetId, afterVideo.Items));
        }

        VideoSummary? finalVideo;
        if (overlaySummary is not null)
        {
            finalVideo = matched is null ? overlaySummary : EnrichVideoSummary(overlaySummary, matched);
        }
        else if (matched is not null)
        {
            finalVideo = matched;
        }
        else if (videoId is { } fallbackId)
        {
            finalVideo = new VideoSummary(
                fallbackId,
                string.Empty,
                new ChannelSummary(UnknownChannelId, "Unknown", null, new Uri("https://www.youtube.com"), [], false, null),
                null,
                new Uri($"https://www.youtube.com/watch?v={fallbackId}"),
                [],
                null,
                null,
                false,
                new VideoStatistics(null, null, null));
        }
        else if (legacyAutoplayVideo is not null)
        {
            finalVideo = legacyAutoplayVideo;
        }
        else
        {
            return null;
        }

        return new AutoplaySuggestion(finalVideo, countdown, fullscreenCountdown)
        {
            Label = label,
            PlaylistId = playlistId,
            PlaylistIndex = playlistIndex,
            StartOffset = startOffset,
            PreferImmediateTransition = preferImmediate,
            IsEnabled = isEnabled
        };
    }

    private static JsonElement ExtractAutoplaySetWatchEndpoint(JsonElement tcAutoplay)
    {
        if (tcAutoplay.ValueKind != JsonValueKind.Object ||
            !tcAutoplay.TryGetProperty("sets", out var sets) ||
            sets.ValueKind != JsonValueKind.Array)
            return default;

        JsonElement fallback = default;
        foreach (var set in sets.EnumerateArray())
        {
            var ep = set.GetPropertyOrDefault("autoplayVideo").GetPropertyOrDefault("watchEndpoint");
            if (ep.ValueKind != JsonValueKind.Object)
                continue;

            var mode = ReadOptionalText(set, "mode");
            if (string.Equals(mode, "NORMAL", StringComparison.OrdinalIgnoreCase))
                return ep;
            if (fallback.ValueKind != JsonValueKind.Object)
                fallback = ep;
        }

        return fallback;
    }

    private static void ExtractWatchEndpointContext(
        JsonElement watchEndpoint,
        ref PlaylistId? playlistId,
        ref int? playlistIndex,
        ref TimeSpan? startOffset)
    {
        if (watchEndpoint.ValueKind != JsonValueKind.Object)
            return;

        if (playlistId is null && PlaylistId.TryParse(ReadOptionalText(watchEndpoint, "playlistId"), out var pid))
            playlistId = pid;
        playlistIndex ??= VideoInteractivityParser.Integer(watchEndpoint, "index");
        startOffset ??= VideoInteractivityParser.Time(watchEndpoint, "startTimeSeconds", TimeSpan.TicksPerSecond);
    }

    private static VideoSummary? FindMatchingVideo(VideoId id, IReadOnlyList<VideoSuggestionItem> items)
    {
        foreach (var item in items)
            if (item is SuggestedVideo sv && sv.Video.Id == id)
                return sv.Video;
        return null;
    }

    private static VideoSummary EnrichVideoSummary(VideoSummary primary, VideoSummary secondary)
    {
        var channel = primary.Channel.Id == UnknownChannelId && secondary.Channel.Id != UnknownChannelId
            ? secondary.Channel
            : primary.Channel with
            {
                Handle = primary.Channel.Handle ?? secondary.Channel.Handle,
                Thumbnails = primary.Channel.Thumbnails.Count > 0 ? primary.Channel.Thumbnails : secondary.Channel.Thumbnails,
                IsVerified = primary.Channel.IsVerified || secondary.Channel.IsVerified
            };

        return primary with
        {
            Title = string.IsNullOrWhiteSpace(primary.Title) ? secondary.Title : primary.Title,
            Channel = channel,
            Channels = primary.Channels.Count > 0 ? primary.Channels : secondary.Channels,
            Duration = primary.Duration ?? secondary.Duration,
            Thumbnails = primary.Thumbnails.Count > 0 ? primary.Thumbnails : secondary.Thumbnails,
            PublishedText = primary.PublishedText ?? secondary.PublishedText,
            PublishedAt = primary.PublishedAt ?? secondary.PublishedAt,
            IsShort = primary.IsShort || secondary.IsShort,
            Statistics = new VideoStatistics(
                primary.Statistics.ViewCount ?? secondary.Statistics.ViewCount,
                primary.Statistics.LikeCount ?? secondary.Statistics.LikeCount,
                primary.Statistics.CommentCount ?? secondary.Statistics.CommentCount),
            PlaybackProgress = primary.PlaybackProgress ?? secondary.PlaybackProgress,
            LiveState = primary.LiveState != LiveBroadcastState.None ? primary.LiveState : secondary.LiveState,
            ConcurrentViewers = primary.ConcurrentViewers ?? secondary.ConcurrentViewers,
            ScheduledStartTime = primary.ScheduledStartTime ?? secondary.ScheduledStartTime
        };
    }

    private static SuggestedVideo? ParseEndScreenVideo(JsonElement el)
    {
        var rawId = ReadOptionalText(el, "videoId");
        if (!VideoId.TryParse(rawId, out var videoId))
            return null;

        var title = ReadOptionalText(el, "title") ?? string.Empty;
        var thumbnails = el.GetThumbnails("thumbnail");
        var byline = el.GetPropertyOrDefault("shortBylineText");
        if (byline.ValueKind != JsonValueKind.Object)
            byline = el.GetPropertyOrDefault("longBylineText");
        if (byline.ValueKind != JsonValueKind.Object)
            byline = el.GetPropertyOrDefault("ownerText");

        var channel = ParseBylineChannel(byline, el.IsVerified());
        var duration = ReadSeconds(el, "lengthInSeconds") ?? InnerTubeElement.ParseVideoDuration(el);
        var publishedText = ReadOptionalText(el, "publishedTimeText");
        var publishedAt = publishedText is null ? null : InnerTubeElement.ParseRelativeDate(publishedText);
        var viewText = ReadOptionalText(el, "shortViewCountText") ?? ReadOptionalText(el, "viewCountText");
        var viewCount = viewText is null ? null : InnerTubeElement.ParseCount(viewText);

        var watchEndpoint = el.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");
        var playlistId = PlaylistId.TryParse(ReadOptionalText(watchEndpoint, "playlistId"), out var pid)
            ? (PlaylistId?)pid
            : null;

        var summary = new VideoSummary(
            videoId,
            title,
            channel,
            duration,
            new Uri($"https://www.youtube.com/watch?v={videoId}"),
            thumbnails,
            publishedText,
            publishedAt,
            false,
            new VideoStatistics(viewCount, null, null))
        {
            Channels = channel.Id != UnknownChannelId ? [channel] : [],
            PlaybackProgress = InnerTubeElement.ParsePlaybackProgress(el)
        };

        return new SuggestedVideo(summary) { PlaylistId = playlistId };
    }

    private static SuggestedPlaylist? ParseEndScreenPlaylist(JsonElement el)
    {
        var rawId = ReadOptionalText(el, "playlistId");
        if (!PlaylistId.TryParse(rawId, out var playlistId))
            return null;

        var title = ReadOptionalText(el, "title") ?? string.Empty;
        var thumbnails = el.GetThumbnails("thumbnail");
        var countText = ReadOptionalText(el, "videoCount") ?? ReadOptionalText(el, "videoCountText");
        var itemCount = countText is null ? null : (int?)InnerTubeElement.ParseCount(countText);

        var byline = el.GetPropertyOrDefault("longBylineText");
        if (byline.ValueKind != JsonValueKind.Object)
            byline = el.GetPropertyOrDefault("shortBylineText");
        var author = byline.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(byline.GetText())
            ? ParseBylineChannel(byline, el.IsVerified())
            : null;

        var watchEndpoint = el.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");
        var entryVideoId = VideoId.TryParse(ReadOptionalText(watchEndpoint, "videoId"), out var vid)
            ? (VideoId?)vid
            : null;

        var kind = PlaylistsHandler.InferPlaylistKind(playlistId, countText, el);
        var playlist = new PlaylistSummary(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={playlistId}"),
            author,
            itemCount,
            thumbnails)
        {
            Kind = kind
        };

        return new SuggestedPlaylist(playlist) { EntryVideoId = entryVideoId };
    }

    private static void CollectContinuationEndpoints(
        JsonElement root,
        string propertyName,
        VideoId videoId,
        List<VideoSuggestionItem> items,
        List<RelatedSuggestionFilter> filters,
        ref string? continuationToken,
        ref string? trackingParams,
        ref VideoSummary? legacyAutoplayVideo)
    {
        if (!root.TryGetProperty(propertyName, out var endpoints) || endpoints.ValueKind != JsonValueKind.Array)
            return;

        foreach (var ep in endpoints.EnumerateArray())
        {
            if (ep.TryGetProperty("appendContinuationItemsAction", out var append) &&
                append.TryGetProperty("continuationItems", out var appendItems) &&
                appendItems.ValueKind == JsonValueKind.Array)
            {
                CollectSidebarNodes(appendItems, videoId, items, filters, ref continuationToken, ref trackingParams,
                    ref legacyAutoplayVideo, shelfTitle: null, captureContinuation: true);
            }

            if (ep.TryGetProperty("reloadContinuationItemsCommand", out var reload) &&
                reload.TryGetProperty("continuationItems", out var reloadItems) &&
                reloadItems.ValueKind == JsonValueKind.Array)
            {
                CollectSidebarNodes(reloadItems, videoId, items, filters, ref continuationToken, ref trackingParams,
                    ref legacyAutoplayVideo, shelfTitle: null, captureContinuation: true);
            }
        }
    }

    private static void CollectSidebarNodes(
        JsonElement array,
        VideoId videoId,
        List<VideoSuggestionItem> items,
        List<RelatedSuggestionFilter> filters,
        ref string? continuationToken,
        ref string? trackingParams,
        ref VideoSummary? legacyAutoplayVideo,
        string? shelfTitle,
        bool captureContinuation)
    {
        if (array.ValueKind != JsonValueKind.Array)
            return;

        foreach (var entry in array.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;

            if (IsAdContainer(entry))
                continue;

            // Filter chip cloud (never treat chip continuations as sidebar page continuations!)
            if (entry.TryGetProperty("relatedChipCloudRenderer", out var chipCloud))
            {
                ParseRelatedChips(chipCloud, videoId, filters);
                continue;
            }

            // Pagination token
            if (entry.TryGetProperty("continuationItemRenderer", out _))
            {
                if (captureContinuation)
                {
                    var (tok, trk) = entry.ExtractContinuation();
                    if (!string.IsNullOrEmpty(tok))
                    {
                        continuationToken = tok;
                        trackingParams = trk;
                    }
                }
                continue;
            }

            // Wrapper sections
            if (entry.TryGetProperty("itemSectionRenderer", out var isr))
            {
                if (isr.TryGetProperty("header", out var header) &&
                    header.TryGetProperty("relatedChipCloudRenderer", out var headerChips))
                {
                    ParseRelatedChips(headerChips, videoId, filters);
                }

                if (isr.TryGetProperty("contents", out var isrContents))
                {
                    CollectSidebarNodes(isrContents, videoId, items, filters, ref continuationToken, ref trackingParams,
                        ref legacyAutoplayVideo, shelfTitle, captureContinuation);
                }
                continue;
            }

            if (entry.TryGetProperty("compactAutoplayRenderer", out var compactAutoplay) &&
                compactAutoplay.TryGetProperty("contents", out var autoplayContents))
            {
                var beforeCount = items.Count;
                CollectSidebarNodes(autoplayContents, videoId, items, filters, ref continuationToken, ref trackingParams,
                    ref legacyAutoplayVideo, shelfTitle, captureContinuation: false);
                if (legacyAutoplayVideo is null && items.Count > beforeCount && items[beforeCount] is SuggestedVideo sv)
                    legacyAutoplayVideo = sv.Video;
                continue;
            }

            // Grouped shelves (for example: Related Shorts shelf)
            if (TryUnwrapShelf(entry, out var nestedTitle, out var shelfArray))
            {
                string? ignoredTok = null;
                string? ignoredTrk = null;
                CollectSidebarNodes(shelfArray, videoId, items, filters, ref ignoredTok, ref ignoredTrk,
                    ref legacyAutoplayVideo, nestedTitle ?? shelfTitle, captureContinuation: false);
                continue;
            }

            // Leaf suggestion items
            if (TryParseSuggestionLeaf(entry, shelfTitle) is { } leaf)
                items.Add(leaf);
        }
    }

    private static bool IsAdContainer(JsonElement entry)
    {
        foreach (var prop in entry.EnumerateObject())
            if (AdRenderers.Contains(prop.Name))
                return true;
        return false;
    }

    private static bool TryUnwrapShelf(JsonElement entry, out string? title, out JsonElement itemsArray)
    {
        title = null;
        itemsArray = default;

        if (entry.TryGetProperty("reelShelfRenderer", out var reelShelf))
        {
            title = ReadOptionalText(reelShelf, "title");
            itemsArray = reelShelf.GetPropertyOrDefault("items");
            return itemsArray.ValueKind == JsonValueKind.Array;
        }

        if (entry.TryGetProperty("gridShelfViewModel", out var gridShelf))
        {
            var header = gridShelf.GetPropertyOrDefault("header");
            title = ReadOptionalText(header.GetPropertyOrDefault("sectionHeaderViewModel"), "headline")
                    ?? ReadOptionalText(header.GetPropertyOrDefault("shelfHeaderViewModel"), "title")
                    ?? ReadOptionalText(gridShelf, "title");
            itemsArray = gridShelf.GetPropertyOrDefault("contents");
            return itemsArray.ValueKind == JsonValueKind.Array;
        }

        if (entry.TryGetProperty("richShelfRenderer", out var richShelf))
        {
            title = ReadOptionalText(richShelf, "title");
            itemsArray = richShelf.GetPropertyOrDefault("contents");
            return itemsArray.ValueKind == JsonValueKind.Array;
        }

        if (entry.TryGetProperty("shelfRenderer", out var shelf))
        {
            title = ReadOptionalText(shelf, "title");
            var content = shelf.GetPropertyOrDefault("content");
            if (content.TryGetProperty("horizontalListRenderer", out var hlr))
                itemsArray = hlr.GetPropertyOrDefault("items");
            else if (content.TryGetProperty("verticalListRenderer", out var vlr))
                itemsArray = vlr.GetPropertyOrDefault("items");
            else if (content.TryGetProperty("expandedShelfContentsRenderer", out var escr))
                itemsArray = escr.GetPropertyOrDefault("items");
            return itemsArray.ValueKind == JsonValueKind.Array;
        }

        if (entry.TryGetProperty("horizontalListRenderer", out var directHlr))
        {
            itemsArray = directHlr.GetPropertyOrDefault("items");
            return itemsArray.ValueKind == JsonValueKind.Array;
        }

        if (entry.TryGetProperty("richItemRenderer", out var richItem) &&
            richItem.TryGetProperty("content", out var richContent) &&
            richContent.ValueKind == JsonValueKind.Object)
        {
            return false; // handled via TryParseSuggestionLeaf
        }

        return false;
    }

    private static VideoSuggestionItem? TryParseSuggestionLeaf(JsonElement entry, string? shelfTitle)
    {
        if (entry.TryGetProperty("richItemRenderer", out var richItem) &&
            richItem.TryGetProperty("content", out var richContent) &&
            richContent.ValueKind == JsonValueKind.Object)
        {
            entry = richContent;
        }

        if (entry.TryGetProperty("lockupViewModel", out var lockup))
            return ParseLockupSuggestion(lockup, shelfTitle);

        if (entry.TryGetProperty("compactVideoRenderer", out var cvr) ||
            entry.TryGetProperty("videoRenderer", out cvr) ||
            entry.TryGetProperty("videoWithContextRenderer", out cvr) ||
            entry.TryGetProperty("compactMovieRenderer", out cvr))
        {
            var summary = SearchHandler.ParseVideoSummary(cvr);
            if (summary is null) return null;
            var watchEp = cvr.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");
            var playlistId = PlaylistId.TryParse(ReadOptionalText(watchEp, "playlistId"), out var pid)
                ? (PlaylistId?)pid
                : null;
            return new SuggestedVideo(summary) { PlaylistId = playlistId, ShelfTitle = shelfTitle };
        }

        if (entry.TryGetProperty("compactPlaylistRenderer", out var cpr) ||
            entry.TryGetProperty("playlistRenderer", out cpr))
        {
            var playlist = SearchHandler.ParsePlaylistSummary(cpr);
            if (playlist is null) return null;
            var watchEp = cpr.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");
            var entryVideoId = VideoId.TryParse(ReadOptionalText(watchEp, "videoId"), out var vid)
                ? (VideoId?)vid
                : null;
            return new SuggestedPlaylist(playlist) { EntryVideoId = entryVideoId, ShelfTitle = shelfTitle };
        }

        if (entry.TryGetProperty("compactRadioRenderer", out var crr))
            return ParseCompactRadio(crr, shelfTitle);

        if (entry.TryGetProperty("shortsLockupViewModel", out var shortsVm))
            return ParseShortsLockup(shortsVm, shelfTitle);

        if (entry.TryGetProperty("reelItemRenderer", out var reelItem))
            return ParseReelItem(reelItem, shelfTitle);

        return null;
    }

    private static VideoSuggestionItem? ParseLockupSuggestion(JsonElement lockup, string? shelfTitle)
    {
        var parsed = SearchHandler.ParseLockupViewModel(lockup);
        var watchEndpoint = lockup.GetPropertyOrDefault("rendererContext")
            .GetPropertyOrDefault("commandContext")
            .GetPropertyOrDefault("onTap")
            .GetPropertyOrDefault("innertubeCommand")
            .GetPropertyOrDefault("watchEndpoint");

        switch (parsed)
        {
            case VideoSearchResult vsr:
            {
                var playlistId = PlaylistId.TryParse(ReadOptionalText(watchEndpoint, "playlistId"), out var pid)
                    ? (PlaylistId?)pid
                    : null;
                return new SuggestedVideo(vsr.Video) { PlaylistId = playlistId, ShelfTitle = shelfTitle };
            }
            case PlaylistSearchResult psr:
            {
                var entryVideoId = VideoId.TryParse(ReadOptionalText(watchEndpoint, "videoId"), out var vid)
                    ? (VideoId?)vid
                    : null;
                return new SuggestedPlaylist(psr.Playlist) { EntryVideoId = entryVideoId, ShelfTitle = shelfTitle };
            }
            default:
                return null;
        }
    }

    private static SuggestedPlaylist? ParseCompactRadio(JsonElement crr, string? shelfTitle)
    {
        var rawId = ReadOptionalText(crr, "playlistId");
        var watchEp = crr.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("watchEndpoint");
        rawId ??= ReadOptionalText(watchEp, "playlistId");
        if (!PlaylistId.TryParse(rawId, out var playlistId))
            return null;

        var title = ReadOptionalText(crr, "title") ?? string.Empty;
        var thumbnails = crr.GetThumbnails("thumbnail");
        var countText = ReadOptionalText(crr, "videoCountShortText") ?? ReadOptionalText(crr, "videoCountText");
        var itemCount = countText is null ? null : (int?)InnerTubeElement.ParseCount(countText);

        var byline = crr.GetPropertyOrDefault("longBylineText");
        if (byline.ValueKind != JsonValueKind.Object)
            byline = crr.GetPropertyOrDefault("shortBylineText");
        var author = byline.ValueKind == JsonValueKind.Object && !string.IsNullOrWhiteSpace(byline.GetText())
            ? ParseBylineChannel(byline, crr.IsVerified())
            : null;

        var entryVideoId = VideoId.TryParse(ReadOptionalText(watchEp, "videoId"), out var vid)
            ? (VideoId?)vid
            : null;

        var playlist = new PlaylistSummary(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={playlistId}"),
            author,
            itemCount,
            thumbnails)
        {
            Kind = PlaylistKind.Mix
        };

        return new SuggestedPlaylist(playlist) { EntryVideoId = entryVideoId, ShelfTitle = shelfTitle };
    }

    private static SuggestedVideo? ParseShortsLockup(JsonElement vm, string? shelfTitle)
    {
        var onTap = vm.GetPropertyOrDefault("onTap").GetPropertyOrDefault("innertubeCommand");
        var reelEp = onTap.GetPropertyOrDefault("reelWatchEndpoint");
        var rawId = ReadOptionalText(reelEp, "videoId")
                    ?? ReadOptionalText(onTap.GetPropertyOrDefault("watchEndpoint"), "videoId")
                    ?? ReadOptionalText(vm, "entityId");
        if (rawId is not null && rawId.StartsWith("shorts-shelf-item-", StringComparison.Ordinal))
            rawId = rawId["shorts-shelf-item-".Length..];

        if (!VideoId.TryParse(rawId, out var videoId))
            return null;

        var overlay = vm.GetPropertyOrDefault("overlayMetadata");
        var title = ReadOptionalText(overlay, "primaryText") ?? ReadOptionalText(vm, "accessibilityText") ?? string.Empty;
        var viewText = ReadOptionalText(overlay, "secondaryText");
        var viewCount = viewText is null ? null : InnerTubeElement.ParseCount(viewText);
        var thumbnails = vm.GetThumbnails("thumbnail");

        var summary = new VideoSummary(
            videoId,
            title,
            new ChannelSummary(UnknownChannelId, "Unknown", null, new Uri("https://www.youtube.com"), [], false, null),
            null,
            new Uri($"https://www.youtube.com/shorts/{videoId}"),
            thumbnails,
            null,
            null,
            true,
            new VideoStatistics(viewCount, null, null));

        return new SuggestedVideo(summary) { ShelfTitle = shelfTitle };
    }

    private static SuggestedVideo? ParseReelItem(JsonElement reelItem, string? shelfTitle)
    {
        var rawId = ReadOptionalText(reelItem, "videoId")
                    ?? ReadOptionalText(reelItem.GetPropertyOrDefault("navigationEndpoint").GetPropertyOrDefault("reelWatchEndpoint"), "videoId");
        if (!VideoId.TryParse(rawId, out var videoId))
            return null;

        var title = ReadOptionalText(reelItem, "headline") ?? ReadOptionalText(reelItem, "title") ?? string.Empty;
        var viewText = ReadOptionalText(reelItem, "viewCountText");
        var viewCount = viewText is null ? null : InnerTubeElement.ParseCount(viewText);
        var thumbnails = reelItem.GetThumbnails("thumbnail");

        var summary = new VideoSummary(
            videoId,
            title,
            new ChannelSummary(UnknownChannelId, "Unknown", null, new Uri("https://www.youtube.com"), [], false, null),
            null,
            new Uri($"https://www.youtube.com/shorts/{videoId}"),
            thumbnails,
            null,
            null,
            true,
            new VideoStatistics(viewCount, null, null));

        return new SuggestedVideo(summary) { ShelfTitle = shelfTitle };
    }

    private static void ParseRelatedChips(JsonElement chipCloudContainer, VideoId videoId, List<RelatedSuggestionFilter> filters)
    {
        var chips = chipCloudContainer.GetPropertyOrDefault("content")
            .GetPropertyOrDefault("chipCloudRenderer")
            .GetPropertyOrDefault("chips");

        if (chips.ValueKind != JsonValueKind.Array)
            return;

        foreach (var entry in chips.EnumerateArray())
        {
            var chip = entry.GetPropertyOrDefault("chipCloudChipRenderer");
            if (chip.ValueKind != JsonValueKind.Object)
                continue;

            var title = ReadOptionalText(chip, "text");
            if (string.IsNullOrWhiteSpace(title))
                continue;

            if (filters.Any(f => string.Equals(f.Title, title, StringComparison.OrdinalIgnoreCase)))
                continue;

            var isSelected = ReadOptionalBool(chip, "isSelected") ?? false;
            var nav = chip.GetPropertyOrDefault("navigationEndpoint");
            var token = ReadOptionalText(nav.GetPropertyOrDefault("continuationCommand"), "token")
                        ?? ReadOptionalText(chip.GetPropertyOrDefault("onTapCommand").GetPropertyOrDefault("continuationCommand"), "token");

            var isCachedAll = nav.GetPropertyOrDefault("relatedChipCommand").ValueKind == JsonValueKind.Object;
            if (string.IsNullOrWhiteSpace(token) && !isCachedAll && !isSelected)
                continue;

            filters.Add(new RelatedSuggestionFilter(
                title,
                isSelected,
                new RelatedSuggestionFilterTarget(videoId, string.IsNullOrWhiteSpace(token) ? null : token)));
        }
    }

    private static FeaturedPromotion ParseFeaturedEntry(
        FeaturedPromotionKind kind,
        JsonElement node,
        string? id,
        bool? allowDismiss)
    {
        var window = VideoInteractivityParser.Window(node, "startTimeMs", "endTimeMs");
        var title = ReadOptionalText(node, "title") ?? ReadOptionalText(node, "promoTitle");
        var thumbnails = node.GetThumbnails("thumbnails");
        if (thumbnails.Count == 0)
            thumbnails = node.GetThumbnails("thumbnail");
        var destination = VideoInteractivityParser.Destination(node.GetPropertyOrDefault("navigationEndpoint"), kind.ToString());

        return new FeaturedPromotion(kind, title, window, thumbnails, destination)
        {
            Id = id,
            AllowDismiss = allowDismiss
        };
    }

    private static FeaturedPromotion ParseFeaturedChannel(JsonElement node, string? id, bool? allowDismiss)
    {
        var window = VideoInteractivityParser.Window(node, "startTimeMs", "endTimeMs");
        var title = ReadOptionalText(node, "channelName") ?? ReadOptionalText(node, "title");
        var thumbnails = node.GetThumbnails("watermark");
        if (thumbnails.Count == 0)
            thumbnails = node.GetThumbnails("thumbnails");

        var endpoint = node.GetPropertyOrDefault("navigationEndpoint");
        var destination = VideoInteractivityParser.Destination(endpoint, "featuredChannel");
        if (destination is null)
        {
            var subChannelId = ReadOptionalText(
                node.GetPropertyOrDefault("subscribeButton").GetPropertyOrDefault("subscribeButtonRenderer"),
                "channelId");
            if (ChannelId.TryParse(subChannelId, out var cid))
                destination = new ChannelDestination(cid) { Url = new Uri($"https://www.youtube.com/channel/{cid}") };
        }

        return new FeaturedPromotion(FeaturedPromotionKind.Channel, title, window, thumbnails, destination)
        {
            Id = id,
            AllowDismiss = allowDismiss
        };
    }

    private static RelatedVideoLink? TryExtractLinkedVideo(JsonElement node, int depth = 0)
    {
        if (depth > 6 || node.ValueKind != JsonValueKind.Object)
            return null;

        // Check if this node directly holds a watch/reel command
        var command = node.GetPropertyOrDefault("command");
        if (command.ValueKind == JsonValueKind.Object &&
            command.TryGetProperty("innertubeCommand", out var innerCommand) &&
            innerCommand.ValueKind == JsonValueKind.Object)
        {
            command = innerCommand;
        }
        if (command.ValueKind != JsonValueKind.Object)
            command = node.GetPropertyOrDefault("navigationEndpoint");
        if (command.ValueKind != JsonValueKind.Object)
            command = node.GetPropertyOrDefault("onTap").GetPropertyOrDefault("innertubeCommand");

        if (command.ValueKind == JsonValueKind.Object)
        {
            var watchEp = command.GetPropertyOrDefault("watchEndpoint");
            if (VideoId.TryParse(ReadOptionalText(watchEp, "videoId"), out var watchVid))
            {
                var title = ReadOptionalText(node, "title") ?? ReadOptionalText(node, "text") ?? ReadOptionalText(node, "label");
                var thumbs = node.GetThumbnails("thumbnail");
                return new RelatedVideoLink(watchVid, title, new Uri($"https://www.youtube.com/watch?v={watchVid}"), thumbs);
            }

            var reelEp = command.GetPropertyOrDefault("reelWatchEndpoint");
            if (VideoId.TryParse(ReadOptionalText(reelEp, "videoId"), out var reelVid))
            {
                var title = ReadOptionalText(node, "title") ?? ReadOptionalText(node, "text") ?? ReadOptionalText(node, "label");
                var thumbs = node.GetThumbnails("thumbnail");
                return new RelatedVideoLink(reelVid, title, new Uri($"https://www.youtube.com/shorts/{reelVid}"), thumbs);
            }
        }

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                var found = TryExtractLinkedVideo(prop.Value, depth + 1);
                if (found is not null)
                {
                    if (found.Title is null)
                    {
                        var parentTitle = ReadOptionalText(node, "title") ?? ReadOptionalText(node, "text");
                        if (parentTitle is not null)
                            found = found with { Title = parentTitle };
                    }
                    if (found.Thumbnails.Count == 0)
                    {
                        var parentThumbs = node.GetThumbnails("thumbnail");
                        if (parentThumbs.Count > 0)
                            found = found with { Thumbnails = parentThumbs };
                    }
                    return found;
                }
            }
        }

        return null;
    }

    private static ChannelSummary ParseBylineChannel(JsonElement byline, bool isVerified = false)
    {
        var title = byline.ValueKind == JsonValueKind.Object ? byline.GetText() : string.Empty;
        if (string.IsNullOrWhiteSpace(title))
            title = "Unknown";

        var browseId = byline.ValueKind == JsonValueKind.Object ? byline.FindBrowseId() : null;
        var hasId = ChannelId.TryParse(browseId, out var channelId);
        if (!hasId)
            channelId = UnknownChannelId;

        var handle = byline.ValueKind == JsonValueKind.Object
            ? SearchHandler.ExtractHandleFromElement(byline)
            : null;
        var url = hasId
            ? new Uri($"https://www.youtube.com/channel/{channelId}")
            : new Uri("https://www.youtube.com");

        return new ChannelSummary(
            channelId,
            title,
            handle,
            url,
            [],
            isVerified || (byline.ValueKind == JsonValueKind.Object && byline.IsVerified()),
            null);
    }

    private static TimeSpan? ReadSeconds(JsonElement node, string propertyName) =>
        VideoInteractivityParser.Time(node, propertyName, TimeSpan.TicksPerSecond);

    private static string? ReadOptionalText(JsonElement node, string propertyName)
    {
        if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(propertyName, out var prop))
            return null;
        var text = prop.GetText(string.Empty);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static bool? ReadOptionalBool(JsonElement node, string propertyName) =>
        node.GetPropertyOrDefault(propertyName).ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
}
