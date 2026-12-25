using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.ValueTypes;
using Cursor = YoutubeAPI.Models.Continuations.FeaturedChannelsContinuation.Cursor;

namespace YoutubeAPI.Infrastructure;

internal sealed class FeaturedChannelsBrowseParser
{
    internal const string ChannelHomeParams = "EghmZWF0dXJlZPIGBAoCMgA=";

    internal sealed record Result(IReadOnlyList<ChannelSummary> Items, IReadOnlyList<Cursor> Cursors);

    private readonly List<ChannelSummary> _items = [];
    private readonly List<Cursor> _cursors = [];

    public static Result ParseInitial(JsonElement root, ChannelId owner)
    {
        var parser = new FeaturedChannelsBrowseParser();
        var (content, legacy) = FindSelectedHomeContent(root, owner);
        parser.ParseSections(content, legacy);
        if (parser._items.Count > 1)
        {
            var seen = new HashSet<ChannelId>();
            parser._items.RemoveAll(item => !seen.Add(item.Id));
        }
        return new Result(parser._items, parser._cursors);
    }

    public static Result ParseContinuation(JsonElement root, Cursor cursor)
    {
        var parser = new FeaturedChannelsBrowseParser();
        var target = cursor.PanelTargetId;
        var found = parser.ParseContinuationItems(root.GetPropertyOrDefault("onResponseReceivedActions"), target);
        found |= parser.ParseContinuationItems(root.GetPropertyOrDefault("onResponseReceivedEndpoints"), target);
        found |= parser.ParseContinuationItems(root.GetPropertyOrDefault("onResponseReceivedCommands"), target);
        if (target is null)
        {
            parser.ParseContinuationItems(root.GetPropertyOrDefault("continuationContents"), null);
            parser.ParseContinuationItems(root.GetPropertyOrDefault("contents"), null);
        }
        else if (!found)
        {
            throw new YouTubeProtocolException("YouTube did not return the featured channel shelf.");
        }

        if (cursor.PreviewIds is { Length: > 0 } previewIds)
        {
            parser._items.RemoveAll(item => Array.IndexOf(previewIds, item.Id.Value) >= 0);
            for (var i = 0; i < parser._cursors.Count; i++)
                if (parser._cursors[i].PreviewIds is null)
                    parser._cursors[i] = parser._cursors[i] with { PreviewIds = previewIds };
        }
        return new Result(parser._items, parser._cursors);
    }

    private static (JsonElement Content, bool Legacy) FindSelectedHomeContent(JsonElement root, ChannelId owner)
    {
        var metadata = root.GetPropertyOrDefault("metadata").GetPropertyOrDefault("channelMetadataRenderer");
        var contents = root.GetPropertyOrDefault("contents");
        var tabs = contents.GetPropertyOrDefault("twoColumnBrowseResultsRenderer").GetPropertyOrDefault("tabs");
        if (tabs.ValueKind == JsonValueKind.Undefined)
            tabs = contents.GetPropertyOrDefault("singleColumnBrowseResultsRenderer").GetPropertyOrDefault("tabs");
        if ((metadata.ValueKind != JsonValueKind.Undefined && metadata.GetText("externalId") != owner.Value) ||
            tabs.ValueKind != JsonValueKind.Array || tabs.GetArrayLength() == 0)
            throw new YouTubeProtocolException("YouTube did not return the requested channel page.");

        JsonElement selectedLegacyContent = default;
        foreach (var entry in tabs.EnumerateArray())
        {
            var tab = entry.GetPropertyOrDefault("tabRenderer");
            var endpoint = tab.GetPropertyOrDefault("endpoint");
            var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
            var id = browse.GetText("browseId");
            var path = endpoint.GetPropertyOrDefault("commandMetadata").GetPropertyOrDefault("webCommandMetadata").GetText("url");
            var parameters = browse.GetText("params");
            var selected = tab.GetPropertyOrDefault("selected").ValueKind == JsonValueKind.True;
            if (id == owner.Value && (path.EndsWith("/featured", StringComparison.Ordinal) ||
                Uri.UnescapeDataString(parameters) == ChannelHomeParams))
            {
                if (!selected)
                    throw new YouTubeProtocolException("YouTube did not select the channel Home tab.");
                return (tab.GetPropertyOrDefault("content"), false);
            }
            if (selected && path.Length == 0 && parameters.Length == 0 && (id.Length == 0 || id == owner.Value))
                selectedLegacyContent = tab.GetPropertyOrDefault("content");
        }
        return (selectedLegacyContent, true);
    }

