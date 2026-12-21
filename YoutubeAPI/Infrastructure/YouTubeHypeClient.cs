using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

internal sealed partial class YouTubeHypeClient(InnerTubeSession session) : IHypeClient
{
    public async Task<IReadOnlyList<HypeShelf>> GetLeaderboardAsync(CancellationToken cancellationToken = default)
    {
        using var document = await BrowseAsync("FEhype_leaderboard", null, cancellationToken).ConfigureAwait(false);
        var shelves = new List<HypeShelf>();
        foreach (var item in EnumerateBrowseItems(document.RootElement, leaderboard: true))
        {
            if (!item.TryGetProperty("shelfRenderer", out var shelf))
                continue;
            var title = shelf.GetText("title");
            if (string.IsNullOrWhiteSpace(title))
                throw new YouTubeProtocolException("A Hype shelf had no title.");
            shelves.Add(new HypeShelf(title, ParsePreviewEntries(shelf), ParseChartReference(shelf)));
        }
        return shelves;
    }

    public async Task<IReadOnlyList<HypeChartEntry>> GetChartAsync(
        HypeChartReference chart, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chart);
        using var document = await BrowseAsync(chart.BrowseId, chart.Parameters, cancellationToken).ConfigureAwait(false);
        var entries = new List<HypeChartEntry>();
        foreach (var item in EnumerateBrowseItems(document.RootElement, leaderboard: false))
        {
            if (!item.TryGetProperty("lockupViewModel", out var lockup))
                continue;
            if (lockup.GetPropertyOrDefault("contentType") is not { ValueKind: JsonValueKind.String } contentType)
                throw new YouTubeProtocolException("A Hype chart lockup had no content type.");
            if (!contentType.ValueEquals("LOCKUP_CONTENT_TYPE_VIDEO"))
                continue;
            if (lockup.GetPropertyOrDefault("contentId").ValueKind != JsonValueKind.String ||
                SearchHandler.ParseLockupViewModel(lockup) is not VideoSearchResult parsed ||
                string.IsNullOrWhiteSpace(parsed.Video.Title))
                throw new YouTubeProtocolException("A Hype chart video had no usable ID or title.");
            var channelName = string.Equals(parsed.Video.Channel.Title, "Unknown", StringComparison.Ordinal)
                ? null
                : parsed.Video.Channel.Title;
            entries.Add(new HypeChartEntry(parsed.Video.Id, parsed.Video.Title,
                channelName, parsed.Video.Duration, parsed.Video.Thumbnails,
                HypeBadgeParser.ParseLockup(lockup)));
        }
        return entries;
    }

    private Task<JsonDocument> BrowseAsync(string browseId, string? parameters, CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();
        return session.PostInnerTubeAsync("browse", writer =>
        {
            writer.WriteString("browseId", browseId);
            if (parameters is not null) writer.WriteString("params", parameters);
        }, cancellationToken: cancellationToken);
    }

    private static IEnumerable<JsonElement> EnumerateBrowseItems(JsonElement root, bool leaderboard)
    {
        var sections = GetBrowseTab(root, leaderboard).GetPropertyOrDefault("content")
            .GetPropertyOrDefault("sectionListRenderer").GetPropertyOrDefault("contents");
        if (sections.ValueKind != JsonValueKind.Array)
            throw new YouTubeProtocolException("The Hype response did not contain a section list.");
        foreach (var section in sections.EnumerateArray())
        {
            var items = section.GetPropertyOrDefault("itemSectionRenderer").GetPropertyOrDefault("contents");
            if (items.ValueKind != JsonValueKind.Array)
                throw new YouTubeProtocolException("A Hype section did not contain an item list.");
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new YouTubeProtocolException("A Hype section contained a malformed item.");
                yield return item;
            }
        }
    }

    private static JsonElement GetBrowseTab(JsonElement root, bool leaderboard)
    {
        var tabs = root.GetPropertyOrDefault("contents").GetPropertyOrDefault("twoColumnBrowseResultsRenderer")
            .GetPropertyOrDefault("tabs");
        if (tabs.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tabs.EnumerateArray())
            {
                var tab = item.GetPropertyOrDefault("tabRenderer");
                if (tab.GetPropertyOrDefault("selected").ValueKind == JsonValueKind.True &&
                    (!leaderboard || tab.GetPropertyOrDefault("tabIdentifier").GetText() == "top_100_tab"))
                    return tab;
            }
        }
        throw new YouTubeProtocolException("YouTube returned an unrecognized Hype browse response.");
    }

    private static List<HypeChartEntry> ParsePreviewEntries(JsonElement shelf)
    {
        var items = shelf.GetPropertyOrDefault("content").GetPropertyOrDefault("horizontalListRenderer")
            .GetPropertyOrDefault("items");
        if (items.ValueKind != JsonValueKind.Array)
            throw new YouTubeProtocolException("A Hype shelf did not contain its preview list.");
        var entries = new List<HypeChartEntry>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                throw new YouTubeProtocolException("A Hype shelf contained a malformed preview item.");
            if (!item.TryGetProperty("gridVideoRenderer", out var grid))
                continue;
            var title = grid.GetText("title");
            if (grid.GetPropertyOrDefault("videoId") is not { ValueKind: JsonValueKind.String } idValue ||
                !VideoId.TryParse(idValue.GetString(), out var id) || string.IsNullOrWhiteSpace(title))
                throw new YouTubeProtocolException("A Hype preview video had no usable ID or title.");
            var byline = grid.GetText("shortBylineText");
            var thumbnails = grid.GetThumbnails("thumbnail");
            var duration = InnerTubeElement.ParseVideoDuration(grid);
            entries.Add(new HypeChartEntry(id, title, string.IsNullOrWhiteSpace(byline) ? null : byline,
                duration, thumbnails, HypeBadgeParser.ParsePreview(grid)));
        }
        return entries;
    }

    private static HypeChartReference? ParseChartReference(JsonElement shelf)
    {
        var buttons = shelf.GetPropertyOrDefault("menu").GetPropertyOrDefault("menuRenderer")
            .GetPropertyOrDefault("topLevelButtons");
        if (buttons.ValueKind != JsonValueKind.Array) return null;
        foreach (var button in buttons.EnumerateArray())
        {
            var endpoint = button.GetPropertyOrDefault("buttonRenderer").GetPropertyOrDefault("navigationEndpoint");
            var apiUrl = endpoint.GetPropertyOrDefault("commandMetadata").GetPropertyOrDefault("webCommandMetadata").GetText("apiUrl");
            var browse = endpoint.GetPropertyOrDefault("browseEndpoint");
            var browseId = browse.GetText("browseId");
            if (apiUrl != "/youtubei/v1/browse" || !browseId.StartsWith("VLOL", StringComparison.Ordinal)) continue;
            var parameters = browse.GetText("params");
            return new HypeChartReference(browseId, string.IsNullOrEmpty(parameters) ? null : parameters);
        }
        return null;
    }
}
