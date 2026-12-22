using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class HypeReadTransportTests
{
    [Fact]
    public async Task LeaderboardSkipsPromoAndUnselectedTabAndPreservesReferencesAndRanks()
    {
        var handler = new BrowseHandler(LoadFixture("HypeLeaderboard.json"));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var shelves = await client.Hype.GetLeaderboardAsync();

        Assert.Equal(["Top 100", "Gaming"], shelves.Select(shelf => shelf.Title));
        Assert.Equal(["vid00000001", "vid00000002"], shelves[0].PreviewEntries.Select(entry => entry.VideoId.Value));
        Assert.Equal(9, shelves[0].PreviewEntries[0].Badge?.Rank);
        Assert.Null(shelves[0].PreviewEntries[1].Badge?.Rank);
        Assert.Null(shelves[1].PreviewEntries[0].Badge);
        using var request = JsonDocument.Parse(Assert.Single(handler.Bodies));
        Assert.Equal("FEhype_leaderboard", request.RootElement.GetProperty("browseId").GetString());
        var top = shelves[0].Chart;
        var gaming = shelves[1].Chart;
        Assert.NotNull(top);
        Assert.NotNull(gaming);
        Assert.Equal("VLOL_top_chart", top.BrowseId);
        Assert.Equal("synthetic-top-params", top.Parameters);
        Assert.Equal("VLOL_gaming_chart", gaming.BrowseId);
        Assert.Null(gaming.Parameters);
    }

    [Fact]
    public async Task OpensTopAndTopicChartsWithoutCappingAtFifty()
    {
        var handler = new BrowseHandler(LoadFixture("HypeLeaderboard.json"), ChartResponse(53), ChartResponse(17));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var shelves = await client.Hype.GetLeaderboardAsync();
        var top = await client.Hype.GetChartAsync(shelves[0].Chart!);
        var topic = await client.Hype.GetChartAsync(shelves[1].Chart!);

        Assert.Equal(53, top.Count);
        Assert.Equal("Chart video 0", top[0].Title);
        Assert.Equal("Chart channel", top[0].ChannelName);
        Assert.Equal(TimeSpan.FromSeconds(190), top[0].Duration);
        Assert.Equal(9, top[0].Badge?.Rank);
        Assert.Equal("#9 hyped", top[0].Badge?.Label);
        Assert.Single(top[0].Thumbnails);
        Assert.Equal("Chart video 52", top[^1].Title);
        Assert.Equal(17, topic.Count);
        Assert.Equal("Chart video 16", topic[^1].Title);
        Assert.Equal(3, handler.Bodies.Count);
        using var topRequest = JsonDocument.Parse(handler.Bodies[1]);
        using var topicRequest = JsonDocument.Parse(handler.Bodies[2]);
        Assert.Equal("VLOL_top_chart", topRequest.RootElement.GetProperty("browseId").GetString());
        Assert.Equal("synthetic-top-params", topRequest.RootElement.GetProperty("params").GetString());
        Assert.Equal("VLOL_gaming_chart", topicRequest.RootElement.GetProperty("browseId").GetString());
        Assert.False(topicRequest.RootElement.TryGetProperty("params", out _));
    }

    [Fact]
    public async Task RecognizesEmptyLeaderboardAndRejectsMalformedResponse()
    {
        var empty = new BrowseHandler(EmptyLeaderboard());
        using (var http = new HttpClient(empty))
        using (var client = new YouTubeClient(http))
            Assert.Empty(await client.Hype.GetLeaderboardAsync());

        var malformed = new BrowseHandler("{}");
        using var malformedHttp = new HttpClient(malformed);
        using var malformedClient = new YouTubeClient(malformedHttp);
        await Assert.ThrowsAsync<YouTubeProtocolException>(() => malformedClient.Hype.GetLeaderboardAsync());
    }

    [Fact]
    public async Task ExplicitUnavailabilityIsNotAnEmptyLeaderboard()
    {
        var handler = new BrowseHandler("""{"alerts":[{"alertRenderer":{"type":"ERROR","text":{"simpleText":"Unavailable"}}}]}""");
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);
        await Assert.ThrowsAsync<ResourceUnavailableException>(() => client.Hype.GetLeaderboardAsync());
    }

    [Fact]
    public async Task VideoBadgeComesFromNextResponseWithoutAnExtraRequest()
    {
        var handler = new WatchHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(VideoId.Parse("vid00000001"));

        Assert.Equal("#9 hyped", video.HypeBadge?.Label);
        Assert.Equal(9, video.HypeBadge?.Rank);
        Assert.Equal(1, handler.NextRequests);
        Assert.Equal(1, handler.PlayerRequests);
    }

    private static string LoadFixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string EmptyLeaderboard() => """{"contents":{"twoColumnBrowseResultsRenderer":{"tabs":[{"tabRenderer":{"selected":true,"tabIdentifier":"top_100_tab","content":{"sectionListRenderer":{"contents":[]}}}}]}}}""";

    private static string ChartResponse(int count)
    {
        var response = JsonNode.Parse(LoadFixture("HypeChart.json"))!;
        var sections = response["contents"]!["twoColumnBrowseResultsRenderer"]!["tabs"]![0]!["tabRenderer"]!
            ["content"]!["sectionListRenderer"]!["contents"]!;
        var items = sections[0]!["itemSectionRenderer"]!["contents"]!.AsArray();
        var template = items[0]!;
        for (var index = 1; index < count; index++)
        {
            var item = template.DeepClone();
            var lockup = item["lockupViewModel"]!;
            lockup["contentId"] = $"vid{index:D8}";
            lockup["metadata"]!["lockupMetadataViewModel"]!["title"]!["content"] = $"Chart video {index}";
            items.Add(item);
        }
        items.Insert(0, JsonNode.Parse("""{"lockupViewModel":{"contentType":"LOCKUP_CONTENT_TYPE_PLAYLIST"}}"""));
        return response.ToJsonString();
    }

    private sealed class BrowseHandler(params string[] browseResponses) : HttpMessageHandler
    {
        private readonly Queue<string> _browseResponses = new(browseResponses);
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
                return Html("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"test-version\"</html>");
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            using var json = JsonDocument.Parse(body);
            var browseId = json.RootElement.GetProperty("browseId").GetString();
            if (browseId == "FEhype_leaderboard")
                return Json(_browseResponses.Dequeue());
            if (browseId is "VLOL_top_chart" or "VLOL_gaming_chart")
                return Json(_browseResponses.Dequeue());
            throw new InvalidOperationException($"Unexpected browse ID '{browseId}'.");
        }
    }

    private sealed class WatchHandler : HttpMessageHandler
    {
        public int NextRequests { get; private set; }
        public int PlayerRequests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
                return Html("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"test-version\"</html>");
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/youtubei/v1/next")
            {
                NextRequests++;
                return Json(LoadFixture("HypeWatchNext.json"));
            }
            if (path == "/youtubei/v1/player")
            {
                PlayerRequests++;
                return Json(LoadFixture("HypeWatchPlayer.json"));
            }
            throw new InvalidOperationException($"Unexpected request path '{path}'.");
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private static HttpResponseMessage Html(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/html") };
}