    private void ParseSections(JsonElement element, bool legacy)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray()) ParseSections(child, legacy);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        var entry = UnwrapRichItem(element);
        ParseSections(entry.GetPropertyOrDefault("sectionListRenderer").GetPropertyOrDefault("contents"), legacy);
        ParseSections(entry.GetPropertyOrDefault("itemSectionRenderer").GetPropertyOrDefault("contents"), legacy);
        ParseSections(entry.GetPropertyOrDefault("richGridRenderer").GetPropertyOrDefault("contents"), legacy);
        if (legacy)
            ParseChannelList(entry.GetPropertyOrDefault("gridRenderer").GetPropertyOrDefault("items"));

        var shelf = entry.GetPropertyOrDefault("shelfRenderer");
        if (shelf.ValueKind == JsonValueKind.Object)
        {
            var content = shelf.GetPropertyOrDefault("content");
            var list = content.GetPropertyOrDefault("horizontalListRenderer");
            if (list.ValueKind == JsonValueKind.Undefined) list = content.GetPropertyOrDefault("verticalListRenderer");
            if (list.ValueKind == JsonValueKind.Undefined) list = content.GetPropertyOrDefault("expandedShelfContentsRenderer");
            ParseShelf(shelf, list.GetPropertyOrDefault("items"), legacy);
            return;
        }

        shelf = entry.GetPropertyOrDefault("richShelfRenderer");
        if (shelf.ValueKind == JsonValueKind.Undefined) shelf = entry.GetPropertyOrDefault("gridShelfViewModel");
        if (shelf.ValueKind == JsonValueKind.Object)
            ParseShelf(shelf, shelf.GetPropertyOrDefault("contents"), legacy);
    }

    private void ParseShelf(JsonElement shelf, JsonElement entries, bool legacy)
    {
        if (entries.ValueKind != JsonValueKind.Array) return;

        var endpoint = shelf.GetPropertyOrDefault("endpoint");
        if (endpoint.ValueKind == JsonValueKind.Undefined)
            endpoint = GetTapCommand(shelf.GetPropertyOrDefault("header").GetPropertyOrDefault("shelfHeaderViewModel"));
        var panel = ReadPanelCursor(endpoint);
        if (panel is null && (!legacy || endpoint.ValueKind != JsonValueKind.Undefined)) return;

        var firstPreview = _items.Count;
        var firstCursor = _cursors.Count;
        ParseChannelList(entries);
        if (_items.Count == firstPreview) return;

        // A shelf without a browse panel must have an inline continuation to identify a legacy channel shelf.
        if (panel is null && _cursors.Count == firstCursor)
        {
            _items.RemoveRange(firstPreview, _items.Count - firstPreview);
            return;
        }
        // The menu opens the full shelf from the beginning, so omit the already returned preview cards.
        var expanded = ReadExpandedPanelCursor(shelf);
        if (expanded is null && _cursors.Count == firstCursor && panel is { PanelTargetId: null }) expanded = panel;
        if (expanded is null) return;
        _cursors.RemoveRange(firstCursor, _cursors.Count - firstCursor);

        var previewIds = new string[_items.Count - firstPreview];
        for (var i = 0; i < previewIds.Length; i++)
            previewIds[i] = _items[firstPreview + i].Id.Value;
        _cursors.Add(expanded with { PreviewIds = previewIds });
    }

    private void ParseChannelList(JsonElement entries)
    {
        if (entries.ValueKind != JsonValueKind.Array) return;

        var first = _items.Count;
        foreach (var item in entries.EnumerateArray())
            if (ParseChannel(UnwrapRichItem(item)) is { } channel)
                _items.Add(channel);

        if (_items.Count == first) return;

        foreach (var item in entries.EnumerateArray())
            AddCursor(UnwrapRichItem(item));
    }

    private static Cursor? ReadExpandedPanelCursor(JsonElement shelf)
    {
        var buttons = shelf.GetPropertyOrDefault("menu").GetPropertyOrDefault("menuRenderer").GetPropertyOrDefault("topLevelButtons");
        if (buttons.ValueKind == JsonValueKind.Array)
            foreach (var button in buttons.EnumerateArray())
                if (ReadPanelCursor(button.GetPropertyOrDefault("buttonRenderer").GetPropertyOrDefault("navigationEndpoint")) is { } cursor)
                    return cursor;
        return null;
    }

    private static Cursor? ReadPanelCursor(JsonElement endpoint)
    {
        var panel = endpoint.GetPropertyOrDefault("showEngagementPanelEndpoint");
        var identifier = panel.GetPropertyOrDefault("identifier");
        var legacy = identifier.ValueKind == JsonValueKind.Undefined;
        if (!legacy && identifier.GetText("surface") != "ENGAGEMENT_PANEL_SURFACE_BROWSE") return null;

        var content = panel.GetPropertyOrDefault("engagementPanel")
            .GetPropertyOrDefault("engagementPanelSectionListRenderer").GetPropertyOrDefault("content");
        var sectionList = content.GetPropertyOrDefault("sectionListRenderer");
        if (sectionList.ValueKind == JsonValueKind.Undefined) sectionList = content;
        var sections = sectionList.GetPropertyOrDefault("contents");
        if (sections.ValueKind != JsonValueKind.Array) return null;

        foreach (var section in sections.EnumerateArray())
        {
            var itemSection = section.GetPropertyOrDefault("itemSectionRenderer");
            var target = itemSection.GetText("targetId");
            var items = itemSection.GetPropertyOrDefault("contents");
            if ((!legacy && target.Length == 0) || items.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in items.EnumerateArray())
            {
                var request = item.GetPropertyOrDefault("continuationItemRenderer").GetPropertyOrDefault("continuationEndpoint")
                    .GetPropertyOrDefault("continuationCommand").GetText("request");
                if (request != "CONTINUATION_REQUEST_TYPE_BROWSE" && (!legacy || request.Length != 0)) continue;
                var (token, tracking) = item.ExtractContinuation();
                if (!string.IsNullOrEmpty(token))
                    return new Cursor(token, tracking, PanelTargetId: target.Length == 0 ? null : target);
            }
        }
        return null;
    }

    private bool ParseContinuationItems(JsonElement element, string? target)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            var found = false;
            foreach (var child in element.EnumerateArray()) found |= ParseContinuationItems(child, target);
            return found;
        }
        if (element.ValueKind != JsonValueKind.Object) return false;

        var matched = ParseAction(element.GetPropertyOrDefault("appendContinuationItemsAction"), target);
        matched |= ParseAction(element.GetPropertyOrDefault("reloadContinuationItemsCommand"), target);
        if (target is not null) return matched;

        ParseList(element.GetPropertyOrDefault("continuationItems"));
        ParseList(element.GetPropertyOrDefault("gridContinuation").GetPropertyOrDefault("items"));
        ParseList(element.GetPropertyOrDefault("horizontalListContinuation").GetPropertyOrDefault("items"));
        ParseSections(element.GetPropertyOrDefault("sectionListRenderer"), legacy: true);
        return matched;
    }

    private bool ParseAction(JsonElement action, string? target)
    {
        if (target is not null && action.GetText("targetId") != target) return false;
        var entries = action.GetPropertyOrDefault("continuationItems");
        if (entries.ValueKind != JsonValueKind.Array) return false;
        ParseList(entries);
        return true;
    }

    private void ParseList(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) return;
        foreach (var item in list.EnumerateArray())
        {
            var entry = UnwrapRichItem(item);
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (ParseChannel(entry) is { } channel) _items.Add(channel);
            else if (entry.TryGetProperty("itemSectionRenderer", out var section)) ParseList(section.GetPropertyOrDefault("contents"));
            else if (entry.TryGetProperty("gridRenderer", out var grid)) ParseList(grid.GetPropertyOrDefault("items"));
            else if (entry.TryGetProperty("horizontalListRenderer", out var horizontal)) ParseList(horizontal.GetPropertyOrDefault("items"));
            else AddCursor(entry);
        }
    }

    private static ChannelSummary? ParseChannel(JsonElement entry)
    {
        var renderer = entry.GetPropertyOrDefault("gridChannelRenderer");
        if (renderer.ValueKind == JsonValueKind.Undefined) renderer = entry.GetPropertyOrDefault("compactChannelRenderer");
        if (renderer.ValueKind == JsonValueKind.Undefined) renderer = entry.GetPropertyOrDefault("channelRenderer");
        var lockup = renderer.ValueKind == JsonValueKind.Undefined;
        if (lockup)
        {
            renderer = entry.GetPropertyOrDefault("lockupViewModel");
            if (renderer.GetText("contentType") != "LOCKUP_CONTENT_TYPE_CHANNEL") return null;
        }

        var endpoint = lockup ? GetTapCommand(renderer) : renderer.GetPropertyOrDefault("navigationEndpoint");
        var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
        var browseId = browse.GetText("browseId");
        if (!ChannelId.TryParse(renderer.GetText(lockup ? "contentId" : "channelId"), out var id) ||
            ((lockup || browseId.Length != 0) && browseId != id.Value))
            return null;

        var title = lockup ? renderer.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel").GetText("title")
            : renderer.GetText("title");
        if (string.IsNullOrWhiteSpace(title)) return null;

        string? handle = null;
        var path = browse.GetText("canonicalBaseUrl");
        if (path.Length > 2 && path.StartsWith("/@", StringComparison.Ordinal))
        {
            var end = path.IndexOf('/', 2);
            handle = Uri.UnescapeDataString(end < 0 ? path[1..] : path[1..end]);
        }
        var countText = renderer.GetText("subscriberCountText");
        var countIsHandle = countText.StartsWith('@');
        var count = countIsHandle ? null : InnerTubeElement.ParseCount(countText);
        if (countIsHandle) handle ??= countText;

        return new ChannelSummary(id, title, handle, new Uri($"https://www.youtube.com/channel/{id}"),
            renderer.GetThumbnails(lockup ? "contentImage" : "thumbnail"), renderer.IsVerified(), count);
    }

    private void AddCursor(JsonElement renderer)
    {
        var (token, tracking) = renderer.ExtractContinuation();
        if (!string.IsNullOrEmpty(token)) _cursors.Add(new Cursor(token, tracking));
    }

    private static JsonElement UnwrapRichItem(JsonElement item) =>
        item.GetPropertyOrDefault("richItemRenderer").GetPropertyOrDefault("content") is
            { ValueKind: JsonValueKind.Object } content ? content : item;

    private static JsonElement GetTapCommand(JsonElement viewModel) => viewModel.GetPropertyOrDefault("rendererContext")
        .GetPropertyOrDefault("commandContext").GetPropertyOrDefault("onTap").GetPropertyOrDefault("innertubeCommand");
}
