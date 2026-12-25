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

internal sealed class SearchHandler(InnerTubeSession session) : IYouTubeSearchHandler
{
    private static readonly string[] BylinePropertyNames = ["ownerText", "longBylineText", "shortBylineText"];

    public async Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Query))
            throw new ArgumentException("Search query cannot be empty or whitespace.", nameof(request));

        var searchParams = request.Kind switch
        {
            SearchKind.Video => "EgIQAQ%3D%3D",
            SearchKind.Channel => "EgIQAg%3D%3D",
            SearchKind.Playlist => "EgIQAz%3D%3D",
            SearchKind.Live => "EgJAAQ%3D%3D",
            _ => null
        };

        using var doc = await session.PostInnerTubeAsync(
            "search",
            writer =>
            {
                writer.WriteString("query", request.Query);
                if (!string.IsNullOrEmpty(searchParams)) writer.WriteString("params", searchParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParseSearchResponse(doc.RootElement, request.Query, request.Kind));
    }

    public async Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "search",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParseSearchResponse(doc.RootElement, continuation.Query, continuation.Kind));
    }

    internal static Page<SearchResult, SearchContinuation> ParseSearchResponse(JsonElement root, string? query,
        SearchKind kind)
    {
        var items = new List<SearchResult>();
        string? continuationToken = null;
        string? trackingParams = null;

        // Traverse contents
        if (root.TryGetProperty("contents", out var contents))
            ParseContents(contents, items, ref continuationToken, ref trackingParams);

        if (root.TryGetProperty("onResponseReceivedCommands", out var commands) &&
            commands.ValueKind == JsonValueKind.Array)
            foreach (var cmd in commands.EnumerateArray())
                if (cmd.TryGetProperty("appendContinuationItemsAction", out var action) &&
                    action.TryGetProperty("continuationItems", out var contItems) &&
                    contItems.ValueKind == JsonValueKind.Array)
                    ParseItemList(contItems, items, ref continuationToken, ref trackingParams);

        SearchContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new SearchContinuation(continuationToken, query, kind, trackingParams);

        return new Page<SearchResult, SearchContinuation>(items, next);
    }

    private static void ParseContents(JsonElement contents, List<SearchResult> items, ref string? continuationToken,
        ref string? trackingParams)
    {
        if (!contents.TryGetProperty("twoColumnSearchResultsRenderer", out var twoCol)) return;
        if (!twoCol.TryGetProperty("primaryContents", out var primary) ||
            !primary.TryGetProperty("sectionListRenderer", out var sectionList) ||
            !sectionList.TryGetProperty("contents", out var sections) ||
            sections.ValueKind != JsonValueKind.Array) return;
        foreach (var section in sections.EnumerateArray())
        {
            var (tok, trk) = section.ExtractContinuation();
            if (!string.IsNullOrEmpty(tok))
            {
                continuationToken = tok;
                trackingParams = trk;
            }

            if (section.TryGetProperty("itemSectionRenderer", out var itemSection) &&
                itemSection.TryGetProperty("contents", out var sectionContents) &&
                sectionContents.ValueKind == JsonValueKind.Array)
                ParseItemList(sectionContents, items, ref continuationToken, ref trackingParams);
        }
    }

    private static void ParseItemList(JsonElement itemList, List<SearchResult> items, ref string? continuationToken,
        ref string? trackingParams)
    {
        foreach (var item in itemList.EnumerateArray())
        {
            var (tok, trk) = item.ExtractContinuation();
            if (!string.IsNullOrEmpty(tok))
            {
                continuationToken = tok;
                trackingParams = trk;
                continue;
            }

            if (item.TryGetProperty("videoRenderer", out var vr))
            {
                var summary = ParseVideoSummary(vr);
                if (summary != null)
                    items.Add(new VideoSearchResult(summary) { PlaybackProgress = summary.PlaybackProgress });
            }
            else if (item.TryGetProperty("gridVideoRenderer", out var gvr))
            {
                var summary = ParseVideoSummary(gvr);
                if (summary != null)
                    items.Add(new VideoSearchResult(summary) { PlaybackProgress = summary.PlaybackProgress });
            }
            else if (item.TryGetProperty("compactVideoRenderer", out var cvr))
            {
                var summary = ParseVideoSummary(cvr);
                if (summary != null)
                    items.Add(new VideoSearchResult(summary) { PlaybackProgress = summary.PlaybackProgress });
            }
            else if (item.TryGetProperty("playlistPanelVideoRenderer", out var ppvr))
            {
                var summary = ParseVideoSummary(ppvr);
                if (summary != null)
                    items.Add(new VideoSearchResult(summary) { PlaybackProgress = summary.PlaybackProgress });
            }
            else if (item.TryGetProperty("videoWithContextRenderer", out var vwcr))
            {
                var summary = ParseVideoSummary(vwcr);
                if (summary != null)
                    items.Add(new VideoSearchResult(summary) { PlaybackProgress = summary.PlaybackProgress });
            }
            else if (item.TryGetProperty("channelRenderer", out var cr))
            {
                var channel = ParseChannelSummary(cr);
                if (channel != null) items.Add(new ChannelSearchResult(channel));
            }
            else if (item.TryGetProperty("playlistRenderer", out var pr))
            {
                var playlist = ParsePlaylistSummary(pr);
                if (playlist != null) items.Add(new PlaylistSearchResult(playlist));
            }
            else if (item.TryGetProperty("lockupViewModel", out var lockup))
            {
                var res = ParseLockupViewModel(lockup);
                if (res != null) items.Add(res);
            }
        }
    }

    public static VideoSummary? ParseVideoSummary(JsonElement vr)
    {
        var videoIdStr = vr.TryGetProperty("videoId", out var vidEl) ? vidEl.GetString() : null;
        if (string.IsNullOrEmpty(videoIdStr) || !VideoId.TryParse(videoIdStr, out var videoId))
            return null;
        var title = vr.GetText("title");

        var thumbnails = vr.GetThumbnails("thumbnail");
        var duration = InnerTubeElement.ParseVideoDuration(vr);

        string? channelTitle = null;
        string? channelIdStr = null;
        foreach (var bylineName in BylinePropertyNames)
        {
            if (!vr.TryGetProperty(bylineName, out var byline))
                continue;

            var bylineText = byline.GetText();
            if (string.IsNullOrWhiteSpace(channelTitle) && !string.IsNullOrWhiteSpace(bylineText))
                channelTitle = bylineText;

            var extractedChannelId = ExtractChannelId(byline);
            if (!string.IsNullOrWhiteSpace(extractedChannelId) &&
                (string.IsNullOrWhiteSpace(channelIdStr) || !ChannelId.TryParse(channelIdStr, out _)))
                channelIdStr = extractedChannelId;

            if (!string.IsNullOrWhiteSpace(channelTitle) && ChannelId.TryParse(channelIdStr, out _))
                break;
        }

        channelTitle ??= "Unknown";
        if (string.IsNullOrWhiteSpace(channelIdStr) || !ChannelId.TryParse(channelIdStr, out var parsedChId))
        {
            var fallbackBrowseId = vr.GetPropertyOrDefault("channelThumbnailSupportedRenderers").FindBrowseId()
                                  ?? vr.GetPropertyOrDefault("avatar").FindBrowseId()
                                  ?? vr.FindBrowseId();
            if (!string.IsNullOrWhiteSpace(fallbackBrowseId) && ChannelId.TryParse(fallbackBrowseId, out var fbId))
                parsedChId = fbId;
            else
                parsedChId = new ChannelId("UC0000000000000000000000");
        }
        var channelId = parsedChId;
        var collaborators = vr.ParseCollaboratorChannels();
        if (channelId.Value == "UC0000000000000000000000" && collaborators.Count > 0)
            channelId = collaborators[0].Id;

        var channelThumbs = vr.GetThumbnails("channelThumbnailSupportedRenderers");
        var isVerified = vr.IsVerified();
        var channelSummary = new ChannelSummary(
            channelId,
            channelTitle,
            null,
            new Uri($"https://www.youtube.com/channel/{channelId}"),
            channelThumbs,
            isVerified,
            null);

        IReadOnlyList<ChannelSummary> channels = collaborators.Count > 0
            ? collaborators
            : channelId.Value != "UC0000000000000000000000"
                ? [channelSummary]
                : [];

        var publishedText = vr.GetText("publishedTimeText");
        var publishedAt = InnerTubeElement.ParseRelativeDate(publishedText);

        var viewCountText = vr.GetText("viewCountText");
        if (string.IsNullOrWhiteSpace(viewCountText))
            viewCountText = vr.GetText("shortViewCountText");
        var viewCount = ParseViewCountText(viewCountText);
        var (liveState, concurrentViewers, scheduledStart) = ParseVideoRendererLiveMetadata(vr, viewCountText, publishedText, viewCount);

        var isShort = IsShortVideo(vr, duration);
        var stats = new VideoStatistics(liveState == LiveBroadcastState.Live ? null : viewCount, null, null);
        return new VideoSummary(
            videoId,
            title,
            channelSummary,
            duration,
            new Uri($"https://www.youtube.com/watch?v={videoId}"),
            thumbnails,
            string.IsNullOrEmpty(publishedText) ? null : publishedText,
            publishedAt,
            isShort,
            stats)
        {
            Channels = channels,
            PlaybackProgress = InnerTubeElement.ParsePlaybackProgress(vr),
            LiveState = liveState,
            ConcurrentViewers = concurrentViewers,
            ScheduledStartTime = scheduledStart
        };

    }

    private static string? ExtractChannelId(JsonElement byline)
    {
        if (byline.ValueKind != JsonValueKind.Object && byline.ValueKind != JsonValueKind.Array)
            return null;

        if (byline.ValueKind == JsonValueKind.Object &&
            byline.TryGetProperty("runs", out var runs) &&
            runs.ValueKind == JsonValueKind.Array)
        {
            foreach (var run in runs.EnumerateArray())
            {
                if (run.TryGetProperty("navigationEndpoint", out var nav) &&
                    nav.TryGetProperty("browseEndpoint", out var be) &&
                    be.TryGetProperty("browseId", out var bid) &&
                    ChannelId.TryParse(bid.GetString(), out var cid))
                    return cid.Value;
            }
        }

        return byline.FindBrowseId();
    }

    public static ChannelSummary? ParseChannelSummary(JsonElement cr)
    {
        var channelIdStr = cr.TryGetProperty("channelId", out var cidEl) ? cidEl.GetString() : null;
        if (string.IsNullOrEmpty(channelIdStr) || !ChannelId.TryParse(channelIdStr, out var channelId))
            return null;

        var title = cr.GetText("title");
        string? handle = null;
        var subCountText = cr.GetText("subscriberCountText");
        if (subCountText.StartsWith('@')) handle = subCountText;

        var subCount = InnerTubeElement.ParseCount(subCountText);
        var thumbnails = cr.GetThumbnails("thumbnail");
        var isVerified = cr.IsVerified();

        return new ChannelSummary(
            channelId,
            title,
            handle,
            new Uri($"https://www.youtube.com/channel/{channelId}"),
            thumbnails,
            isVerified,
            subCount);
    }

    public static PlaylistSummary? ParsePlaylistSummary(JsonElement pr)
    {
        var playlistIdStr = pr.TryGetProperty("playlistId", out var pidEl) ? pidEl.GetString() : null;
        if (string.IsNullOrEmpty(playlistIdStr) || !PlaylistId.TryParse(playlistIdStr, out var playlistId))
            return null;

        var title = pr.GetText("title");
        var thumbnails = pr.GetThumbnails();
        var countText = pr.GetText("itemCount");
        if (string.IsNullOrEmpty(countText)) countText = pr.GetText("videoCount");
        if (string.IsNullOrEmpty(countText)) countText = pr.GetText("videoCountText");
        if (string.IsNullOrEmpty(countText)) countText = pr.GetText("videoCountShortText");
        var itemCount = (int?)InnerTubeElement.ParseCount(countText);

        ChannelSummary? author = null;
        JsonElement byline = default;
        if (pr.TryGetProperty("longBylineText", out var lbt))
            byline = lbt;
        else if (pr.TryGetProperty("shortBylineText", out var sbt))
            byline = sbt;

        if (byline.ValueKind != JsonValueKind.Undefined)
        {
            var authorName = byline.GetText();
            if (!string.IsNullOrWhiteSpace(authorName))
            {
                var authorChannelIdStr = ExtractChannelId(byline);
                var hasChannelId = ChannelId.TryParse(authorChannelIdStr, out var authorChannelId);
                var channelId = hasChannelId ? authorChannelId : new ChannelId("UC0000000000000000000000");
                var handle = ExtractHandleFromElement(byline);
                var url = hasChannelId
                    ? new Uri($"https://www.youtube.com/channel/{channelId}")
                    : new Uri("https://www.youtube.com");

                author = new ChannelSummary(
                    channelId,
                    authorName,
                    handle,
                    url,
                    [],
                    pr.IsVerified(),
                    null);
            }
        }

        var privacy = ParseSummaryPrivacy(pr.GetText("privacy"));
        var publishedText = pr.GetText("publishedTimeText");
        var lastUpdatedText = string.IsNullOrWhiteSpace(publishedText) ? null : publishedText;
        var kind = PlaylistsHandler.InferPlaylistKind(playlistId, countText, pr);

        return new PlaylistSummary(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={playlistId}"),
            author,
            itemCount,
            thumbnails)
        {
            Kind = kind,
            Privacy = privacy,
            LastUpdatedText = lastUpdatedText
        };
    }

    public static SearchResult? ParseLockupViewModel(JsonElement lockup)
    {
        var contentType = lockup.TryGetProperty("contentType", out var ct) ? ct.GetString() ?? "" : "";
        var contentId = lockup.TryGetProperty("contentId", out var cid) ? cid.GetString() : null;

        var metadata = lockup.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel");
        var title = metadata.GetPropertyOrDefault("title").GetText();
        var (publication, viewCount, liveState, concurrentViewers, scheduledStart) =
            ParseLockupMetadataDetails(lockup, metadata);
        var thumbnails = lockup.GetPropertyOrDefault("contentImage").GetThumbnails();

        var isShort = contentType.Equals("LOCKUP_CONTENT_TYPE_SHORTS", StringComparison.OrdinalIgnoreCase) ||
                      contentType.Contains("SHORTS", StringComparison.OrdinalIgnoreCase);

        var duration = InnerTubeElement.ParseVideoDuration(lockup);
        if (!isShort && duration is { TotalSeconds: > 0 and <= 60 } && HasReelOrShortsIndicators(lockup))
        {
            isShort = true;
        }

        var isVideo = contentType.Contains("VIDEO", StringComparison.OrdinalIgnoreCase) || isShort;
        if (isVideo && !string.IsNullOrEmpty(contentId) &&
            VideoId.TryParse(contentId, out var videoId))
        {
            var channel = ParseLockupChannel(metadata);
            var collaborators = lockup.ParseCollaboratorChannels();
            if (channel.Id.Value == "UC0000000000000000000000")
            {
                if (collaborators.Count > 0)
                {
                    channel = channel with
                    {
                        Id = collaborators[0].Id,
                        Url = collaborators[0].Url
                    };
                }
                else if (lockup.FindBrowseId() is { } fallbackId &&
                         ChannelId.TryParse(fallbackId, out var fbChannelId))
                {
                    channel = channel with
                    {
                        Id = fbChannelId,
                        Url = new Uri($"https://www.youtube.com/channel/{fbChannelId}")
                    };
                }
            }

            IReadOnlyList<ChannelSummary> channels = collaborators.Count > 0
                ? collaborators
                : channel.Id.Value != "UC0000000000000000000000"
                    ? [channel]
                    : [];

            var summary = new VideoSummary(
                videoId,
                title,
                channel,
                duration,
                new Uri($"https://www.youtube.com/watch?v={videoId}"),
                thumbnails,
                publication.PublishedText,
                publication.PublishedAt,
                isShort,
                new VideoStatistics(viewCount, null, null))
            {
                Channels = channels,
                PlaybackProgress = InnerTubeElement.ParsePlaybackProgress(lockup),
                LiveState = liveState,
                ConcurrentViewers = concurrentViewers,
                ScheduledStartTime = scheduledStart
            };
            return new VideoSearchResult(summary)
            {
                PlaybackProgress = summary.PlaybackProgress
            };
        }

        if (!contentType.Contains("PLAYLIST", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Contains("PODCAST", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Contains("COURSE", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Contains("MIX", StringComparison.OrdinalIgnoreCase) &&
            !contentType.Contains("RADIO", StringComparison.OrdinalIgnoreCase) &&
            !(contentType.Equals("LOCKUP_CONTENT_TYPE_SHOW", StringComparison.OrdinalIgnoreCase) &&
              HasMatchingPlaylistEndpoint(lockup, contentId)))
            return null;

        if (string.IsNullOrEmpty(contentId) || !PlaylistId.TryParse(contentId, out var playlistId))
            return null;

        var (author, itemCount, kind, privacy, lastUpdatedText) = ParseLockupPlaylistMetadata(lockup, metadata, playlistId, contentType);
        var playlist = new PlaylistSummary(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={playlistId}"),
            author,
            itemCount,
            thumbnails)
        {
            Kind = kind,
            Privacy = privacy,
            LastUpdatedText = lastUpdatedText
        };
        return new PlaylistSearchResult(playlist);
    }

    private static bool HasMatchingPlaylistEndpoint(JsonElement lockup, string? contentId)
    {
        var browseId = lockup.GetPropertyOrDefault("rendererContext")
            .GetPropertyOrDefault("commandContext").GetPropertyOrDefault("onTap")
            .GetPropertyOrDefault("innertubeCommand").GetPropertyOrDefault("browseEndpoint")
            .GetPropertyOrDefault("browseId");
        return !string.IsNullOrEmpty(contentId) && browseId.ValueKind == JsonValueKind.String &&
               browseId.GetString() is { } id && id.StartsWith("VL", StringComparison.Ordinal) &&
               id.AsSpan(2).SequenceEqual(contentId);
    }

    private static (ChannelSummary? Author, int? ItemCount, PlaylistKind Kind, PlaylistPrivacy? Privacy, string? LastUpdatedText)
        ParseLockupPlaylistMetadata(JsonElement lockup, JsonElement metadata, PlaylistId playlistId, string contentType)
    {
        int? itemCount = null;
        string? badgeText = null;

        // Extract item count and badge text from collectionThumbnailViewModel overlays (e.g. "16 lessons", "452 episodes", "25 videos")
        var contentImage = lockup.GetPropertyOrDefault("contentImage");
        var thumbVm = contentImage.GetPropertyOrDefault("collectionThumbnailViewModel")
            .GetPropertyOrDefault("primaryThumbnail")
            .GetPropertyOrDefault("thumbnailViewModel");
        if (thumbVm.ValueKind != JsonValueKind.Object)
            thumbVm = contentImage.GetPropertyOrDefault("thumbnailViewModel");

        if (thumbVm.ValueKind == JsonValueKind.Object &&
            thumbVm.TryGetProperty("overlays", out var overlays) &&
            overlays.ValueKind == JsonValueKind.Array)
        {
            foreach (var overlay in overlays.EnumerateArray())
            {
                var badges = overlay.GetPropertyOrDefault("thumbnailOverlayBadgeViewModel").GetPropertyOrDefault("thumbnailBadges");
                if (badges.ValueKind != JsonValueKind.Array)
                    badges = overlay.GetPropertyOrDefault("thumbnailBottomOverlayViewModel").GetPropertyOrDefault("badges");
                if (badges.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var badge in badges.EnumerateArray())
                {
                    var text = badge.GetPropertyOrDefault("thumbnailBadgeViewModel").GetText("text");
                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    badgeText ??= text;
                    if (itemCount is null &&
                        (text.Contains("video", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("episode", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("lesson", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("track", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("song", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("item", StringComparison.OrdinalIgnoreCase)))
                    {
                        itemCount = (int?)InnerTubeElement.ParseCount(text);
                    }
                }
            }
        }

        ChannelSummary? author = null;
        PlaylistPrivacy? privacy = null;
        string? lastUpdatedText = null;
        var metadataTokens = new List<string>();
        if (!string.IsNullOrWhiteSpace(badgeText))
            metadataTokens.Add(badgeText);
        if (!string.IsNullOrWhiteSpace(contentType))
            metadataTokens.Add(contentType);

        var contentMetadata = metadata.GetPropertyOrDefault("metadata").GetPropertyOrDefault("contentMetadataViewModel");
        var rows = contentMetadata.ValueKind == JsonValueKind.Object &&
                   contentMetadata.TryGetProperty("metadataRows", out var nestedRows)
            ? nestedRows
            : metadata.TryGetProperty("metadataRows", out var directRows)
                ? directRows
                : default;

        if (rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                if (!row.TryGetProperty("metadataParts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var part in parts.EnumerateArray())
                {
                    var text = part.GetPropertyOrDefault("text").GetText();
                    if (string.IsNullOrWhiteSpace(text))
                        text = part.GetText();
                    if (string.IsNullOrWhiteSpace(text))
                        continue;

                    metadataTokens.Add(text);

                    var parsedPrivacy = ParseSummaryPrivacy(text);
                    if (parsedPrivacy.HasValue)
                    {
                        privacy ??= parsedPrivacy;
                        continue;
                    }

                    if (text.StartsWith("Updated", StringComparison.OrdinalIgnoreCase) ||
                        text.StartsWith("Last updated", StringComparison.OrdinalIgnoreCase))
                    {
                        lastUpdatedText ??= text;
                        continue;
                    }

                    if (itemCount is null &&
                        (text.Contains("video", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("episode", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("lesson", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("track", StringComparison.OrdinalIgnoreCase) ||
                         text.Contains("song", StringComparison.OrdinalIgnoreCase)))
                    {
                        itemCount = (int?)InnerTubeElement.ParseCount(text);
                        continue;
                    }

                    if (author is null && !IsGenericPlaylistMetaLabel(text))
                    {
                        var browseId = part.FindBrowseId();
                        var hasId = ChannelId.TryParse(browseId, out var chId);
                        var handle = ExtractHandleFromElement(part);
                        if (hasId || !text.StartsWith("View full", StringComparison.OrdinalIgnoreCase))
                        {
                            var finalChId = hasId ? chId : new ChannelId("UC0000000000000000000000");
                            var url = hasId
                                ? new Uri($"https://www.youtube.com/channel/{finalChId}")
                                : new Uri("https://www.youtube.com");
                            author = new ChannelSummary(
                                finalChId,
                                text,
                                handle,
                                url,
                                [],
                                part.IsVerified(),
                                null);
                        }
                    }
                }
            }
        }

        var kind = PlaylistsHandler.InferPlaylistKind(playlistId, string.Join(' ', metadataTokens), lockup);
        return (author, itemCount, kind, privacy, lastUpdatedText);
    }

    private static bool IsGenericPlaylistMetaLabel(string text) =>
        text.Equals("Playlist", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("Course", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("Podcast", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("Album", StringComparison.OrdinalIgnoreCase) ||
        text.Equals("Mix", StringComparison.OrdinalIgnoreCase) ||
        text.StartsWith("View full", StringComparison.OrdinalIgnoreCase);

    internal static PlaylistPrivacy? ParseSummaryPrivacy(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var trimmed = text.Trim();
        if (trimmed.Equals("PUBLIC", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Public;
        if (trimmed.Equals("UNLISTED", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Unlisted;
        if (trimmed.Equals("PRIVATE", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Private;
        return null;
    }

    internal static string? ExtractHandleFromElement(JsonElement node, int depth = 0)
    {
        if (depth > 8)
            return null;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                var found = ExtractHandleFromElement(item, depth + 1);
                if (!string.IsNullOrWhiteSpace(found))
                    return found;
            }
            return null;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return null;

        if (node.TryGetProperty("browseEndpoint", out var be) &&
            be.TryGetProperty("canonicalBaseUrl", out var cbu) &&
            cbu.ValueKind == JsonValueKind.String)
        {
            var raw = cbu.GetString()?.Trim();
            if (!string.IsNullOrEmpty(raw))
            {
                if (raw.StartsWith("/@", StringComparison.Ordinal))
                    return raw[1..];
                if (raw.StartsWith('@'))
                    return raw;
            }
        }

        foreach (var prop in new[] { "runs", "text", "commandRuns", "onTap", "innertubeCommand", "navigationEndpoint", "endpoint", "rendererContext", "commandContext" })
        {
            if (node.TryGetProperty(prop, out var child))
            {
                var found = ExtractHandleFromElement(child, depth + 1);
                if (!string.IsNullOrWhiteSpace(found))
                    return found;
            }
        }

        return null;
    }

    private static ChannelSummary ParseLockupChannel(JsonElement metadata)
    {
        var channelTitle = string.Empty;
        string? channelIdText = null;
        var contentMetadata = default(JsonElement);
        if (metadata.TryGetProperty("metadata", out var metadataNode) &&
            metadataNode.TryGetProperty("contentMetadataViewModel", out var contentMetadataNode))
            contentMetadata = contentMetadataNode;
        var rows = contentMetadata.ValueKind == JsonValueKind.Object &&
                   contentMetadata.TryGetProperty("metadataRows", out var nestedRows)
            ? nestedRows
            : metadata.TryGetProperty("metadataRows", out var directRows)
                ? directRows
                : default;
        if (rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                if (!row.TryGetProperty("metadataParts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var part in parts.EnumerateArray())
                {
                    if (string.IsNullOrWhiteSpace(channelTitle) &&
                        part.TryGetProperty("text", out var text))
                        channelTitle = text.GetText();
                    channelIdText ??= part.FindBrowseId();
                }

                if (!string.IsNullOrWhiteSpace(channelTitle) && !string.IsNullOrWhiteSpace(channelIdText))
                    break;
            }
        }

        channelIdText ??= metadata.FindBrowseId();

        var channelId = ChannelId.TryParse(channelIdText, out var parsed)
            ? parsed
            : new ChannelId("UC0000000000000000000000");
        return new ChannelSummary(
            channelId,
            string.IsNullOrWhiteSpace(channelTitle) ? "Unknown" : channelTitle,
            null,
            new Uri($"https://www.youtube.com/channel/{channelId}"),
            [],
            false,
            null);
    }

    private static (LiveBroadcastState State, long? ConcurrentViewers, DateTimeOffset? ScheduledStart)
        ParseVideoRendererLiveMetadata(JsonElement vr, string? viewCountText, string? publishedText, long? parsedCount)
    {
        var state = LiveBroadcastState.None;
        DateTimeOffset? scheduledStart = null;

        if (vr.TryGetProperty("upcomingEventData", out var upcoming) && upcoming.ValueKind == JsonValueKind.Object)
        {
            state = LiveBroadcastState.Upcoming;
            if (upcoming.TryGetProperty("startTime", out var stEl) &&
                long.TryParse(stEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch) &&
                epoch > 0)
            {
                scheduledStart = DateTimeOffset.FromUnixTimeSeconds(epoch);
            }
        }

        if (state == LiveBroadcastState.None &&
            vr.TryGetProperty("thumbnailOverlays", out var overlays) &&
            overlays.ValueKind == JsonValueKind.Array)
        {
            foreach (var overlay in overlays.EnumerateArray())
            {
                if (!overlay.TryGetProperty("thumbnailOverlayTimeStatusRenderer", out var tsr))
                    continue;
                var style = tsr.TryGetProperty("style", out var sEl) ? sEl.GetString() : null;
                if (string.Equals(style, "LIVE", StringComparison.OrdinalIgnoreCase))
                {
                    state = LiveBroadcastState.Live;
                    break;
                }
                if (string.Equals(style, "UPCOMING", StringComparison.OrdinalIgnoreCase))
                {
                    state = LiveBroadcastState.Upcoming;
                    break;
                }
            }
        }

        if (state == LiveBroadcastState.None &&
            vr.TryGetProperty("badges", out var badges) &&
            badges.ValueKind == JsonValueKind.Array)
        {
            foreach (var badge in badges.EnumerateArray())
            {
                if (!badge.TryGetProperty("metadataBadgeRenderer", out var mbr))
                    continue;
                var style = mbr.TryGetProperty("style", out var sEl) ? sEl.GetString() : null;
                var label = mbr.GetText("label");
                if (string.Equals(style, "BADGE_STYLE_TYPE_LIVE_NOW", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "LIVE", StringComparison.OrdinalIgnoreCase))
                {
                    state = LiveBroadcastState.Live;
                    break;
                }
                if (string.Equals(label, "UPCOMING", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(label, "PREMIERE", StringComparison.OrdinalIgnoreCase))
                {
                    state = LiveBroadcastState.Upcoming;
                    break;
                }
            }
        }

        if (state == LiveBroadcastState.None && !string.IsNullOrWhiteSpace(viewCountText))
        {
            if (viewCountText.Contains("watching", StringComparison.OrdinalIgnoreCase))
                state = LiveBroadcastState.Live;
            else if (viewCountText.Contains("waiting", StringComparison.OrdinalIgnoreCase))
                state = LiveBroadcastState.Upcoming;
        }

        if (state == LiveBroadcastState.None && !string.IsNullOrWhiteSpace(publishedText) &&
            publishedText.StartsWith("Streamed", StringComparison.OrdinalIgnoreCase))
        {
            state = LiveBroadcastState.Ended;
        }

        long? concurrentViewers = null;
        if (state == LiveBroadcastState.Live ||
            (!string.IsNullOrWhiteSpace(viewCountText) &&
             (viewCountText.Contains("watching", StringComparison.OrdinalIgnoreCase) ||
              viewCountText.Contains("waiting", StringComparison.OrdinalIgnoreCase))))
        {
            concurrentViewers = parsedCount;
        }

        return (state, concurrentViewers, scheduledStart);
    }

    private static ((string? PublishedText, DateTimeOffset? PublishedAt) Publication, long? ViewCount,
        LiveBroadcastState LiveState, long? ConcurrentViewers, DateTimeOffset? ScheduledStart)
        ParseLockupMetadataDetails(JsonElement lockup, JsonElement metadata)
    {
        var liveState = DetectLockupBadgeLiveState(lockup);
        string? publishedText = null;
        DateTimeOffset? publishedAt = null;
        long? viewCount = null;
        long? concurrentViewers = null;
        DateTimeOffset? scheduledStart = null;

        if (!metadata.TryGetProperty("metadata", out var metadataNode) ||
            !metadataNode.TryGetProperty("contentMetadataViewModel", out var contentMetadata) ||
            !contentMetadata.TryGetProperty("metadataRows", out var rows) ||
            rows.ValueKind != JsonValueKind.Array)
            return ((null, null), null, liveState, null, null);

        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("metadataParts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var part in parts.EnumerateArray())
            {
                if (!part.TryGetProperty("text", out var text))
                    continue;
                var value = text.GetText();
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                if (value.Contains("watching", StringComparison.OrdinalIgnoreCase))
                {
                    if (liveState == LiveBroadcastState.None)
                        liveState = LiveBroadcastState.Live;
                    concurrentViewers ??= ParseViewCountText(value);
                    continue;
                }

                if (value.Contains("waiting", StringComparison.OrdinalIgnoreCase))
                {
                    if (liveState == LiveBroadcastState.None)
                        liveState = LiveBroadcastState.Upcoming;
                    concurrentViewers ??= ParseViewCountText(value);
                    continue;
                }

                if (value.StartsWith("Scheduled for", StringComparison.OrdinalIgnoreCase) ||
                    value.StartsWith("Premieres", StringComparison.OrdinalIgnoreCase))
                {
                    if (liveState == LiveBroadcastState.None)
                        liveState = LiveBroadcastState.Upcoming;
                    publishedText ??= value;
                    if (scheduledStart is null && TryParseScheduledDateText(value, out var parsedScheduled))
                        scheduledStart = parsedScheduled;
                    continue;
                }

                if (publishedAt is null)
                {
                    var parsedDate = InnerTubeElement.ParseRelativeDate(value);
                    if (parsedDate is not null)
                    {
                        publishedText = value;
                        publishedAt = parsedDate;
                        if (liveState == LiveBroadcastState.None &&
                            value.StartsWith("Streamed", StringComparison.OrdinalIgnoreCase))
                        {
                            liveState = LiveBroadcastState.Ended;
                        }
                        continue;
                    }
                }

                if (viewCount is null && value.Contains("view", StringComparison.OrdinalIgnoreCase))
                    viewCount = ParseViewCountText(value);
            }
        }

        return ((publishedText, publishedAt), viewCount, liveState, concurrentViewers, scheduledStart);
    }

    private static LiveBroadcastState DetectLockupBadgeLiveState(JsonElement lockup)
    {
        if (!lockup.TryGetProperty("contentImage", out var contentImage) ||
            !contentImage.TryGetProperty("thumbnailViewModel", out var tvm) ||
            !tvm.TryGetProperty("overlays", out var overlays) ||
            overlays.ValueKind != JsonValueKind.Array)
            return LiveBroadcastState.None;

        return FindLiveBadgeInOverlays(overlays, 0);
    }

    private static LiveBroadcastState FindLiveBadgeInOverlays(JsonElement node, int depth)
    {
        if (depth > 8)
            return LiveBroadcastState.None;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                var found = FindLiveBadgeInOverlays(item, depth + 1);
                if (found != LiveBroadcastState.None)
                    return found;
            }
            return LiveBroadcastState.None;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return LiveBroadcastState.None;

        if (node.TryGetProperty("badgeStyle", out var styleEl) && styleEl.ValueKind == JsonValueKind.String)
        {
            var style = styleEl.GetString();
            if (string.Equals(style, "THUMBNAIL_OVERLAY_BADGE_STYLE_LIVE", StringComparison.OrdinalIgnoreCase))
                return LiveBroadcastState.Live;
            if (string.Equals(style, "THUMBNAIL_OVERLAY_BADGE_STYLE_UPCOMING", StringComparison.OrdinalIgnoreCase))
                return LiveBroadcastState.Upcoming;
        }

        if (node.TryGetProperty("thumbnailBadgeViewModel", out var badgeVm))
        {
            var found = FindLiveBadgeInOverlays(badgeVm, depth + 1);
            if (found != LiveBroadcastState.None)
                return found;
            var text = badgeVm.GetText("text");
            if (string.Equals(text, "LIVE", StringComparison.OrdinalIgnoreCase))
                return LiveBroadcastState.Live;
            if (string.Equals(text, "UPCOMING", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(text, "PREMIERE", StringComparison.OrdinalIgnoreCase))
                return LiveBroadcastState.Upcoming;
        }

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                var found = FindLiveBadgeInOverlays(prop.Value, depth + 1);
                if (found != LiveBroadcastState.None)
                    return found;
            }
        }

        return LiveBroadcastState.None;
    }

    private static bool TryParseScheduledDateText(string text, out DateTimeOffset scheduled)
    {
        scheduled = default;
        var span = text.AsSpan().Trim();
        if (span.StartsWith("Scheduled for ", StringComparison.OrdinalIgnoreCase))
            span = span["Scheduled for ".Length..];
        else if (span.StartsWith("Premieres ", StringComparison.OrdinalIgnoreCase))
            span = span["Premieres ".Length..];

        return DateTimeOffset.TryParse(span.ToString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out scheduled);
    }

    private static long? ParseViewCountText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (text.Trim().Equals("No views", StringComparison.OrdinalIgnoreCase))
            return 0;

        return InnerTubeElement.ParseCount(text);
    }

    public static bool IsShortVideo(JsonElement vr, TimeSpan? duration = null)
    {
        if (vr.ValueKind != JsonValueKind.Object)
            return false;

        if (vr.TryGetProperty("navigationEndpoint", out var nav) ||
            vr.TryGetProperty("onTap", out nav) ||
            vr.TryGetProperty("endpoint", out nav))
        {
            if (CheckEndpointForShorts(nav))
                return true;
        }

        if (vr.TryGetProperty("thumbnailOverlays", out var overlays) && overlays.ValueKind == JsonValueKind.Array)
        {
            foreach (var overlay in overlays.EnumerateArray())
            {
                if (overlay.TryGetProperty("thumbnailOverlayTimeStatusRenderer", out var timeStatus))
                {
                    var style = timeStatus.TryGetProperty("style", out var s) ? s.GetString() : null;
                    if (string.Equals(style, "SHORTS", StringComparison.OrdinalIgnoreCase))
                        return true;

                    var text = timeStatus.GetText("text");
                    if (string.Equals(text, "SHORTS", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("SHORTS", StringComparison.OrdinalIgnoreCase))
                        return true;

                    if (timeStatus.TryGetProperty("icon", out var icon) &&
                        icon.TryGetProperty("iconType", out var iconType) &&
                        iconType.GetString()?.Contains("SHORTS", StringComparison.OrdinalIgnoreCase) == true)
                        return true;
                }

                if (overlay.TryGetProperty("thumbnailOverlayBadgeViewModel", out var badgeVm))
                {
                    var text = badgeVm.GetText();
                    if (text.Contains("SHORTS", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }

        if (vr.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
        {
            foreach (var badge in badges.EnumerateArray())
            {
                if (badge.TryGetProperty("metadataBadgeRenderer", out var mbr))
                {
                    var style = mbr.TryGetProperty("style", out var s) ? s.GetString() : null;
                    if (style?.Contains("SHORTS", StringComparison.OrdinalIgnoreCase) == true)
                        return true;

                    var label = mbr.GetText("label");
                    if (label.Contains("SHORTS", StringComparison.OrdinalIgnoreCase))
                        return true;

                    var text = mbr.GetText();
                    if (text.Contains("SHORTS", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }

        duration ??= InnerTubeElement.ParseVideoDuration(vr);
        if (duration is { TotalSeconds: > 0 and <= 60 } && HasReelOrShortsIndicators(vr))
        {
            return true;
        }

        return false;
    }

    private static bool CheckEndpointForShorts(JsonElement endpoint)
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

        if (endpoint.TryGetProperty("innertubeCommand", out var innerCmd))
            return CheckEndpointForShorts(innerCmd);

        return false;
    }

    private static bool HasReelOrShortsIndicators(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        if (element.TryGetProperty("reelWatchEndpoint", out _) ||
            element.TryGetProperty("reelItemRenderer", out _) ||
            element.TryGetProperty("reelPlayerHeaderRenderer", out _))
            return true;

        if (element.TryGetProperty("navigationEndpoint", out var nav) && CheckEndpointForShorts(nav))
            return true;

        if (element.TryGetProperty("onTap", out var onTap) && CheckEndpointForShorts(onTap))
            return true;

        if (element.TryGetProperty("rendererContext", out var rc) &&
            rc.TryGetProperty("commandContext", out var cc) &&
            cc.TryGetProperty("onTap", out var ccOnTap) &&
            CheckEndpointForShorts(ccOnTap))
            return true;

        var title = element.GetText("title");
        if (string.IsNullOrEmpty(title))
            title = element.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel").GetPropertyOrDefault("title").GetText();

        if (title.Contains("#shorts", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("#short", StringComparison.OrdinalIgnoreCase))
            return true;
        var a11y = element.GetPropertyOrDefault("accessibility").GetPropertyOrDefault("accessibilityData").GetText("label");
        if (a11y.Contains("Shorts", StringComparison.OrdinalIgnoreCase) || a11y.Contains("Short", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }
}