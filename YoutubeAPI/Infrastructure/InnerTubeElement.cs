using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Videos;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal static partial class InnerTubeElement
{
    [GeneratedRegex(@"([\d\.,]+)\s*([KMBkmb])?")]
    private static partial Regex CountRegex();

    [GeneratedRegex(@"(\d+)\s+(second|minute|hour|day|week|month|year)s?\s+ago", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeDateRegex();

    private static readonly string[] ThumbnailWrapperProperties =
    [
        "thumbnail",
        "thumbnailViewModel",
        "collectionThumbnailViewModel",
        "primaryThumbnail",
        "contentPreviewImageViewModel",
        "channelThumbnailWithLinkRenderer",
        "decoratedAvatarViewModel",
        "avatar",
        "avatarViewModel",
        "image"
    ];

    private static readonly string[] TextWrapperProperties =
    [
        "dynamicTextViewModel",
        "pageHeaderTitleViewModel",
        "textViewModel",
        "attributedTitle",
        "text"
    ];

    extension(JsonElement element)
    {
        public JsonElement GetPropertyOrDefault(string propertyName)
        {
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(propertyName, out var prop))
                return prop;
            return default;
        }

        public string GetText(string propertyName = "text")
        {
            if (element.ValueKind == JsonValueKind.String) return element.GetString() ?? string.Empty;

            if (element.ValueKind != JsonValueKind.Object) return string.Empty;

            if (!string.IsNullOrEmpty(propertyName) && element.TryGetProperty(propertyName, out var target))
                return target.GetText(string.Empty);

            if (element.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
                return contentEl.GetString() ?? string.Empty;

            if (element.TryGetProperty("simpleText", out var simpleTextEl) &&
                simpleTextEl.ValueKind == JsonValueKind.String) return simpleTextEl.GetString() ?? string.Empty;

            if (element.TryGetProperty("runs", out var runsEl) && runsEl.ValueKind == JsonValueKind.Array)
            {
                var sb = new StringBuilder();
                foreach (var run in runsEl.EnumerateArray())

                    if (run.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                        sb.Append(textEl.GetString());
                    else if (run.TryGetProperty("content", out var runContentEl) &&
                             runContentEl.ValueKind == JsonValueKind.String) sb.Append(runContentEl.GetString());

                return sb.ToString();
            }
            foreach (var textPropertyName in TextWrapperProperties)
                if (element.TryGetProperty(textPropertyName, out var nested))
                {
                    var text = nested.GetText(string.Empty);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }

            if (element.TryGetProperty("accessibility", out var accessibility) &&
                accessibility.TryGetProperty("accessibilityData", out var accessibilityData) &&
                accessibilityData.TryGetProperty("label", out var label) &&
                label.ValueKind == JsonValueKind.String)
                return label.GetString() ?? string.Empty;

            return string.Empty;
        }

        public IReadOnlyList<Thumbnail> GetThumbnails(string propertyName = "thumbnails")
        {
            var list = new List<Thumbnail>();

            var target = element;
            if (!string.IsNullOrEmpty(propertyName) && element.ValueKind == JsonValueKind.Object)
            {
                if (element.TryGetProperty(propertyName, out var prop))
                    target = prop;
                else if (element.TryGetProperty("thumbnail", out var thumbProp))
                    target = thumbProp;
                else if (element.TryGetProperty("thumbnailViewModel", out var vmProp))
                    target = vmProp;
                else if (element.TryGetProperty("image", out var imageProp))
                    target = imageProp;
                else if (element.TryGetProperty("avatarViewModel", out var avatarProp))
                    target = avatarProp;
                else if (element.TryGetProperty("decoratedAvatarViewModel", out var decoratedAvatarProp))
                    target = decoratedAvatarProp;
            }

            CollectThumbnails(target, list);
            return list;
        }

        private static void CollectThumbnails(JsonElement node, List<Thumbnail> thumbnails)
        {
            if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                    CollectThumbnails(item, thumbnails);

                return;
            }

            if (node.ValueKind != JsonValueKind.Object)
                return;

            if (node.TryGetProperty("url", out var urlElement) &&
                urlElement.ValueKind == JsonValueKind.String)
            {
                var url = urlElement.GetString();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    {
                        var width = node.TryGetProperty("width", out var widthElement) &&
                                    widthElement.ValueKind == JsonValueKind.Number && widthElement.TryGetInt32(out var widthValue)
                            ? widthValue
                            : 0;
                        var height = node.TryGetProperty("height", out var heightElement) &&
                                     heightElement.ValueKind == JsonValueKind.Number && heightElement.TryGetInt32(out var heightValue)
                            ? heightValue
                            : 0;
                        thumbnails.Add(new Thumbnail(uri, width, height));
                    }
                }

                return;
            }

            if (node.TryGetProperty("thumbnails", out var nestedThumbnails))
            {
                CollectThumbnails(nestedThumbnails, thumbnails);
                return;
            }

            if (node.TryGetProperty("sources", out var sources))
            {
                CollectThumbnails(sources, thumbnails);
                return;
            }

            foreach (var propertyName in ThumbnailWrapperProperties)
                if (node.TryGetProperty(propertyName, out var nested))
                {
                    CollectThumbnails(nested, thumbnails);
                    return;
                }
        }

        public bool IsVerified()
        {
            if (element.ValueKind != JsonValueKind.Object)
                return false;

            if (element.TryGetProperty("isVerified", out var v) &&
                v.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return v.GetBoolean();

            if (element.TryGetProperty("ownerBadges", out var ownerBadges) &&
                ownerBadges.ValueKind == JsonValueKind.Array)
                foreach (var badge in ownerBadges.EnumerateArray())
                    if (badge.TryGetProperty("metadataBadgeRenderer", out var mbr))
                    {
                        var style = mbr.TryGetProperty("style", out var s) ? s.GetString() ?? "" : "";
                        if (style.Contains("VERIFIED", StringComparison.OrdinalIgnoreCase) ||
                            style.Contains("OFFICIAL_ARTIST", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }

            if (element.TryGetProperty("authorBadges", out var authorBadges) &&
                authorBadges.ValueKind == JsonValueKind.Array)
                foreach (var badge in authorBadges.EnumerateArray())
                    if (badge.TryGetProperty("metadataBadgeRenderer", out var mbr))
                    {
                        var style = mbr.TryGetProperty("style", out var s) ? s.GetString() ?? "" : "";
                        if (style.Contains("VERIFIED", StringComparison.OrdinalIgnoreCase) ||
                            style.Contains("OFFICIAL_ARTIST", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }

            if (element.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
                foreach (var badge in badges.EnumerateArray())
                    if (badge.TryGetProperty("metadataBadgeRenderer", out var mbr))
                    {
                        var style = mbr.TryGetProperty("style", out var s) ? s.GetString() ?? "" : "";
                        if (style.Contains("VERIFIED", StringComparison.OrdinalIgnoreCase) ||
                            style.Contains("OFFICIAL_ARTIST", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }

            var accessibility = element.GetText("accessibility");
            return accessibility.Contains("verified", StringComparison.OrdinalIgnoreCase);
        }

        public (string? Token, string? TrackingParams) ExtractContinuation()
        {
            if (element.ValueKind != JsonValueKind.Object)
                return (null, null);

            if (element.TryGetProperty("continuationItemRenderer", out var cir))
            {
                var tracking = cir.TryGetProperty("trackingParams", out var tp) ? tp.GetString() : null;
                if (cir.TryGetProperty("continuationEndpoint", out var ep) &&
                    ep.TryGetProperty("continuationCommand", out var cc) &&
                    cc.TryGetProperty("token", out var tok))
                    return (tok.GetString(), tracking);

                if (cir.TryGetProperty("button", out var button))
                {
                    if (button.TryGetProperty("buttonRenderer", out var br))
                    {
                        var buttonTracking = br.TryGetProperty("trackingParams", out var btp)
                            ? btp.GetString()
                            : tracking;
                        if (br.TryGetProperty("command", out var cmd) &&
                            cmd.TryGetProperty("continuationCommand", out var bcc) &&
                            bcc.TryGetProperty("token", out var btok))
                            return (btok.GetString(), buttonTracking);
                        if (br.TryGetProperty("serviceEndpoint", out var sep) &&
                            sep.TryGetProperty("continuationCommand", out var scc) &&
                            scc.TryGetProperty("token", out var stok))
                            return (stok.GetString(), buttonTracking);
                    }
                    else if (button.TryGetProperty("buttonViewModel", out var bvm) &&
                             bvm.TryGetProperty("onTap", out var onTap))
                    {
                        var cmdTarget = onTap.TryGetProperty("innertubeCommand", out var itc) ? itc : onTap;
                        if (cmdTarget.TryGetProperty("continuationCommand", out var vmcc) &&
                            vmcc.TryGetProperty("token", out var vmtok))
                            return (vmtok.GetString(), tracking);
                    }
                }
            }

            if (element.TryGetProperty("continuationItemViewModel", out var civm) &&
                civm.TryGetProperty("continuationCommand", out var civmCmd))
            {
                var inner = civmCmd.TryGetProperty("innertubeCommand", out var itc) ? itc : civmCmd;
                var tracking = inner.TryGetProperty("clickTrackingParams", out var tp) ? tp.GetString() : null;
                if (inner.TryGetProperty("continuationCommand", out var cc) &&
                    cc.TryGetProperty("token", out var tok))
                    return (tok.GetString(), tracking);
            }

            if (element.TryGetProperty("continuationEndpoint", out var cep) &&
                cep.TryGetProperty("continuationCommand", out var ccmd) &&
                ccmd.TryGetProperty("token", out var tok2))
            {
                var tracking = element.TryGetProperty("trackingParams", out var tp) ? tp.GetString() : null;
                return (tok2.GetString(), tracking);
            }

            if (element.TryGetProperty("continuationCommand", out var directCommand) &&
                directCommand.TryGetProperty("token", out var directToken))
            {
                var tracking = element.TryGetProperty("trackingParams", out var tp) ? tp.GetString() : null;
                return (directToken.GetString(), tracking);
            }

            if (element.TryGetProperty("nextContinuationData", out var ncd) &&
                ncd.TryGetProperty("continuation", out var tok3))
            {
                var tracking = ncd.TryGetProperty("clickTrackingParams", out var tp) ? tp.GetString() : null;
                return (tok3.GetString(), tracking);
            }

            if (!element.TryGetProperty("reloadContinuationData", out var rcd) ||
                !rcd.TryGetProperty("continuation", out var tok4)) return (null, null);
            {
                var tracking = rcd.TryGetProperty("clickTrackingParams", out var tp) ? tp.GetString() : null;
                return (tok4.GetString(), tracking);
            }
        }

        public string? FindBrowseId()
        {
            return FindBrowseIdCore(element, 0);
        }

        public IReadOnlyList<ChannelSummary> ParseCollaboratorChannels()
        {
            var results = new List<ChannelSummary>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            CollectCollaboratorChannels(element, results, seenIds, 0);
            return results;
        }

        private static void CollectCollaboratorChannels(
            JsonElement node,
            List<ChannelSummary> results,
            HashSet<string> seenIds,
            int depth)
        {
            if (depth > 18)
                return;

            if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                    CollectCollaboratorChannels(item, results, seenIds, depth + 1);
                return;
            }

            if (node.ValueKind != JsonValueKind.Object)
                return;

            if (node.TryGetProperty("showDialogCommand", out var showDialog))
            {
                var listItems = showDialog
                    .GetPropertyOrDefault("panelLoadingStrategy")
                    .GetPropertyOrDefault("inlineContent")
                    .GetPropertyOrDefault("dialogViewModel")
                    .GetPropertyOrDefault("customContent")
                    .GetPropertyOrDefault("listViewModel")
                    .GetPropertyOrDefault("listItems");

                if (listItems.ValueKind == JsonValueKind.Array)
                {
                    foreach (var listItem in listItems.EnumerateArray())
                    {
                        if (!listItem.TryGetProperty("listItemViewModel", out var livm) ||
                            livm.ValueKind != JsonValueKind.Object)
                            continue;

                        var channel = ParseCollaboratorListItem(livm);
                        if (channel is not null && seenIds.Add(channel.Id.Value))
                            results.Add(channel);
                    }
                }

                return;
            }

            foreach (var propName in CollaboratorTraversalProperties)
            {
                if (node.TryGetProperty(propName, out var child))
                    CollectCollaboratorChannels(child, results, seenIds, depth + 1);
            }
        }

        private static ChannelSummary? ParseCollaboratorListItem(JsonElement livm)
        {
            var browseIdStr = livm.FindBrowseId();
            if (string.IsNullOrWhiteSpace(browseIdStr) || !ChannelId.TryParse(browseIdStr, out var channelId))
                return null;

            var title = livm.GetText("title");
            if (string.IsNullOrWhiteSpace(title))
                title = "Unknown";

            var subtitle = livm.GetText("subtitle");
            string? handle = ExtractCanonicalHandle(livm);
            if (string.IsNullOrWhiteSpace(handle) && !string.IsNullOrWhiteSpace(subtitle))
            {
                foreach (var part in subtitle.Split(['·', '•'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.StartsWith('@'))
                    {
                        handle = part;
                        break;
                    }
                }
            }

            long? subscriberCount = null;
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                foreach (var part in subtitle.Split(['·', '•'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.Contains("subscriber", StringComparison.OrdinalIgnoreCase))
                    {
                        subscriberCount = ParseCount(part);
                        break;
                    }
                }
            }

            var thumbnails = livm.TryGetProperty("leadingAccessory", out var leading)
                ? leading.GetThumbnails()
                : livm.GetThumbnails();

            var isVerified = livm.IsVerified() || HasVerifiedAttachment(livm.GetPropertyOrDefault("title"));

            return new ChannelSummary(
                channelId,
                title,
                handle,
                new Uri($"https://www.youtube.com/channel/{channelId}"),
                thumbnails,
                isVerified,
                subscriberCount);
        }

        private static string? ExtractCanonicalHandle(JsonElement node, int depth = 0)
        {
            if (depth > 10)
                return null;

            if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                {
                    var found = ExtractCanonicalHandle(item, depth + 1);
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

            foreach (var prop in new[] { "rendererContext", "commandContext", "onTap", "innertubeCommand", "navigationEndpoint", "endpoint" })
            {
                if (node.TryGetProperty(prop, out var child))
                {
                    var found = ExtractCanonicalHandle(child, depth + 1);
                    if (!string.IsNullOrWhiteSpace(found))
                        return found;
                }
            }

            return null;
        }

        private static bool HasVerifiedAttachment(JsonElement titleNode)
        {
            if (titleNode.ValueKind != JsonValueKind.Object ||
                !titleNode.TryGetProperty("attachmentRuns", out var runs) ||
                runs.ValueKind != JsonValueKind.Array)
                return false;

            foreach (var run in runs.EnumerateArray())
            {
                var raw = run.GetRawText();
                if (raw.Contains("CHECK_CIRCLE", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("OFFICIAL_ARTIST", StringComparison.OrdinalIgnoreCase) ||
                    raw.Contains("VERIFIED", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string? FindBrowseIdCore(JsonElement node, int depth)
        {
            if (depth > 16)
                return null;

            if (node.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in node.EnumerateArray())
                {
                    var result = FindBrowseIdCore(item, depth + 1);
                    if (!string.IsNullOrWhiteSpace(result))
                        return result;
                }

                return null;
            }

            if (node.ValueKind != JsonValueKind.Object)
                return null;

            if (node.TryGetProperty("browseEndpoint", out var browseEndpoint))
            {
                if (browseEndpoint.TryGetProperty("browseId", out var browseId) &&
                    browseId.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(browseId.GetString()) &&
                    ChannelId.TryParse(browseId.GetString(), out var channelId))
                    return channelId.Value;

                if (browseEndpoint.TryGetProperty("canonicalBaseUrl", out var canonicalBaseUrl) &&
                    canonicalBaseUrl.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(canonicalBaseUrl.GetString()) &&
                    ChannelId.TryParse(canonicalBaseUrl.GetString(), out var channelIdFromUrl))
                    return channelIdFromUrl.Value;
            }

            if (node.TryGetProperty("channelId", out var directChannelId) &&
                directChannelId.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(directChannelId.GetString()) &&
                ChannelId.TryParse(directChannelId.GetString(), out var channelIdFromProp))
                return channelIdFromProp.Value;

            foreach (var propName in BrowseIdTraversalProperties)
            {
                if (!node.TryGetProperty(propName, out var child))
                    continue;

                var result = FindBrowseIdCore(child, depth + 1);
                if (!string.IsNullOrWhiteSpace(result))
                    return result;
            }

            if (node.TryGetProperty("title", out var title) &&
                title.ValueKind == JsonValueKind.Object &&
                title.TryGetProperty("runs", out var titleRuns))
            {
                var result = FindBrowseIdCore(titleRuns, depth + 1);
                if (!string.IsNullOrWhiteSpace(result))
                    return result;
            }

            return null;
        }
    }

    private static readonly string[] BrowseIdTraversalProperties =
    [
        "navigationEndpoint",
        "endpoint",
        "serviceEndpoint",
        "onTap",
        "innertubeCommand",
        "commandContext",
        "rendererContext",
        "ownerText",
        "longBylineText",
        "shortBylineText",
        "runs",
        "channelThumbnailSupportedRenderers",
        "channelThumbnailWithLinkRenderer",
        "avatar",
        "avatarStack",
        "avatarStackViewModel",
        "leadingAccessory",
        "attributedTitle",
        "decoratedAvatarViewModel",
        "avatarViewModel",
        "image",
        "videoOwnerRenderer",
        "metadata",
        "lockupMetadataViewModel",
        "contentMetadataViewModel",
        "metadataRows",
        "metadataParts",
        "text",
        "commandRuns",
        "showDialogCommand",
        "panelLoadingStrategy",
        "inlineContent",
        "dialogViewModel",
        "customContent",
        "listViewModel",
        "listItems",
        "listItemViewModel",
        "header",
        "pageHeaderRenderer",
        "content",
        "pageHeaderViewModel",
        "c4TabbedHeaderRenderer",
        "carouselHeaderRenderer",
        "channelMetadataRenderer"
    ];

    private static readonly string[] CollaboratorTraversalProperties =
    [
        "navigationEndpoint",
        "endpoint",
        "onTap",
        "innertubeCommand",
        "commandContext",
        "rendererContext",
        "ownerText",
        "longBylineText",
        "shortBylineText",
        "runs",
        "title",
        "attributedTitle",
        "commandRuns",
        "avatar",
        "avatarStack",
        "avatarStackViewModel",
        "decoratedAvatarViewModel",
        "image",
        "metadata",
        "lockupMetadataViewModel",
        "contentMetadataViewModel",
        "metadataRows",
        "metadataParts",
        "text"
    ];

    public static TimeSpan? ParseDuration(string? durationText)
    {
        if (string.IsNullOrWhiteSpace(durationText))
            return null;

        var clean = durationText.Trim();
        var parts = clean.Split(':');
        switch (parts.Length)
        {
            case 2 when int.TryParse(parts[0], out var minutes) && int.TryParse(parts[1], out var seconds):
                return new TimeSpan(0, minutes, seconds);
            case 3 when int.TryParse(parts[0], out var hours) && int.TryParse(parts[1], out var min) &&
                        int.TryParse(parts[2], out var sec):
                return new TimeSpan(hours, min, sec);
        }

        if (long.TryParse(clean, out var totalSeconds)) return TimeSpan.FromSeconds(totalSeconds);

        return null;
    }

    public static TimeSpan? ParseVideoDuration(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var duration = ParseDuration(element.GetText("lengthText"));
        if (duration is not null)
            return duration;

        if (element.TryGetProperty("thumbnailOverlays", out var thumbnailOverlays))
        {
            duration = ParseClassicDurationOverlay(thumbnailOverlays);
            if (duration is not null)
                return duration;
        }

        var thumbnailViewModel = element.GetPropertyOrDefault("contentImage")
            .GetPropertyOrDefault("thumbnailViewModel");
        if (thumbnailViewModel.ValueKind == JsonValueKind.Object &&
            thumbnailViewModel.TryGetProperty("overlays", out var overlays))
            return ParseModernDurationOverlay(overlays);

        return null;
    }

    private static TimeSpan? ParseClassicDurationOverlay(JsonElement overlays)
    {
        if (overlays.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var overlay in overlays.EnumerateArray())
        {
            if (!overlay.TryGetProperty("thumbnailOverlayTimeStatusRenderer", out var timeStatus))
                continue;

            var duration = ParseDuration(timeStatus.GetText("text"));
            if (duration is not null)
                return duration;
        }

        return null;
    }

    private static TimeSpan? ParseModernDurationOverlay(JsonElement overlays)
    {
        if (overlays.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var overlay in overlays.EnumerateArray())
        {
            if (overlay.TryGetProperty("thumbnailOverlayTimeStatusRenderer", out var timeStatus))
            {
                var duration = ParseDuration(timeStatus.GetText("text"));
                if (duration is not null)
                    return duration;
            }

            if (overlay.TryGetProperty("thumbnailBottomOverlayViewModel", out var bottomOverlay))
            {
                var duration = ParseModernBadgeDuration(bottomOverlay.GetPropertyOrDefault("badges"));
                duration ??= ParseModernBadgeDuration(bottomOverlay.GetPropertyOrDefault("badge"));
                if (duration is not null)
                    return duration;
            }

            if (overlay.TryGetProperty("thumbnailOverlayBadgeViewModel", out var badgeOverlay))
            {
                var duration = ParseModernBadgeDuration(badgeOverlay.GetPropertyOrDefault("thumbnailBadges"));
                if (duration is not null)
                    return duration;
            }
        }

        return null;
    }

    private static TimeSpan? ParseModernBadgeDuration(JsonElement badges)
    {
        if (badges.ValueKind == JsonValueKind.Object)
        {
            var badgeViewModel = badges.TryGetProperty("thumbnailBadgeViewModel", out var viewModel)
                ? viewModel
                : badges;
            return ParseDuration(badgeViewModel.GetText("text"));
        }

        if (badges.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var badge in badges.EnumerateArray())
        {
            var badgeViewModel = badge.TryGetProperty("thumbnailBadgeViewModel", out var viewModel)
                ? viewModel
                : badge;
            var duration = ParseDuration(badgeViewModel.GetText("text"));
            if (duration is not null)
                return duration;
        }

        return null;
    }

    public static long? ParseCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var trimmed = text.Trim();
        // Match numbers like 1,234,567 or 1.2M or 500K or 500
        var match = CountRegex().Match(trimmed);
        if (!match.Success)
            return null;

        var numStr = match.Groups[1].Value.Replace(",", "");
        if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            return null;

        var multiplier = match.Groups[2].Value.ToUpperInvariant();
        switch (multiplier)
        {
            case "K":
                num *= 1_000;
                break;
            case "M":
                num *= 1_000_000;
                break;
            case "B":
                num *= 1_000_000_000;
                break;
        }

        return (long)num;
    }

    /// <summary>
    ///     Parses viewer-specific watch progress and saved resume state from known InnerTube renderer paths.
    /// </summary>
    public static VideoPlaybackProgress? ParsePlaybackProgress(JsonElement element)
    {
        var state = new PlaybackProgressState();
        CollectTargetedPlaybackProgress(element, ref state);

        if (!state.WatchedPercent.HasValue && !state.ResumePosition.HasValue && !state.IsCompleted)
            return null;

        var watchedFraction = state.WatchedPercent / 100;
        if (watchedFraction is < 0 or > 1)
            watchedFraction = null;

        return new VideoPlaybackProgress(watchedFraction, state.ResumePosition,
            state.IsCompleted || watchedFraction >= 1);
    }

    private static void CollectTargetedPlaybackProgress(
        JsonElement element,
        ref PlaybackProgressState state,
        bool allowWatchEndpointStartTime = false)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                CollectPlaybackProgressSubtree(child, ref state, allowWatchEndpointStartTime);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        CheckTopLevelProgressProperties(element, ref state, allowWatchEndpointStartTime);

        if (element.TryGetProperty("lockupViewModel", out var lockup))
            CollectTargetedPlaybackProgress(lockup, ref state, allowWatchEndpointStartTime);

        if (element.TryGetProperty("thumbnailOverlays", out var thumbnailOverlays))
            CollectPlaybackProgressSubtree(thumbnailOverlays, ref state, false);

        if (element.TryGetProperty("overlays", out var overlays))
            CollectPlaybackProgressSubtree(overlays, ref state, false);

        if (element.TryGetProperty("contentImage", out var contentImage) &&
            contentImage.ValueKind == JsonValueKind.Object &&
            contentImage.TryGetProperty("thumbnailViewModel", out var contentThumbVm) &&
            contentThumbVm.ValueKind == JsonValueKind.Object)
        {
            if (contentThumbVm.TryGetProperty("overlays", out var contentOverlays))
                CollectPlaybackProgressSubtree(contentOverlays, ref state, false);
            if (contentThumbVm.TryGetProperty("thumbnailOverlays", out var contentThumbOverlays))
                CollectPlaybackProgressSubtree(contentThumbOverlays, ref state, false);
        }

        if (element.TryGetProperty("thumbnail", out var thumbnail) &&
            thumbnail.ValueKind == JsonValueKind.Object &&
            thumbnail.TryGetProperty("thumbnailViewModel", out var thumbVm) &&
            thumbVm.ValueKind == JsonValueKind.Object)
        {
            if (thumbVm.TryGetProperty("overlays", out var thumbOverlays))
                CollectPlaybackProgressSubtree(thumbOverlays, ref state, false);
            if (thumbVm.TryGetProperty("thumbnailOverlays", out var thumbThumbOverlays))
                CollectPlaybackProgressSubtree(thumbThumbOverlays, ref state, false);
        }

        if (element.TryGetProperty("playbackContext", out var playbackContext))
            CollectPlaybackProgressSubtree(playbackContext, ref state, false);

        if (element.TryGetProperty("navigationEndpoint", out var navEndpoint))
            CollectWatchEndpointProgress(navEndpoint, ref state);

        if (element.TryGetProperty("currentVideoEndpoint", out var currentEndpoint))
            CollectWatchEndpointProgress(currentEndpoint, ref state);

        if (element.TryGetProperty("watchEndpoint", out var watchEndpoint))
            CollectPlaybackProgressSubtree(watchEndpoint, ref state, allowWatchEndpointStartTime: true);

        if (element.TryGetProperty("rendererContext", out var rendererContext) &&
            rendererContext.ValueKind == JsonValueKind.Object &&
            rendererContext.TryGetProperty("commandContext", out var cmdContext) &&
            cmdContext.ValueKind == JsonValueKind.Object &&
            cmdContext.TryGetProperty("onTap", out var onTap) &&
            onTap.ValueKind == JsonValueKind.Object &&
            onTap.TryGetProperty("innertubeCommand", out var itc))
            CollectWatchEndpointProgress(itc, ref state);

        if (element.TryGetProperty("playerOverlayRenderer", out var playerOverlay))
            CollectPlaybackProgressSubtree(playerOverlay, ref state, false);

        if (element.TryGetProperty("thumbnailOverlayResumePlaybackRenderer", out var resumeOverlay))
            CollectPlaybackProgressSubtree(resumeOverlay, ref state, false);

        if (element.TryGetProperty("thumbnailOverlayPlaybackStatusRenderer", out var statusOverlay))
            CollectPlaybackProgressSubtree(statusOverlay, ref state, false);

        if (element.TryGetProperty("thumbnailBottomOverlayViewModel", out var bottomOverlay))
            CollectPlaybackProgressSubtree(bottomOverlay, ref state, false);

        if (element.TryGetProperty("thumbnailOverlayProgressBarViewModel", out var progressBarOverlay))
            CollectPlaybackProgressSubtree(progressBarOverlay, ref state, false);

        if (element.TryGetProperty("contentPlaybackContext", out var contentPlaybackContext))
            CollectPlaybackProgressSubtree(contentPlaybackContext, ref state, false);
    }

    private static void CollectWatchEndpointProgress(JsonElement endpoint, ref PlaybackProgressState state)
    {
        if (endpoint.ValueKind != JsonValueKind.Object)
            return;

        if (endpoint.TryGetProperty("watchEndpoint", out var watchEndpoint))
            CollectPlaybackProgressSubtree(watchEndpoint, ref state, allowWatchEndpointStartTime: true);
        else
            CheckTopLevelProgressProperties(endpoint, ref state, allowWatchEndpointStartTime: true);
    }

    private static void CheckTopLevelProgressProperties(
        JsonElement element,
        ref PlaybackProgressState state,
        bool allowWatchEndpointStartTime)
    {
        if (element.TryGetProperty("percentDurationWatched", out var pdw))
            state.SetWatchedPercent(ParseFiniteNumber(pdw), 3);
        if (element.TryGetProperty("percentWatched", out var pw))
            state.SetWatchedPercent(ParseFiniteNumber(pw), 3);
        if (element.TryGetProperty("watchedPercent", out var wp))
            state.SetWatchedPercent(ParseFiniteNumber(wp), 3);
        if (element.TryGetProperty("startPercent", out var sp))
            state.SetWatchedPercent(ParseFiniteNumber(sp), 2);
        if (element.TryGetProperty("endPercent", out var ep))
            state.SetWatchedPercent(ParseFiniteNumber(ep), 1);

        if ((element.TryGetProperty("isWatched", out var iw) && iw.ValueKind == JsonValueKind.True) ||
            (element.TryGetProperty("isCompleted", out var ic) && ic.ValueKind == JsonValueKind.True))
            state.IsCompleted = true;

        if (element.TryGetProperty("watchState", out var ws) &&
            ws.ValueKind == JsonValueKind.String &&
            ws.GetString()?.Contains("COMPLETE", StringComparison.OrdinalIgnoreCase) == true)
            state.IsCompleted = true;

        if (allowWatchEndpointStartTime &&
            element.TryGetProperty("startTimeSeconds", out var startTime))
            state.SetResumePosition(ParseResumePosition("resumePlaybackPositionSeconds", startTime));

        foreach (var name in ResumePositionPropertyNames)
        {
            if (element.TryGetProperty(name, out var propVal))
                state.SetResumePosition(ParseResumePosition(name, propVal));
        }
    }

    private static void CollectPlaybackProgressSubtree(JsonElement element, ref PlaybackProgressState state,
        bool allowWatchEndpointStartTime)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
                CollectPlaybackProgressSubtree(child, ref state, allowWatchEndpointStartTime);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        foreach (var property in element.EnumerateObject())
        {
            var name = property.Name;
            var value = property.Value;
            if (value.ValueKind == JsonValueKind.String &&
                IsCompletionLabel(value.GetString()))
                state.IsCompleted = true;
            else if (name.Equals("percentDurationWatched", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("percentWatched", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("watchedPercent", StringComparison.OrdinalIgnoreCase))
                state.SetWatchedPercent(ParseFiniteNumber(value), 3);
            else if (name.Equals("startPercent", StringComparison.OrdinalIgnoreCase))
                state.SetWatchedPercent(ParseFiniteNumber(value), 2);
            else if (name.Equals("endPercent", StringComparison.OrdinalIgnoreCase))
                state.SetWatchedPercent(ParseFiniteNumber(value), 1);
            else if (name.Equals("isWatched", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("isCompleted", StringComparison.OrdinalIgnoreCase))
            {
                if (value.ValueKind is JsonValueKind.True or JsonValueKind.False && value.GetBoolean())
                    state.IsCompleted = true;
            }
            else if (name.Equals("watchState", StringComparison.OrdinalIgnoreCase) &&
                     value.ValueKind == JsonValueKind.String &&
                     value.GetString()?.Contains("COMPLETE", StringComparison.OrdinalIgnoreCase) == true)
                state.IsCompleted = true;
            else if (allowWatchEndpointStartTime && name.Equals("startTimeSeconds", StringComparison.OrdinalIgnoreCase))
                state.SetResumePosition(ParseResumePosition("resumePlaybackPositionSeconds", value));
            else if (IsResumePositionName(name))
                state.SetResumePosition(ParseResumePosition(name, value));

            var childAllowsStartTime = allowWatchEndpointStartTime &&
                                       name.Equals("watchEndpoint", StringComparison.OrdinalIgnoreCase);
            if (name.Equals("currentVideoEndpoint", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("navigationEndpoint", StringComparison.OrdinalIgnoreCase))
                childAllowsStartTime = true;
            CollectPlaybackProgressSubtree(value, ref state, childAllowsStartTime);
        }
    }

    private static readonly string[] ResumePositionPropertyNames =
    [
        "resumePlaybackPositionMs",
        "resumePlaybackPositionSeconds",
        "playbackPositionMs",
        "playbackPositionSeconds",
        "savedPlaybackPositionMs",
        "savedPlaybackPositionSeconds",
        "resumePositionMs",
        "resumePositionSeconds",
        "playbackPosition",
        "resumePosition"
    ];

    private static bool IsCompletionLabel(string? value)
    {
        return string.Equals(value?.Trim(), "WATCHED", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value?.Trim(), "COMPLETED", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsResumePositionName(string name)
    {
        return name.Equals("resumePlaybackPositionMs", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("resumePlaybackPositionSeconds", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("playbackPositionMs", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("playbackPositionSeconds", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("savedPlaybackPositionMs", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("savedPlaybackPositionSeconds", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("resumePositionMs", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("resumePositionSeconds", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("playbackPosition", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("resumePosition", StringComparison.OrdinalIgnoreCase);
    }

    private static TimeSpan? ParseResumePosition(string name, JsonElement value)
    {
        var number = ParseFiniteNumber(value);
        if (!number.HasValue || number < 0)
            return null;

        var milliseconds = name.EndsWith("Ms", StringComparison.OrdinalIgnoreCase)
            ? number.Value
            : number.Value * 1000;
        if (milliseconds > TimeSpan.MaxValue.TotalMilliseconds)
            return null;

        return TimeSpan.FromMilliseconds(milliseconds);
    }

    private static double? ParseFiniteNumber(JsonElement value)
    {
        double number;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) ||
            value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return double.IsFinite(number) ? number : null;

        return null;
    }

    private struct PlaybackProgressState
    {
        public double? WatchedPercent { get; private set; }
        public int WatchedPercentPriority { get; private set; }
        public TimeSpan? ResumePosition { get; private set; }
        public bool IsCompleted { get; set; }

        public void SetWatchedPercent(double? value, int priority)
        {
            if (!value.HasValue || value is < 0 or > 100 ||
                WatchedPercentPriority > priority)
                return;

            WatchedPercent = value;
            WatchedPercentPriority = priority;
        }

        public void SetResumePosition(TimeSpan? value)
        {
            if (value.HasValue && !ResumePosition.HasValue)
                ResumePosition = value;
        }
    }

    public static DateTimeOffset? ParseRelativeDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var trimmed = text.Trim();
        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
            return dto;

        var match = RelativeDateRegex().Match(trimmed);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var amount)) return null;
        var unit = match.Groups[2].Value.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;
        return unit switch
        {
            "second" => now.AddSeconds(-amount),
            "minute" => now.AddMinutes(-amount),
            "hour" => now.AddHours(-amount),
            "day" => now.AddDays(-amount),
            "week" => now.AddDays(-amount * 7),
            "month" => now.AddMonths(-amount),
            "year" => now.AddYears(-amount),
            _ => null
        };
    }
}