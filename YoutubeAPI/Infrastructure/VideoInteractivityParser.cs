using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal static class VideoInteractivityParser
{
    private const string DescriptionPanel = "engagement-panel-structured-description";
    private static readonly string[] EndpointNames = ["action", "endpoint", "navigationEndpoint", "onTapCommand"];
    private static readonly string[] ImageNames = ["videoThumbnail", "thumbnail", "thumbnailDetails", "image", "channelThumbnail", "avatar"];
    private static readonly IReadOnlyList<Thumbnail> NoImages = [];

    internal static VideoInteractivity Parse(JsonElement root, bool watchNext = false)
    {
        var descriptionCards = watchNext ? ParseWatchCards(root) : null;
        var playerCards = ParseCards(root, descriptionCards, out var paired);
        return new VideoInteractivity(MergeCards(playerCards, paired ? null : descriptionCards), ParseEndScreen(root));
    }

    internal static VideoInteractivity Merge(VideoInteractivity? player, VideoInteractivity? watch)
    {
        if (player is null) return watch ?? VideoInteractivity.Empty;
        if (watch is null) return player;
        var endScreen = player.EndScreen;
        if (watch.EndScreen is { } other && endScreen is not { Elements.Count: > 0 })
            endScreen = other;
        return new VideoInteractivity(MergeCards(player.Cards, watch.Cards), endScreen);
    }

    private static VideoCards? MergeCards(VideoCards? primary, VideoCards? supplemental)
    {
        if (primary is null) return supplemental;
        if (supplemental is null) return primary;
        List<VideoCard>? combined = null;
        foreach (var card in supplemental.Items)
        {
            var match = -1;
            var items = combined ?? primary.Items;
            for (var i = 0; i < items.Count; i++)
                if (SameCard(items[i], card))
                {
                    match = i;
                    break;
                }

            combined ??= [.. primary.Items];
            if (match < 0)
                combined.Add(card);
            else
            {
                var original = combined[match];
                combined[match] = original with
                {
                    Id = original.Id ?? card.Id,
                    Title = original.Title ?? card.Title,
                    Message = original.Message ?? card.Message,
                    Description = original.Description ?? card.Description,
                    Metadata = original.Metadata ?? card.Metadata,
                    Byline = original.Byline ?? card.Byline,
                    DurationText = original.DurationText ?? card.DurationText,
                    CallToAction = original.CallToAction ?? card.CallToAction,
                    Thumbnails = original.Thumbnails.Count > 0 ? original.Thumbnails : card.Thumbnails,
                    Teaser = original.Teaser ?? card.Teaser,
                    Cues = original.Cues.Count > 0 ? original.Cues : card.Cues,
                    Destination = original.Destination is null or UnknownDestination ? card.Destination ?? original.Destination : original.Destination
                };
            }
        }
        return new VideoCards(primary.Header ?? supplemental.Header, primary.AllowTeaserDismiss ?? supplemental.AllowTeaserDismiss,
            combined ?? primary.Items);
    }

    private static bool SameCard(VideoCard first, VideoCard second)
    {
        if (first.Id is { } id && second.Id is { } otherId)
            return id == otherId;
        // Only use destination identity for untimed copies from the watch description, not distinct timed cues.
        if (first.Cues.Count > 0 && second.Cues.Count > 0) return false;
        return (first.Destination, second.Destination) switch
        {
            (VideoDestination a, VideoDestination b) => a.Id == b.Id && a.Start == b.Start,
            (PlaylistDestination a, PlaylistDestination b) => a.Id == b.Id,
            (ChannelDestination a, ChannelDestination b) => a.Id == b.Id,
            (ExternalLinkDestination a, ExternalLinkDestination b) => a.TargetUrl == b.TargetUrl,
            _ => false
        };
    }

    private static VideoCards? ParseCards(JsonElement root, VideoCards? description, out bool paired)
    {
        paired = false;
        var collection = root.GetPropertyOrDefault("cards").GetPropertyOrDefault("cardCollectionRenderer");
        if (collection.ValueKind != JsonValueKind.Object) return null;
        var cards = new List<VideoCard>();
        List<(double Offset, int CardIndex)>? scrollTargets = null;
        foreach (var entry in Array(collection, "cards"))
        {
            var card = entry.GetPropertyOrDefault("cardRenderer");
            if (card.ValueKind != JsonValueKind.Object) continue;
            var (kind, content) = Renderer(card.GetPropertyOrDefault("content"));
            var (_, teaser) = Renderer(card.GetPropertyOrDefault("teaser"));
            var parsedTeaser = teaser.ValueKind == JsonValueKind.Object
                ? new CardTeaser(Text(teaser, "message") ?? Text(teaser, "text"), Bool(teaser, "prominent"), Images(teaser) ?? NoImages)
                : null;
            var cues = new List<CardCue>();
            foreach (var cue in Array(card, "cueRanges"))
            {
                var window = Window(cue, "startCardActiveMs", "endCardActiveMs");
                if (window.End == TimeSpan.Zero) window = window with { End = null };
                var teaserDuration = Milliseconds(cue, "teaserDurationMs");
                var iconDuration = Milliseconds(cue, "iconAfterTeaserMs");
                if (window != default || teaserDuration is not null || iconDuration is not null)
                    cues.Add(new CardCue(window, teaserDuration, iconDuration));
            }
            var command = teaser.GetPropertyOrDefault("onTapCommand");
            var section = command.GetPropertyOrDefault("showEngagementPanelEndpoint");
            if (kind is null && Text(section, "panelIdentifier") == DescriptionPanel)
            {
                var scroll = section.GetPropertyOrDefault("engagementPanelExtras").GetPropertyOrDefault("sectionListEngagementPanelExtras");
                if (Text(scroll, "scrollToItemSectionIdentifier") == "infocards-item-section")
                    (scrollTargets ??= []).Add((Number(scroll, "scrollToItemSectionOffsetDistance") ?? double.NaN, cards.Count));
            }
            cards.Add(ReadCardContent(kind, content, command) with
            {
                Id = Text(card, "cardId") ?? Text(content, "cardId"),
                Feature = Text(card, "feature"),
                Teaser = parsedTeaser,
                Cues = cues
            });
        }
        // WEB can return teaser commands that scroll to individual rows instead of carrying a link.
        // Pair by vertical order only for a complete, unambiguous set of offsets in that section.
        if (scrollTargets is { Count: > 0 } && description?.Items.Count == scrollTargets.Count)
        {
            scrollTargets.Sort(static (a, b) => a.Offset.CompareTo(b.Offset));
            if (scrollTargets[0].Offset >= 0 && !scrollTargets.Where((target, i) => i > 0 && target.Offset == scrollTargets[i - 1].Offset).Any())
            {
                for (var i = 0; i < scrollTargets.Count; i++)
                {
                    var index = scrollTargets[i].CardIndex;
                    var teaser = cards[index];
                    var card = description.Items[i];
                    cards[index] = card with { Id = teaser.Id ?? card.Id, Feature = teaser.Feature, Teaser = teaser.Teaser, Cues = teaser.Cues };
                }
                paired = true;
            }
        }
        return new VideoCards(Text(collection, "headerText") ?? (paired ? description?.Header : null), Bool(collection, "allowTeaserDismiss"), cards);
    }

    private static VideoCards? ParseWatchCards(JsonElement root)
    {
        List<VideoCard>? cards = null;
        string? header = null;
        foreach (var entry in Array(root, "engagementPanels"))
        {
            var panel = entry.GetPropertyOrDefault("engagementPanelSectionListRenderer");
            if ((Text(panel, "panelIdentifier") ?? Text(panel, "targetId")) != DescriptionPanel) continue;
            var description = panel.GetPropertyOrDefault("content").GetPropertyOrDefault("structuredDescriptionContentRenderer");
            foreach (var item in Array(description, "items"))
            {
                var section = item.GetPropertyOrDefault("videoDescriptionInfocardsSectionRenderer");
                foreach (var row in Array(section, "infocards"))
                {
                    var wrapper = row.GetPropertyOrDefault("compactInfocardRenderer");
                    if (wrapper.ValueKind != JsonValueKind.Object) continue;
                    var (kind, content) = Renderer(wrapper.GetPropertyOrDefault("content"));
                    if (content.ValueKind != JsonValueKind.Object) continue;
                    header ??= Text(section, "sectionTitle");
                    (cards ??= []).Add(ReadCardContent(kind, content) with
                    {
                        Id = Text(wrapper, "cardId") ?? Text(content, "cardId")
                    });
                }
            }
        }
        return cards is null ? null : new VideoCards(header, null, cards);
    }

    private static VideoCard ReadCardContent(string? kind, JsonElement content, JsonElement alternateEndpoint = default) => new()
    {
        Title = Text(content, "videoTitle") ?? Text(content, "playlistTitle") ?? Text(content, "channelTitle") ?? Text(content, "title") ?? Text(content, "question"),
        Description = Text(content, "description") ?? Text(content, "descriptionText"),
        Message = Text(content, "message") ?? Text(content, "customMessage"),
        Byline = Text(content, "channelName") ?? Text(content, "shortBylineText") ?? Text(content, "subtitle"),
        Metadata = Text(content, "viewCountText") ?? Text(content, "playlistVideoCount") ?? Text(content, "videoCountShortText") ??
                   Text(content, "subscriberCountText") ?? Text(content, "metadataDetails") ?? Text(content, "metadata"),
        DurationText = Text(content, "lengthString") ?? Text(content, "lengthText") ?? OverlayDuration(content),
        CallToAction = Text(content, "callToAction"),
        Thumbnails = Images(content) ?? NoImages,
        Destination = Destination(Endpoint(content), kind) ?? Destination(alternateEndpoint, null) ??
                      (kind is null ? null : new UnknownDestination(kind))
    };

    private static VideoEndScreen? ParseEndScreen(JsonElement root)
    {
        var screen = root.GetPropertyOrDefault("endscreen").GetPropertyOrDefault("endscreenRenderer");
        if (screen.ValueKind != JsonValueKind.Object) return null;
        var elements = new List<EndScreenElement>();
        foreach (var entry in Array(screen, "elements"))
        {
            var (renderer, item) = Renderer(entry);
            if (renderer is null || !renderer.StartsWith("endscreen", StringComparison.OrdinalIgnoreCase)) continue;
            var style = Text(item, "style");
            var endpoint = Endpoint(item);
            var kind = style switch
            {
                "VIDEO" or "VIDEO_BEST_FOR_VIEWER" or "VIDEO_MOST_RECENT_UPLOAD" => EndScreenElementKind.Video,
                "PLAYLIST" => EndScreenElementKind.Playlist,
                "CHANNEL" or "SUBSCRIBE" => EndScreenElementKind.Channel,
                "WEBSITE" or "LINK" => EndScreenElementKind.Link,
                "MERCHANDISE" => EndScreenElementKind.Merchandise,
                _ => EndScreenElementKind.Unknown
            };
            var target = Destination(endpoint, null);
            var selection = (Text(item, "videoSelectionType") ?? style) switch
            {
                "BEST_FOR_VIEWER" or "VIDEO_BEST_FOR_VIEWER" => VideoRecommendationKind.BestForViewer,
                "MOST_RECENT_UPLOAD" or "VIDEO_MOST_RECENT_UPLOAD" => VideoRecommendationKind.MostRecentUpload,
                _ => (VideoRecommendationKind?)null
            };
            if (selection is { } policy)
            {
                target = new RecommendedVideoDestination(policy, (target as VideoDestination)?.Id) { Url = target?.Url };
                if (kind == EndScreenElementKind.Unknown) kind = EndScreenElementKind.Video;
            }
            elements.Add(new EndScreenElement
            {
                Id = Text(item, "id"), Kind = kind, Style = style,
                Title = Text(item, "title"), Metadata = Text(item, "metadata"), CallToAction = Text(item, "callToAction"),
                PlaylistLength = Text(item, "playlistLength"), DurationText = OverlayDuration(item), IsSubscribe = Bool(item, "isSubscribe"),
                Layout = new EndScreenLayout(Number(item, "left"), Number(item, "top"), Number(item, "width"), Number(item, "height"), Number(item, "aspectRatio")),
                Window = Window(item), Thumbnails = Images(item) ?? NoImages, Icons = ReadImages(item, "icon"), Destination = target
            });
        }
        return new VideoEndScreen(Window(screen), elements);
    }

    internal static InteractiveDestination? Destination(JsonElement endpoint, string? kind)
    {
        if (endpoint.ValueKind != JsonValueKind.Object) return null;
        var watch = endpoint.GetPropertyOrDefault("watchEndpoint");
        var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
        var web = endpoint.GetPropertyOrDefault("urlEndpoint");
        var webUrl = HttpUrl(Text(web, "url"));
        var navigationUrl = webUrl ?? HttpUrl(Text(endpoint.GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata"), "url")) ?? HttpUrl(Text(browse, "canonicalBaseUrl"));
        var playlist = Text(watch, "playlistId") ?? Text(endpoint.GetPropertyOrDefault("watchPlaylistEndpoint"), "playlistId");
        var browseId = Text(browse, "browseId");
        if (playlist is null && browseId?.StartsWith("VL", StringComparison.Ordinal) == true) playlist = browseId[2..];
        var video = VideoId.TryParse(Text(watch, "videoId"), out var vid) ? (VideoId?)vid : null;
        var subscribe = endpoint.GetPropertyOrDefault("subscribeEndpoint");
        var channel = browseId ?? Text(subscribe, "channelId");
        var channels = subscribe.GetPropertyOrDefault("channelIds");
        if (channel is null && channels.ValueKind == JsonValueKind.Array && channels.GetArrayLength() == 1 &&
            channels[0].ValueKind == JsonValueKind.String)
            channel = channels[0].GetString();

        if (PlaylistId.TryParse(playlist, out var pid))
            return new PlaylistDestination(pid, video, Integer(watch, "index")) { Url = navigationUrl };
        if (video is { } videoId)
            return new VideoDestination(videoId, Time(watch, "startTimeSeconds", TimeSpan.TicksPerSecond)) { Url = navigationUrl };
        if (ChannelId.TryParse(channel, out var cid)) return new ChannelDestination(cid) { Url = navigationUrl };
        if (Text(endpoint.GetPropertyOrDefault("changeEngagementPanelVisibilityAction"), "targetId") == "engagement-panel-error-corrections")
            return new VideoCorrectionsDestination();
        if (Text(endpoint.GetPropertyOrDefault("showEngagementPanelEndpoint"), "panelIdentifier") == DescriptionPanel)
            return null;
        if (webUrl is not null)
        {
            if (TryYouTubeDestination(webUrl, out var typed)) return typed;
            var target = webUrl;
            if (IsYouTube(webUrl) && webUrl.AbsolutePath == "/redirect")
            {
                var query = YouTubeUrlParser.ParseQueryString(webUrl.Query);
                target = RedirectTarget(query.GetValueOrDefault("q") ?? query.GetValueOrDefault("url"));
                if (target is null) return new UnknownDestination(kind ?? "link") { Url = webUrl };
            }
            var window = Text(web, "target") switch { "TARGET_NEW_WINDOW" => true, "TARGET_CURRENT_WINDOW" => false, _ => (bool?)null };
            return new ExternalLinkDestination(target, window) { Url = webUrl };
        }
        if (navigationUrl is not null && TryYouTubeDestination(navigationUrl, out var destination)) return destination;
        foreach (var property in endpoint.EnumerateObject())
            if (property.Name.EndsWith("Endpoint", StringComparison.Ordinal) || property.Name.EndsWith("Command", StringComparison.Ordinal))
                return new UnknownDestination(kind ?? property.Name) { Url = navigationUrl };
        return navigationUrl is null ? null : new UnknownDestination(kind ?? "navigation") { Url = navigationUrl };
    }

    private static bool TryYouTubeDestination(Uri url, out InteractiveDestination? destination)
    {
        destination = null;
        if (!IsYouTube(url) && url.Host != "youtu.be") return false;
        var urlText = url.AbsoluteUri;
        var hasVideo = VideoId.TryParse(urlText, out var video);
        if (PlaylistId.TryParse(urlText, out var playlist)) destination = new PlaylistDestination(playlist, hasVideo ? video : null) { Url = url };
        else if (hasVideo) destination = new VideoDestination(video) { Url = url };
        else if (ChannelId.TryParse(urlText, out var channel)) destination = new ChannelDestination(channel) { Url = url };
        return destination is not null;
    }

    private static bool IsYouTube(Uri url) => url.Host == "youtube.com" || url.Host.EndsWith(".youtube.com", StringComparison.Ordinal);

    private static Uri? HttpUrl(string? value, bool relative = true)
    {
        if (value is null) return null;
        if (value.StartsWith("//", StringComparison.Ordinal)) value = "https:" + value;
        else if (relative && value.StartsWith('/') && !value.Contains('\\', StringComparison.Ordinal)) value = "https://www.youtube.com" + value;
        return Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" ? url : null;
    }

    private static Uri? RedirectTarget(string? value)
    {
        if (HttpUrl(value, relative: false) is { } absolute) return absolute;
        if (value is null) return null;
        // Some info cards carry a bare domain/path in q rather than an absolute URL.
        var end = value.AsSpan().IndexOfAny('/', '?', '#');
        var domain = end < 0 ? value.AsSpan() : value.AsSpan(0, end);
        return domain.Contains('.') && Uri.CheckHostName(domain.ToString()) == UriHostNameType.Dns ? HttpUrl("https://" + value) : null;
    }

    private static JsonElement Endpoint(JsonElement item)
    {
        foreach (var name in EndpointNames)
        {
            var value = item.GetPropertyOrDefault(name);
            if (value.ValueKind == JsonValueKind.Object) return value;
        }
        return default;
    }

    private static (string?, JsonElement) Renderer(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
            foreach (var property in node.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Object &&
                    (property.Name.EndsWith("Renderer", StringComparison.Ordinal) || property.Name.EndsWith("ViewModel", StringComparison.Ordinal)))
                    return (property.Name, property.Value);
        return default;
    }

    private static List<Thumbnail>? Images(JsonElement node)
    {
        List<Thumbnail>? images = null;
        foreach (var name in ImageNames)
            foreach (var image in ReadImages(node, name))
                if (!(images?.Contains(image) ?? false)) (images ??= []).Add(image);
        return images;
    }

    private static IReadOnlyList<Thumbnail> ReadImages(JsonElement node, string name)
    {
        var image = node.GetPropertyOrDefault(name);
        return image.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? image.GetThumbnails() : [];
    }

    private static string? OverlayDuration(JsonElement node)
    {
        foreach (var overlay in Array(node, "thumbnailOverlays"))
            if (Text(overlay.GetPropertyOrDefault("thumbnailOverlayTimeStatusRenderer"), "text") is { } text) return text;
        return null;
    }

    internal static PlaybackWindow Window(JsonElement node, string start = "startMs", string end = "endMs") =>
        new(Milliseconds(node, start), Milliseconds(node, end));
    internal static TimeSpan? Milliseconds(JsonElement node, string key) => Time(node, key, TimeSpan.TicksPerMillisecond);
    internal static TimeSpan? Time(JsonElement node, string key, long ticksPerUnit)
    {
        var value = node.GetPropertyOrDefault(key);
        var numeric = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
            _ => -1m
        };
        return numeric >= 0 && numeric <= long.MaxValue / (decimal)ticksPerUnit
            ? TimeSpan.FromTicks((long)(numeric * ticksPerUnit)) : null;
    }

    internal static int? Integer(JsonElement node, string key) => Number(node, key) is { } value && value is >= 0 and <= int.MaxValue &&
        value == Math.Truncate(value) ? (int)value : null;
    private static double? Number(JsonElement node, string key)
    {
        var value = node.GetPropertyOrDefault(key);
        var number = value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var parsed) => parsed,
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => double.NaN
        };
        return double.IsFinite(number) ? number : null;
    }

    private static bool? Bool(JsonElement node, string key) => node.GetPropertyOrDefault(key).ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.False => false, _ => null
    };
    private static string? Text(JsonElement node, string name)
    {
        var value = node.GetPropertyOrDefault(name);
        if (value.GetPropertyOrDefault("runs") is { ValueKind: JsonValueKind.Array } runs)
            foreach (var run in runs.EnumerateArray())
                if (run.ValueKind != JsonValueKind.Object) return null;
        return value.GetText(string.Empty) is { Length: > 0 } text ? text : null;
    }
    private static JsonElement.ArrayEnumerator Array(JsonElement node, string name) =>
        node.GetPropertyOrDefault(name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : default;
}
