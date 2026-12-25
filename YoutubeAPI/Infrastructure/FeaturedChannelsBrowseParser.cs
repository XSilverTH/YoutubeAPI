using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Infrastructure;

internal static class FeaturedChannelsBrowseParser
{
    internal sealed record Result(IReadOnlyList<ChannelSummary> Items, IReadOnlyList<FeaturedChannelsContinuation.Cursor> Cursors);

    public static Result ParseInitial(JsonElement root)
    {
        var items = new List<ChannelSummary>();
        var cursors = new List<FeaturedChannelsContinuation.Cursor>();
        var selected = FindSelectedChannelContent(root);
        if (selected.ValueKind != JsonValueKind.Undefined)
            ParseSections(selected, items, cursors);
        return new Result(items, cursors);
    }

    public static Result ParseContinuation(JsonElement root, string[]? previewIds)
    {
        var items = new List<ChannelSummary>();
        var cursors = new List<FeaturedChannelsContinuation.Cursor>();
        if (root.TryGetProperty("onResponseReceivedActions", out var actions))
            ParseContinuationItems(actions, items, cursors);
        if (root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints))
            ParseContinuationItems(endpoints, items, cursors);
        if (root.TryGetProperty("onResponseReceivedCommands", out var commands))
            ParseContinuationItems(commands, items, cursors);
        if (root.TryGetProperty("continuationContents", out var continuationContents))
            ParseContinuationItems(continuationContents, items, cursors);
        if (root.TryGetProperty("contents", out var contents))
            ParseContinuationItems(contents, items, cursors);

