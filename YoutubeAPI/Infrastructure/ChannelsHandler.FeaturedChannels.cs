using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class ChannelsHandler
{
    private const string ChannelHomeParams = "EghmZWF0dXJlZPIGBAoCMgA=";

    internal static IReadOnlyList<FeaturedChannelShelf> ParseFeaturedChannelShelves(JsonElement root, ChannelId owner)
    {
        var metadata = root.GetPropertyOrDefault("metadata").GetPropertyOrDefault("channelMetadataRenderer");
        var contents = root.GetPropertyOrDefault("contents");
        var tabs = contents.GetPropertyOrDefault("twoColumnBrowseResultsRenderer").GetPropertyOrDefault("tabs");
        if (tabs.ValueKind == JsonValueKind.Undefined)
            tabs = contents.GetPropertyOrDefault("singleColumnBrowseResultsRenderer").GetPropertyOrDefault("tabs");

        if (metadata.GetText("externalId") != owner.Value || tabs.ValueKind != JsonValueKind.Array)
            throw new YouTubeProtocolException("YouTube did not return the requested channel page.");

        foreach (var entry in tabs.EnumerateArray())
        {
            var tab = entry.GetPropertyOrDefault("tabRenderer");
            var endpoint = tab.GetPropertyOrDefault("endpoint");
            var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
            var path = endpoint.GetPropertyOrDefault("commandMetadata").GetPropertyOrDefault("webCommandMetadata")
                .GetText("url");
            if (browse.GetText("browseId") != owner.Value ||
                (!path.EndsWith("/featured", StringComparison.Ordinal) &&
                 Uri.UnescapeDataString(browse.GetText("params")) != ChannelHomeParams))
                continue;

            if (tab.GetPropertyOrDefault("selected").ValueKind != JsonValueKind.True)
                throw new YouTubeProtocolException("YouTube did not select the channel Home tab.");

            var shelves = new List<FeaturedChannelShelf>();
            var content = tab.GetPropertyOrDefault("content");
            CollectFeaturedShelfEntries(content.GetPropertyOrDefault("sectionListRenderer")
                .GetPropertyOrDefault("contents"), shelves);
            CollectFeaturedShelfEntries(content.GetPropertyOrDefault("richGridRenderer")
                .GetPropertyOrDefault("contents"), shelves);
            return shelves;
        }

        return [];
    }

    private static void CollectFeaturedShelfEntries(JsonElement entries, List<FeaturedChannelShelf> shelves)
    {
        if (entries.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in entries.EnumerateArray())
        {
            var entry = UnwrapRichItem(item);
            var section = entry.GetPropertyOrDefault("itemSectionRenderer");
            if (section.ValueKind == JsonValueKind.Object)
            {
                CollectFeaturedShelfEntries(section.GetPropertyOrDefault("contents"), shelves);
                continue;
            }

            var shelf = entry.GetPropertyOrDefault("shelfRenderer");
            var items = shelf.GetPropertyOrDefault("content");
            if (shelf.ValueKind == JsonValueKind.Object)
            {
                var list = items.GetPropertyOrDefault("horizontalListRenderer");
                if (list.ValueKind == JsonValueKind.Undefined)
                    list = items.GetPropertyOrDefault("verticalListRenderer");
                if (list.ValueKind == JsonValueKind.Undefined)
                    list = items.GetPropertyOrDefault("expandedShelfContentsRenderer");
                items = list.GetPropertyOrDefault("items");
            }
            else
            {
                shelf = entry.GetPropertyOrDefault("richShelfRenderer");
                if (shelf.ValueKind == JsonValueKind.Undefined)
                    shelf = entry.GetPropertyOrDefault("gridShelfViewModel");
                items = shelf.GetPropertyOrDefault("contents");
            }

            // A channel card alone is not a featured channel. The creator's Home shelf must open a browse panel.
            var endpoint = shelf.GetPropertyOrDefault("endpoint");
            if (endpoint.ValueKind == JsonValueKind.Undefined)
                endpoint = GetTapCommand(shelf.GetPropertyOrDefault("header").GetPropertyOrDefault("shelfHeaderViewModel"));
            if (ReadFeaturedPanel(endpoint) is null)
                continue;

            var channels = ParseFeaturedChannelItems(items);
            if (channels.Count == 0)
                continue;

            var buttons = shelf.GetPropertyOrDefault("menu").GetPropertyOrDefault("menuRenderer")
                .GetPropertyOrDefault("topLevelButtons");
            shelves.Add(new FeaturedChannelShelf(channels, ReadExpandedShelfPanel(buttons)));
        }
    }

    private static FeaturedChannelPanel? ReadExpandedShelfPanel(JsonElement buttons)
    {
        if (buttons.ValueKind == JsonValueKind.Array)
            foreach (var button in buttons.EnumerateArray())
                if (ReadFeaturedPanel(button.GetPropertyOrDefault("buttonRenderer").GetPropertyOrDefault("navigationEndpoint"))
                    is { } panel)
                    return panel;

        return null;
    }

    private static FeaturedChannelPanel? ReadFeaturedPanel(JsonElement endpoint)
    {
        var panel = endpoint.GetPropertyOrDefault("showEngagementPanelEndpoint");
        if (panel.GetPropertyOrDefault("identifier").GetText("surface") != "ENGAGEMENT_PANEL_SURFACE_BROWSE")
            return null;

        var sections = panel.GetPropertyOrDefault("engagementPanel")
            .GetPropertyOrDefault("engagementPanelSectionListRenderer").GetPropertyOrDefault("content")
            .GetPropertyOrDefault("sectionListRenderer").GetPropertyOrDefault("contents");
        if (sections.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var section in sections.EnumerateArray())
        {
            var itemSection = section.GetPropertyOrDefault("itemSectionRenderer");
            var targetId = itemSection.GetText("targetId");
            var items = itemSection.GetPropertyOrDefault("contents");
            if (string.IsNullOrEmpty(targetId) || items.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in items.EnumerateArray())
            {
                var continuation = item.GetPropertyOrDefault("continuationItemRenderer")
                    .GetPropertyOrDefault("continuationEndpoint").GetPropertyOrDefault("continuationCommand");
                var token = continuation.GetText("token");
                if (continuation.GetText("request") == "CONTINUATION_REQUEST_TYPE_BROWSE" && !string.IsNullOrEmpty(token))
                    return new FeaturedChannelPanel(targetId, token);
            }
        }

        return null;
    }

    internal static IReadOnlyList<FeaturedChannel> ParseFeaturedChannelPanel(JsonElement root, string targetId)
    {
        var actions = root.GetPropertyOrDefault("onResponseReceivedEndpoints");
        if (actions.ValueKind != JsonValueKind.Array)
            actions = root.GetPropertyOrDefault("onResponseReceivedActions");
        if (actions.ValueKind == JsonValueKind.Array)
            foreach (var entry in actions.EnumerateArray())
            {
                var action = entry.GetPropertyOrDefault("appendContinuationItemsAction");
                if (action.GetText("targetId") != targetId)
                    continue;

                var containers = action.GetPropertyOrDefault("continuationItems");
                if (containers.ValueKind != JsonValueKind.Array)
                    break;

                foreach (var container in containers.EnumerateArray())
                {
                    var items = container.GetPropertyOrDefault("gridRenderer").GetPropertyOrDefault("items");
                    if (items.ValueKind == JsonValueKind.Array)
                        return ParseFeaturedChannelItems(items);
                }
            }

        throw new YouTubeProtocolException("YouTube did not return the featured channel shelf.");
    }

    private static List<FeaturedChannel> ParseFeaturedChannelItems(JsonElement items)
    {
        if (items.ValueKind != JsonValueKind.Array)
            return [];

        var channels = new List<FeaturedChannel>();
        foreach (var item in items.EnumerateArray())
        {
            var entry = UnwrapRichItem(item);
            var renderer = entry.GetPropertyOrDefault("gridChannelRenderer");
            if (renderer.ValueKind == JsonValueKind.Undefined)
                renderer = entry.GetPropertyOrDefault("compactChannelRenderer");
            if (renderer.ValueKind == JsonValueKind.Undefined)
                renderer = entry.GetPropertyOrDefault("channelRenderer");

            var lockup = renderer.ValueKind == JsonValueKind.Undefined;
            if (lockup)
            {
                renderer = entry.GetPropertyOrDefault("lockupViewModel");
                if (renderer.GetText("contentType") != "LOCKUP_CONTENT_TYPE_CHANNEL")
                    continue;
            }

            var endpoint = lockup ? GetTapCommand(renderer) : renderer.GetPropertyOrDefault("navigationEndpoint");
            var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
            var id = renderer.GetText(lockup ? "contentId" : "channelId");
            if (!ChannelId.TryParse(id, out var channelId) || browse.GetText("browseId") != channelId.Value)
                continue;

            var title = lockup
                ? renderer.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel").GetText("title")
                : renderer.GetText("title");
            if (string.IsNullOrWhiteSpace(title))
                continue;

            var handlePath = browse.GetText("canonicalBaseUrl");
            var countText = renderer.GetText("subscriberCountText");
            var handle = handlePath.StartsWith("/@", StringComparison.Ordinal)
                ? Uri.UnescapeDataString(handlePath[1..].TrimEnd('/'))
                : null;
            if (countText.StartsWith('@'))
            {
                handle ??= countText;
                countText = string.Empty;
            }

            channels.Add(new FeaturedChannel(channelId, title, new Uri($"https://www.youtube.com/channel/{channelId}"),
                handle, renderer.GetThumbnails(lockup ? "contentImage" : "thumbnail"),
                string.IsNullOrWhiteSpace(countText) ? null : countText));
        }

        return channels;
    }

    private static JsonElement UnwrapRichItem(JsonElement item) =>
        item.GetPropertyOrDefault("richItemRenderer").GetPropertyOrDefault("content") is
            { ValueKind: JsonValueKind.Object } content ? content : item;

    private static JsonElement GetTapCommand(JsonElement viewModel) => viewModel.GetPropertyOrDefault("rendererContext")
        .GetPropertyOrDefault("commandContext").GetPropertyOrDefault("onTap").GetPropertyOrDefault("innertubeCommand");

    internal sealed record FeaturedChannelShelf(IReadOnlyList<FeaturedChannel> Items, FeaturedChannelPanel? Expanded);
    internal sealed record FeaturedChannelPanel(string TargetId, string Token);
}
