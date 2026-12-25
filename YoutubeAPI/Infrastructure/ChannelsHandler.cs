using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class ChannelsHandler(
    InnerTubeSession session,
    IYouTubePostsHandler? postsHandler = null,
    IYouTubeVideosHandler? videosHandler = null) : IYouTubeChannelsHandler
{
    private const string ChannelLiveTabParams = "EgdzdHJlYW1z8gYECgJ6AA==";

    private readonly IYouTubePostsHandler _postsHandler = postsHandler ?? new PostsHandler(session);
    private readonly IYouTubeVideosHandler _videosHandler = videosHandler ?? new VideosHandler(session);
    public async Task<Channel> GetAsync(ChannelReference channel, CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        if (session.TryGetCachedChannel(resolvedChannelId, out var cachedChannel))
            return cachedChannel;

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => writer.WriteString("browseId", resolvedChannelId.Value),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        var channelSummary = ParseChannelHeader(root, channel);
        if (channelSummary == null) throw new ResourceNotFoundException($"Channel '{channel.Value}' was not found.");

        var description = ParseChannelDescription(root);
        var banners = ParseChannelBanners(root);
        var isSubscribed = session.Options.Authentication is not null ? ParseIsSubscribed(root) : null;

        var result = new Channel(
            channelSummary.Id,
            channelSummary.Title,
            channelSummary.Handle,
            channelSummary.Url,
            channelSummary.Thumbnails,
            channelSummary.IsVerified,
            channelSummary.SubscriberCount,
            description,
            banners)
        {
            IsSubscribed = isSubscribed
        };
        ModelBinding.Attach(session.Owner, result);
        if (result.Id.Value != "UC0000000000000000000000")
            session.CacheChannel(result);

        return result;
    }

    public async Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelReference channel,
        ChannelVideoSort sort,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        var browseId = resolvedChannelId.Value;
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", browseId);
                writer.WriteString("params", "EgZ2aWRlb3PyBgQKAjoA");
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        TryCacheChannelFromBrowse(root, channel, resolvedChannelId);

        if (sort == ChannelVideoSort.Newest)
            return ModelBinding.AttachPage(session.Owner, ParseChannelVideosResponse(root, browseId, sort));
        {
            var sortTarget = sort == ChannelVideoSort.Popular ? "Popular" : "Oldest";
            var sortContinuationToken = FindSortContinuationToken(root, sortTarget);
            if (string.IsNullOrEmpty(sortContinuationToken))
                throw new ResourceUnavailableException(
                    $"Channel '{channel.Value}' does not support the '{sort}' video sort.");
            using var sortedDoc = await session.PostInnerTubeAsync(
                "browse",
                writer => writer.WriteString("continuation", sortContinuationToken),
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return ModelBinding.AttachPage(session.Owner, ParseChannelVideosResponse(sortedDoc.RootElement, browseId, sort));
        }
    }

    private void TryCacheChannelFromBrowse(JsonElement root, ChannelReference channelRef, ChannelId resolvedChannelId)
    {
        if (!root.TryGetProperty("header", out _) &&
            !(root.TryGetProperty("metadata", out var md) && md.TryGetProperty("channelMetadataRenderer", out _)))
            return;

        var summary = ParseChannelHeader(root, ChannelReference.FromId(resolvedChannelId));
        if (summary.Id.Value == "UC0000000000000000000000" ||
            string.Equals(summary.Title, resolvedChannelId.Value, StringComparison.Ordinal))
            return;

        if (channelRef.Value.StartsWith('@') && string.IsNullOrEmpty(summary.Handle))
            summary = summary with { Handle = channelRef.Value };

        var isSubscribed = session.Options.Authentication is not null ? ParseIsSubscribed(root) : null;

        var channel = new Channel(
            summary.Id,
            summary.Title,
            summary.Handle,
            summary.Url,
            summary.Thumbnails,
            summary.IsVerified,
            summary.SubscriberCount,
            ParseChannelDescription(root),
            ParseChannelBanners(root))
        {
            IsSubscribed = isSubscribed
        };
        ModelBinding.Attach(session.Owner, channel);
        session.CacheChannel(channel);
    }

    public async Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelVideosContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseChannelVideosResponse(doc.RootElement, continuation.Channel, continuation.Sort));
    }

    public async Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelReference channel,
        ChannelVideoSort sort,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        var browseId = resolvedChannelId.Value;
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", browseId);
                writer.WriteString("params", ChannelLiveTabParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        TryCacheChannelFromBrowse(root, channel, resolvedChannelId);

        if (!TryGetSelectedTab(root, out var selectedTab, out var selectedTitle) ||
            !IsLiveTab(selectedTab, selectedTitle))
        {
            return new Page<VideoSummary, ChannelLiveStreamsContinuation>([], null);
        }

        if (sort == ChannelVideoSort.Newest)
        {
            return ModelBinding.AttachPage(session.Owner,
                ParseChannelLiveStreamsResponse(selectedTab, browseId, sort));
        }

        var sortTarget = sort == ChannelVideoSort.Popular ? "Popular" : "Oldest";
        var sortContinuationToken = FindSortContinuationToken(root, sortTarget);
        if (string.IsNullOrEmpty(sortContinuationToken))
        {
            throw new ResourceUnavailableException(
                $"Channel '{channel.Value}' does not support the '{sort}' live stream sort.");
        }

        using var sortedDoc = await session.PostInnerTubeAsync(
            "browse",
            writer => writer.WriteString("continuation", sortContinuationToken),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParseChannelLiveStreamsResponse(sortedDoc.RootElement, browseId, sort));
    }

    public async Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelLiveStreamsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParseChannelLiveStreamsResponse(doc.RootElement, continuation.Channel, continuation.Sort));
    }

    public async Task<Video?> GetActiveLiveStreamAsync(
        ChannelReference channel,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        var liveUrl = $"https://www.youtube.com/channel/{resolvedChannelId.Value}/live";

        try
        {
            using var doc = await session.PostInnerTubeAsync(
                "navigation/resolve_url",
                writer => writer.WriteString("url", liveUrl),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (doc.RootElement.TryGetProperty("endpoint", out var endpoint) &&
                endpoint.TryGetProperty("watchEndpoint", out var watch) &&
                watch.TryGetProperty("videoId", out var vidEl) &&
                VideoId.TryParse(vidEl.GetString(), out var videoId))
            {
                var video = await _videosHandler.GetAsync(videoId, cancellationToken).ConfigureAwait(false);
                if (video.LiveState == LiveBroadcastState.Live)
                    return video;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (YouTubeException)
        {
            // Fall back to checking the Live tab below.
        }

        var active = await GetActiveLiveStreamsAsync(ChannelReference.FromId(resolvedChannelId), cancellationToken)
            .ConfigureAwait(false);
        if (active.Count == 0)
            return null;

        return await _videosHandler.GetAsync(active[0].Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(
        ChannelReference channel,
        CancellationToken cancellationToken)
    {
        var page = await GetLiveStreamsPageAsync(channel, ChannelVideoSort.Newest, cancellationToken)
            .ConfigureAwait(false);
        if (page.Items.Count == 0)
            return [];

        var active = new List<VideoSummary>();
        foreach (var item in page.Items)
        {
            if (item.LiveState == LiveBroadcastState.Live)
                active.Add(item);
        }

        return active;
    }

    public async Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelReference channel,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", resolvedChannelId.Value);
                writer.WriteString("params", "EglwbGF5bGlzdHPyBgQKAkIA");
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseChannelPlaylistsResponse(doc.RootElement, resolvedChannelId.Value));
    }

    public async Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelPlaylistsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseChannelPlaylistsResponse(doc.RootElement, continuation.Channel));
    }

    public async Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        ChannelReference channel,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        using var doc = await session.PostInnerTubeAsync("browse", writer =>
        {
            writer.WriteString("browseId", resolvedChannelId.Value);
            writer.WriteString("params", FeaturedChannelsBrowseParser.ChannelHomeParams);
        }, cancellationToken: cancellationToken).ConfigureAwait(false);

        var parsed = FeaturedChannelsBrowseParser.ParseInitial(doc.RootElement, resolvedChannelId);
        var next = parsed.Cursors.Count == 0
            ? null
            : new FeaturedChannelsContinuation(resolvedChannelId.Value, parsed.Cursors);
        return ModelBinding.AttachPage(session.Owner,
            new Page<ChannelSummary, FeaturedChannelsContinuation>(parsed.Items, next));
    }

    public async Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        FeaturedChannelsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        var cursor = continuation.Cursors[0];
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => writer.WriteString("continuation", cursor.Token),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var parsed = FeaturedChannelsBrowseParser.ParseContinuation(doc.RootElement, cursor);
        var cursors = new List<FeaturedChannelsContinuation.Cursor>(parsed.Cursors.Count + continuation.Cursors.Count - 1);
        cursors.AddRange(parsed.Cursors);
        for (var i = 1; i < continuation.Cursors.Count; i++)
            cursors.Add(continuation.Cursors[i]);
        var next = cursors.Count == 0 ? null : new FeaturedChannelsContinuation(continuation.Channel, cursors);

        return ModelBinding.AttachPage(session.Owner,
            new Page<ChannelSummary, FeaturedChannelsContinuation>(parsed.Items, next));
    }

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelReference channel,
        CancellationToken cancellationToken) =>
        _postsHandler.GetChannelPostsPageAsync(channel, cancellationToken);

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelPostsContinuation continuation,
        CancellationToken cancellationToken) =>
        _postsHandler.GetChannelPostsPageAsync(continuation, cancellationToken);

    internal static ChannelSummary ParseChannelHeader(JsonElement root, ChannelReference channelRef)
    {
        JsonElement header = default;
        if (root.TryGetProperty("header", out var h))
        {
            if (h.TryGetProperty("pageHeaderRenderer", out var phr))
                header = phr;
            else if (h.TryGetProperty("c4TabbedHeaderRenderer", out var c4))
                header = c4;
            else if (h.TryGetProperty("carouselHeaderRenderer", out var chr))
                header = chr;
            else
                header = h;
        }
        if (header.ValueKind == JsonValueKind.Object)
        {
            if (header.TryGetProperty("pageHeaderViewModel", out var pageHeaderViewModel))
                header = pageHeaderViewModel;
            else if (header.TryGetProperty("content", out var content) &&
                     content.TryGetProperty("pageHeaderViewModel", out pageHeaderViewModel))
                header = pageHeaderViewModel;
        }


        var title = header.GetText("pageTitle");
        if (string.IsNullOrEmpty(title))
            title = header.GetText("title");

        if (string.IsNullOrEmpty(title))
            title = channelRef.Value;

        var channelIdStr = root.TryGetProperty("metadata", out var md) &&
                           md.TryGetProperty("channelMetadataRenderer", out var cmr) &&
                           cmr.TryGetProperty("externalId", out var extId)
            ? extId.GetString()
            : channelRef.Value.StartsWith("UC", StringComparison.Ordinal)
                ? channelRef.Value
                : header.FindBrowseId() ?? root.GetPropertyOrDefault("metadata").FindBrowseId();

        var channelId = ChannelId.TryParse(channelIdStr, out var parsedChId)
            ? parsedChId
            : new ChannelId("UC0000000000000000000000");

        var thumbnails = header.GetThumbnails("contentImage");
        if (thumbnails.Count == 0) thumbnails = header.GetThumbnails("avatar");
        if (thumbnails.Count == 0) thumbnails = header.GetThumbnails("thumbnail");

        string? handle = null;
        var subCountText = string.Empty;

        if (header.TryGetProperty("metadata", out var headerMd) &&
            headerMd.TryGetProperty("contentMetadataViewModel", out var cmvm) &&
            cmvm.TryGetProperty("metadataRows", out var rows) &&
            rows.ValueKind == JsonValueKind.Array)
            foreach (var row in rows.EnumerateArray())
                if (row.TryGetProperty("metadataParts", out var parts) && parts.ValueKind == JsonValueKind.Array)
                    foreach (var partText in parts.EnumerateArray().Select(part => part.GetText()))
                        if (partText.StartsWith('@'))
                            handle = partText;
                        else if (partText.Contains("subscribers", StringComparison.OrdinalIgnoreCase))
                            subCountText = partText;

        if (string.IsNullOrEmpty(subCountText)) subCountText = header.GetText("subscriberCountText");

        var subCount = InnerTubeElement.ParseCount(subCountText);
        var isVerified = header.IsVerified();

        return new ChannelSummary(
            channelId,
            title,
            handle,
            new Uri($"https://www.youtube.com/channel/{channelId}"),
            thumbnails,
            isVerified,
            subCount);
    }

    private static string ParseChannelDescription(JsonElement root)
    {
        if (root.TryGetProperty("metadata", out var md) &&
            md.TryGetProperty("channelMetadataRenderer", out var cmr))
            return cmr.GetText("description");

        if (root.TryGetProperty("header", out var h)) return h.GetText("description");

        return string.Empty;
    }

    private static IReadOnlyList<Thumbnail> ParseChannelBanners(JsonElement root)
    {
        if (!root.TryGetProperty("header", out var h)) return [];

        var header = h;
        if (h.TryGetProperty("pageHeaderRenderer", out var phr))
            header = phr;
        else if (h.TryGetProperty("c4TabbedHeaderRenderer", out var c4))
            header = c4;
        else if (h.TryGetProperty("carouselHeaderRenderer", out var chr))
            header = chr;

        if (header.ValueKind == JsonValueKind.Object)
        {
            if (header.TryGetProperty("pageHeaderViewModel", out var pageHeaderViewModel))
                header = pageHeaderViewModel;
            else if (header.TryGetProperty("content", out var content) &&
                     content.TryGetProperty("pageHeaderViewModel", out pageHeaderViewModel))
                header = pageHeaderViewModel;
        }

        if (header.ValueKind == JsonValueKind.Object &&
            header.TryGetProperty("banner", out var banner))
        {
            if (banner.ValueKind == JsonValueKind.Object &&
                banner.TryGetProperty("imageBannerViewModel", out var imageBannerVm))
            {
                var vmBanners = imageBannerVm.GetThumbnails("image");
                if (vmBanners.Count > 0)
                    return vmBanners;
            }

            var directBanners = banner.GetThumbnails();
            if (directBanners.Count > 0)
                return directBanners;
        }

        var banners = header.GetThumbnails("banner");
        if (banners.Count > 0)
            return banners;

        banners = header.GetThumbnails("tvBanner");
        if (banners.Count > 0)
            return banners;

        return [];
    }

    internal static bool? ParseIsSubscribed(JsonElement root)
    {
        if (root.TryGetProperty("frameworkUpdates", out var frameworkUpdates) &&
            frameworkUpdates.TryGetProperty("entityBatchUpdate", out var entityBatchUpdate) &&
            entityBatchUpdate.TryGetProperty("mutations", out var mutations) &&
            mutations.ValueKind == JsonValueKind.Array)
        {
            foreach (var mutation in mutations.EnumerateArray())
            {
                if (mutation.TryGetProperty("payload", out var payload) &&
                    payload.TryGetProperty("subscriptionStateEntity", out var subState) &&
                    subState.TryGetProperty("subscribed", out var subscribedEl) &&
                    subscribedEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    return subscribedEl.GetBoolean();
                }
            }
        }

        if (root.TryGetProperty("header", out var header))
            return FindSubscribedFlag(header, 0);

        return null;
    }

    private static bool? FindSubscribedFlag(JsonElement element, int depth)
    {
        if (depth > 12)
            return null;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = FindSubscribedFlag(item, depth + 1);
                if (found.HasValue)
                    return found;
            }

            return null;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return null;

        if (element.TryGetProperty("subscribeButtonRenderer", out var sbr) &&
            sbr.ValueKind == JsonValueKind.Object &&
            sbr.TryGetProperty("subscribed", out var sbrSub) &&
            sbrSub.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return sbrSub.GetBoolean();

        if (element.TryGetProperty("subscribeButtonViewModel", out var sbvm) &&
            sbvm.ValueKind == JsonValueKind.Object)
        {
            if (sbvm.TryGetProperty("subscribed", out var vmSub) &&
                vmSub.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return vmSub.GetBoolean();
            if (sbvm.TryGetProperty("isSubscribed", out var vmIsSub) &&
                vmIsSub.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return vmIsSub.GetBoolean();
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                var found = FindSubscribedFlag(property.Value, depth + 1);
                if (found.HasValue)
                    return found;
            }
        }

        return null;
    }

    private static string? FindSortContinuationToken(JsonElement root, string targetSortTitle)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnBrowseResultsRenderer", out var twoCol) ||
            !twoCol.TryGetProperty("tabs", out var tabs) ||
            tabs.ValueKind != JsonValueKind.Array) return null;
        foreach (var tab in tabs.EnumerateArray())
            if (tab.TryGetProperty("tabRenderer", out var tabRenderer) &&
                tabRenderer.TryGetProperty("content", out var tabContent) &&
                tabContent.TryGetProperty("richGridRenderer", out var richGrid) &&
                richGrid.TryGetProperty("header", out var gridHeader))
            {
                if (gridHeader.TryGetProperty("chipBarViewModel", out var cbvm) &&
                    cbvm.TryGetProperty("chips", out var chips) &&
                    chips.ValueKind == JsonValueKind.Array)
                {
                    foreach (var chip in chips.EnumerateArray())
                    {
                        if (!chip.TryGetProperty("chipViewModel", out var chipVm))
                            continue;

                        var directTitle = chipVm.GetText("text");
                        if (directTitle.Equals(targetSortTitle, StringComparison.OrdinalIgnoreCase) &&
                            chipVm.TryGetProperty("tapCommand", out var directTap) &&
                            directTap.TryGetProperty("innertubeCommand", out var directItc) &&
                            directItc.TryGetProperty("continuationCommand", out var directCont) &&
                            directCont.TryGetProperty("token", out var directTok) &&
                            !string.IsNullOrEmpty(directTok.GetString()))
                        {
                            return directTok.GetString();
                        }

                        if (chipVm.TryGetProperty("tapCommand", out var tc) &&
                            tc.TryGetProperty("innertubeCommand", out var itc) &&
                            itc.TryGetProperty("showSheetCommand", out var ssc) &&
                            ssc.TryGetProperty("panelLoadingStrategy", out var pls) &&
                            pls.TryGetProperty("inlineContent", out var inc) &&
                            inc.TryGetProperty("sheetViewModel", out var svm) &&
                            svm.TryGetProperty("content", out var sheetContent) &&
                            sheetContent.TryGetProperty("listViewModel", out var lvm) &&
                            lvm.TryGetProperty("listItems", out var listItems) &&
                            listItems.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var item in listItems.EnumerateArray())
                                if (item.TryGetProperty("listItemViewModel", out var livm))
                                {
                                    var title = livm.GetPropertyOrDefault("title").GetText();
                                    if (!title.Equals(targetSortTitle, StringComparison.OrdinalIgnoreCase)) continue;
                                    var onTap = livm.GetPropertyOrDefault("rendererContext")
                                        .GetPropertyOrDefault("commandContext")
                                        .GetPropertyOrDefault("onTap")
                                        .GetPropertyOrDefault("innertubeCommand");

                                    if (!onTap.TryGetProperty("commandExecutorCommand", out var cec) ||
                                        !cec.TryGetProperty("commands", out var commands) ||
                                        commands.ValueKind != JsonValueKind.Array) continue;
                                    foreach (var cmd in commands.EnumerateArray())
                                        if (cmd.TryGetProperty("continuationCommand", out var contCmd) &&
                                            contCmd.TryGetProperty("token", out var tok))
                                            return tok.GetString();
                                }
                        }
                    }
                }

                if (gridHeader.TryGetProperty("feedFilterChipBarRenderer", out var ffcb) &&
                    ffcb.TryGetProperty("contents", out var filterChips) &&
                    filterChips.ValueKind == JsonValueKind.Array)
                {
                    foreach (var chip in filterChips.EnumerateArray())
                    {
                        if (!chip.TryGetProperty("chipCloudChipRenderer", out var ccr))
                            continue;
                        var title = ccr.GetText("text");
                        if (!title.Equals(targetSortTitle, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (ccr.TryGetProperty("navigationEndpoint", out var nav) &&
                            nav.TryGetProperty("continuationCommand", out var contCmd) &&
                            contCmd.TryGetProperty("token", out var tok) &&
                            !string.IsNullOrEmpty(tok.GetString()))
                        {
                            return tok.GetString();
                        }
                    }
                }
            }

        return null;
    }

    private static bool TryGetSelectedTab(JsonElement root, out JsonElement selectedTab, out string? title)
    {
        selectedTab = default;
        title = null;

        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnBrowseResultsRenderer", out var twoCol) ||
            !twoCol.TryGetProperty("tabs", out var tabs) ||
            tabs.ValueKind != JsonValueKind.Array)
        {
            selectedTab = root;
            return true;
        }

        foreach (var tab in tabs.EnumerateArray())
        {
            if (!tab.TryGetProperty("tabRenderer", out var tabRenderer))
                continue;
            if (tabRenderer.TryGetProperty("selected", out var sel) && sel.ValueKind == JsonValueKind.True)
            {
                selectedTab = tab;
                title = tabRenderer.TryGetProperty("title", out var tEl) ? tEl.GetString() : null;
                return true;
            }
        }

        return false;
    }

    private static bool IsLiveTab(JsonElement selectedTab, string? title)
    {
        var url = selectedTab.GetPropertyOrDefault("tabRenderer")
            .GetPropertyOrDefault("endpoint")
            .GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata")
            .GetText("url");
        if (url.Length == 0)
            return string.IsNullOrWhiteSpace(title) || title.Equals("Live", StringComparison.OrdinalIgnoreCase);

        var path = url.AsSpan();
        var end = path.IndexOfAny('?', '#');
        if (end >= 0)
            path = path[..end];
        return path.TrimEnd('/').EndsWith("/streams", StringComparison.OrdinalIgnoreCase);
    }

    private static Page<VideoSummary, ChannelLiveStreamsContinuation> ParseChannelLiveStreamsResponse(
        JsonElement root,
        string? channelRef,
        ChannelVideoSort sort)
    {
        var items = new List<VideoSummary>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectVideos(root, items, ref continuationToken, ref trackingParams);

        if (ChannelId.TryParse(channelRef, out var fallbackId))
        {
            var fallbackChannel = new ChannelSummary(
                fallbackId,
                fallbackId.Value,
                null,
                new Uri($"https://www.youtube.com/channel/{fallbackId}"),
                [],
                false,
                null);

            for (var i = 0; i < items.Count; i++)
            {
                var updated = items[i];
                if (updated.Channel.Id.Value == "UC0000000000000000000000")
                    updated = updated with { Channel = fallbackChannel };
                if (updated.LiveState == LiveBroadcastState.None)
                    updated = updated with { LiveState = LiveBroadcastState.Ended };
                items[i] = updated;
            }
        }
        else
        {
            for (var i = 0; i < items.Count; i++)
                if (items[i].LiveState == LiveBroadcastState.None)
                    items[i] = items[i] with { LiveState = LiveBroadcastState.Ended };
        }

        var next = !string.IsNullOrEmpty(continuationToken)
            ? new ChannelLiveStreamsContinuation(continuationToken, channelRef, sort, trackingParams)
            : null;

        return new Page<VideoSummary, ChannelLiveStreamsContinuation>(items, next);
    }

    private static Page<VideoSummary, ChannelVideosContinuation> ParseChannelVideosResponse(
        JsonElement root,
        string? channelRef,
        ChannelVideoSort sort)
    {
        var items = new List<VideoSummary>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectVideos(root, items, ref continuationToken, ref trackingParams);

        if (ChannelId.TryParse(channelRef, out var fallbackId))
        {
            var fallbackChannel = new ChannelSummary(
                fallbackId,
                fallbackId.Value,
                null,
                new Uri($"https://www.youtube.com/channel/{fallbackId}"),
                [],
                false,
                null);

            for (var i = 0; i < items.Count; i++)
                if (items[i].Channel.Id.Value == "UC0000000000000000000000")
                    items[i] = items[i] with { Channel = fallbackChannel };
        }

        var next = !string.IsNullOrEmpty(continuationToken)
            ? new ChannelVideosContinuation(continuationToken, channelRef, sort, trackingParams)
            : null;

        return new Page<VideoSummary, ChannelVideosContinuation>(items, next);

    }

    private static Page<PlaylistSummary, ChannelPlaylistsContinuation> ParseChannelPlaylistsResponse(
        JsonElement root,
        string? channelRef)
    {
        var items = new List<PlaylistSummary>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectPlaylists(root, items, ref continuationToken, ref trackingParams);

        ChannelPlaylistsContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new ChannelPlaylistsContinuation(continuationToken, channelRef, trackingParams);

        return new Page<PlaylistSummary, ChannelPlaylistsContinuation>(items, next);
    }

    private static void CollectVideos(
        JsonElement element,
        List<VideoSummary> items,
        ref string? continuationToken,
        ref string? trackingParams)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectVideos(item, items, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok))
        {
            continuationToken = tok;
            trackingParams = trk;
            return;
        }

        if (element.TryGetProperty("videoRenderer", out var vr))
        {
            var summary = SearchHandler.ParseVideoSummary(vr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("gridVideoRenderer", out var gvr))
        {
            var summary = SearchHandler.ParseVideoSummary(gvr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("compactVideoRenderer", out var cvr))
        {
            var summary = SearchHandler.ParseVideoSummary(cvr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("playlistPanelVideoRenderer", out var ppvr))
        {
            var summary = SearchHandler.ParseVideoSummary(ppvr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("videoWithContextRenderer", out var vwcr))
        {
            var summary = SearchHandler.ParseVideoSummary(vwcr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("lockupViewModel", out var lockup))
        {
            var res = SearchHandler.ParseLockupViewModel(lockup);
            if (res is VideoSearchResult vsr)
                items.Add(vsr.Video);
            return;
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectVideos(contents, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("items", out var listItems))
            CollectVideos(listItems, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richItemRenderer", out var rir) && rir.TryGetProperty("content", out var rc))
            CollectVideos(rc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectVideos(tc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr))
            CollectVideos(tcbrr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabs", out var tabs))
            CollectVideos(tabs, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richGridRenderer", out var rgr))
            CollectVideos(rgr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectVideos(slr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
            CollectVideos(isr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("onResponseReceivedActions", out var actions))
            CollectVideos(actions, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectVideos(acia, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var rcic))
            CollectVideos(rcic, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectVideos(ci, items, ref continuationToken, ref trackingParams);
    }


    private static void CollectPlaylists(JsonElement element, List<PlaylistSummary> items,
        ref string? continuationToken, ref string? trackingParams)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectPlaylists(item, items, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok))
        {
            continuationToken = tok;
            trackingParams = trk;
            return;
        }

        if (element.TryGetProperty("playlistRenderer", out var pr))
        {
            var summary = SearchHandler.ParsePlaylistSummary(pr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("gridPlaylistRenderer", out var gpr))
        {
            var summary = SearchHandler.ParsePlaylistSummary(gpr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("lockupViewModel", out var lockup))
        {
            var res = SearchHandler.ParseLockupViewModel(lockup);
            if (res is PlaylistSearchResult psr)
                items.Add(psr.Playlist);
            return;
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectPlaylists(contents, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("items", out var listItems))
            CollectPlaylists(listItems, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richItemRenderer", out var rir) && rir.TryGetProperty("content", out var rc))
            CollectPlaylists(rc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectPlaylists(tc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr))
            CollectPlaylists(tcbrr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabs", out var tabs))
            CollectPlaylists(tabs, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richGridRenderer", out var rgr))
            CollectPlaylists(rgr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("gridRenderer", out var grid))
            CollectPlaylists(grid, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectPlaylists(slr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
            CollectPlaylists(isr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("onResponseReceivedActions", out var actions))
            CollectPlaylists(actions, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectPlaylists(acia, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var rcic))
            CollectPlaylists(rcic, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectPlaylists(ci, items, ref continuationToken, ref trackingParams);
    }
}