        if (previewIds is { Length: > 0 })
        {
            var preview = new HashSet<string>(previewIds, StringComparer.Ordinal);
            items.RemoveAll(item => preview.Contains(item.Id.Value));
            for (var i = 0; i < cursors.Count; i++)
                if (cursors[i].PreviewIds is null)
                    cursors[i] = cursors[i] with { PreviewIds = previewIds };
        }
        return new Result(items, cursors);
    }

    private static JsonElement FindSelectedChannelContent(JsonElement root)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnBrowseResultsRenderer", out var browse) ||
            !browse.TryGetProperty("tabs", out var tabs) || tabs.ValueKind != JsonValueKind.Array)
            return default;

        foreach (var tab in tabs.EnumerateArray())
            if (tab.TryGetProperty("tabRenderer", out var renderer) &&
                renderer.TryGetProperty("selected", out var selected) && selected.ValueKind == JsonValueKind.True &&
                renderer.TryGetProperty("content", out var content))
                return content;
        return default;
    }

    private static void ParseSections(JsonElement element, List<ChannelSummary> items,
        List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray()) ParseSections(child, items, cursors);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        if (element.TryGetProperty("sectionListRenderer", out var sectionList) &&
            sectionList.TryGetProperty("contents", out var sections))
            ParseSections(sections, items, cursors);
        if (element.TryGetProperty("itemSectionRenderer", out var itemSection) &&
            itemSection.TryGetProperty("contents", out var sectionContents))
            ParseSections(sectionContents, items, cursors);
        if (element.TryGetProperty("shelfRenderer", out var shelf))
            ParseShelf(shelf, items, cursors);
        if (element.TryGetProperty("gridRenderer", out var grid) && grid.TryGetProperty("items", out var entries))
            ParseChannelList(entries, items, cursors);
    }

    private static void ParseShelf(JsonElement shelf, List<ChannelSummary> items,
        List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (!shelf.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("horizontalListRenderer", out var list) ||
            !list.TryGetProperty("items", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return;

        var firstPreview = items.Count;
        var firstCursor = cursors.Count;
        ParseChannelList(entries, items, cursors);

        // Opening the shelf panel starts at the beginning, unlike an inline continuation.
        if (items.Count > firstPreview && cursors.Count == firstCursor &&
            TryFindPanelToken(shelf, out var panelToken, out var tracking))
        {
            var previewIds = new string[items.Count - firstPreview];
            for (var i = 0; i < previewIds.Length; i++)
                previewIds[i] = items[firstPreview + i].Id.Value;
            cursors.Add(new FeaturedChannelsContinuation.Cursor(panelToken, tracking, previewIds));
        }
    }

    private static void ParseChannelList(JsonElement entries, List<ChannelSummary> items,
        List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (entries.ValueKind != JsonValueKind.Array) return;

        var first = items.Count;
        foreach (var entry in entries.EnumerateArray())
            if (TryGetChannel(entry, out var channel))
                AddChannel(channel, items);

        if (items.Count == first) return;

        foreach (var entry in entries.EnumerateArray())
            AddCursor(entry, cursors);
    }

    private static bool TryFindPanelToken(JsonElement shelf, [NotNullWhen(true)] out string? token, out string? tracking)
    {
        token = null;
        tracking = null;
        if (!shelf.TryGetProperty("endpoint", out var endpoint) ||
            !endpoint.TryGetProperty("showEngagementPanelEndpoint", out var show) ||
            !show.TryGetProperty("engagementPanel", out var panel) ||
            !panel.TryGetProperty("engagementPanelSectionListRenderer", out var panelRenderer) ||
            !panelRenderer.TryGetProperty("content", out var content)) return false;

        var current = content;
        if (current.TryGetProperty("sectionListRenderer", out var section)) current = section;
        if (!current.TryGetProperty("contents", out var sections) || sections.ValueKind != JsonValueKind.Array) return false;
        foreach (var sectionItem in sections.EnumerateArray())
            if (sectionItem.TryGetProperty("itemSectionRenderer", out var itemSection) &&
                itemSection.TryGetProperty("contents", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var item in list.EnumerateArray())
                    if (TryGetCursor(item, out var panelToken, out tracking))
                    {
                        token = panelToken;
                        return true;
                    }
        return false;
    }

    private static void ParseContinuationItems(JsonElement element, List<ChannelSummary> items,
        List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray()) ParseContinuationItems(child, items, cursors);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        if (element.TryGetProperty("appendContinuationItemsAction", out var append) &&
            append.TryGetProperty("continuationItems", out var appended))
            ParseList(appended, items, cursors);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var reload) &&
            reload.TryGetProperty("continuationItems", out var reloaded))
            ParseList(reloaded, items, cursors);
        if (element.TryGetProperty("continuationItems", out var continuationItems))
            ParseList(continuationItems, items, cursors);
        if (element.TryGetProperty("gridContinuation", out var grid) &&
            grid.TryGetProperty("items", out var gridItems))
            ParseList(gridItems, items, cursors);
        if (element.TryGetProperty("horizontalListContinuation", out var horizontal) &&
            horizontal.TryGetProperty("items", out var horizontalItems))
            ParseList(horizontalItems, items, cursors);
        if (element.TryGetProperty("sectionListRenderer", out var sectionList) &&
            sectionList.TryGetProperty("contents", out var sections))
            ParseSections(sections, items, cursors);
    }

    private static void ParseList(JsonElement list, List<ChannelSummary> items,
        List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (list.ValueKind != JsonValueKind.Array) return;
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (TryGetChannel(entry, out var channel)) AddChannel(channel, items);
            else if (entry.TryGetProperty("itemSectionRenderer", out var section) && section.TryGetProperty("contents", out var children))
                ParseList(children, items, cursors);
            else if (entry.TryGetProperty("gridRenderer", out var grid) && grid.TryGetProperty("items", out var gridItems))
                ParseList(gridItems, items, cursors);
            else if (entry.TryGetProperty("horizontalListRenderer", out var horizontal) && horizontal.TryGetProperty("items", out var horizontalItems))
                ParseList(horizontalItems, items, cursors);
            else AddCursor(entry, cursors);
        }
    }

    private static bool TryGetChannel(JsonElement entry, out JsonElement channel)
    {
        channel = default;
        return entry.ValueKind == JsonValueKind.Object &&
            (entry.TryGetProperty("gridChannelRenderer", out channel) || entry.TryGetProperty("channelRenderer", out channel)) &&
            channel.ValueKind == JsonValueKind.Object;
    }

    private static void AddChannel(JsonElement renderer, List<ChannelSummary> items)
    {
        var summary = SearchHandler.ParseChannelSummary(renderer);
        if (summary is null) return;
        if (renderer.TryGetProperty("navigationEndpoint", out var endpoint) &&
            endpoint.TryGetProperty("browseEndpoint", out var browse) &&
            browse.TryGetProperty("canonicalBaseUrl", out var canonical) && canonical.ValueKind == JsonValueKind.String &&
            canonical.GetString() is { Length: > 2 } path && path.StartsWith("/@", StringComparison.Ordinal))
        {
            var end = path.IndexOf('/', 2);
            summary = summary with { Handle = end < 0 ? path[1..] : path[1..end] };
        }
        items.Add(summary);
    }

    private static void AddCursor(JsonElement renderer, List<FeaturedChannelsContinuation.Cursor> cursors)
    {
        if (TryGetCursor(renderer, out var token, out var tracking))
            cursors.Add(new FeaturedChannelsContinuation.Cursor(token, tracking));
    }

    private static bool TryGetCursor(JsonElement renderer, [NotNullWhen(true)] out string? token, out string? tracking)
    {
        (token, tracking) = renderer.ExtractContinuation();
        return !string.IsNullOrEmpty(token);
    }
}
