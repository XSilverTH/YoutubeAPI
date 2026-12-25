using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Tests;

public sealed class FeaturedChannelsClientTests
{
    private const string ChannelId = "UC1234567890123456789012";

    [Fact]
    public async Task GetFeaturedChannelsPageAsyncReturnsEmptyForMissingOrIrrelevantHomeShelves()
    {
        const string home = """
        {
          "contents": { "twoColumnBrowseResultsRenderer": { "tabs": [
            { "tabRenderer": { "title": "Home", "selected": true, "content": { "sectionListRenderer": { "contents": [
              { "itemSectionRenderer": { "contents": [
                { "shelfRenderer": { "content": { "horizontalListRenderer": { "items": [
                  { "gridVideoRenderer": { "videoId": "dQw4w9WgXcQ" } },
                  { "continuationItemRenderer": { "continuationEndpoint": { "continuationCommand": { "token": "VIDEOS_ONLY" } } } }
                ] } } } }
              ] } }
            ] } } } },
            { "tabRenderer": { "title": "Videos", "content": { "sectionListRenderer": { "contents": [
              { "gridRenderer": { "items": [
                { "gridChannelRenderer": { "channelId": "UC0000000000000000000001", "title": { "simpleText": "Wrong tab" } } }
              ] } }
            ] } } } }
          ] } }
        }
        """;

        var handler = new RecordingHandler(Response.Bootstrap, Response.Json(home));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var page = await client.Channels.GetFeaturedChannelsPageAsync(ChannelId);

        Assert.Empty(page.Items);
        Assert.Null(page.Next);
    }

    [Fact]
    public async Task GetFeaturedChannelsPageAsyncParsesGridPreviewsAndResumesIndependentShelvesWithoutRepeatingPreviews()
    {
        const string home = """
        {
          "contents": { "twoColumnBrowseResultsRenderer": { "tabs": [
            { "tabRenderer": { "title": "Home", "selected": true, "content": { "sectionListRenderer": { "contents": [
              { "itemSectionRenderer": { "contents": [ { "shelfRenderer": {
                "title": { "runs": [ { "text": "Creators", "navigationEndpoint": { "browseEndpoint": { "browseId": "UCshelf1" } } } ] },
                "content": { "horizontalListRenderer": { "items": [
                  { "gridChannelRenderer": { "channelId": "UCchannel000000000000001", "title": { "simpleText": "Alpha" }, "navigationEndpoint": { "browseEndpoint": { "canonicalBaseUrl": "/@alpha" } }, "subscriberCountText": { "simpleText": "1.2M subscribers" }, "thumbnail": { "thumbnails": [ { "url": "https://img/alpha.jpg", "width": 88, "height": 88 } ] } } },
                  { "gridChannelRenderer": { "channelId": "UCchannel000000000000002", "title": { "simpleText": "Beta" } } }
                ] } },
                "endpoint": { "showEngagementPanelEndpoint": { "engagementPanel": { "engagementPanelSectionListRenderer": {
                  "content": { "sectionListRenderer": { "contents": [
                    { "itemSectionRenderer": { "contents": [
                      { "continuationItemRenderer": { "trackingParams": "TRACK_ONE", "continuationEndpoint": { "continuationCommand": { "token": "SHELF_ONE" } } } }
                    ] } }
                  ] } }
                } } } }
              } } ] } },
              { "itemSectionRenderer": { "contents": [ { "shelfRenderer": {
                "title": { "simpleText": "More creators" }, "content": { "horizontalListRenderer": { "items": [
                  { "gridChannelRenderer": { "channelId": "UCchannel000000000000003", "title": { "simpleText": "Gamma" } } }
                ] } },
                "endpoint": { "showEngagementPanelEndpoint": { "engagementPanel": { "engagementPanelSectionListRenderer": {
                  "content": { "sectionListRenderer": { "contents": [
                    { "itemSectionRenderer": { "contents": [
                      { "continuationItemRenderer": { "trackingParams": "TRACK_TWO", "continuationEndpoint": { "continuationCommand": { "token": "SHELF_TWO" } } } }
                    ] } }
                  ] } }
                } } } }
              } } ] } }
            ] } } } }
          ] } }
        }
        """;
        const string first = """
        { "onResponseReceivedEndpoints": [ { "appendContinuationItemsAction": { "continuationItems": [
          { "gridChannelRenderer": { "channelId": "UCchannel000000000000001", "title": { "simpleText": "Alpha" } } },
          { "gridChannelRenderer": { "channelId": "UCchannel000000000000004", "title": { "simpleText": "Delta" } } },
          { "continuationItemRenderer": { "continuationEndpoint": { "continuationCommand": { "token": "SHELF_ONE_NEXT" } } } }
        ] } } ] }
        """;
        const string second = """
        { "onResponseReceivedEndpoints": [ { "appendContinuationItemsAction": { "continuationItems": [
          { "gridChannelRenderer": { "channelId": "UCchannel000000000000005", "title": { "simpleText": "Epsilon" } } }
        ] } } ] }
        """;
        const string third = """
        { "onResponseReceivedEndpoints": [ { "appendContinuationItemsAction": { "continuationItems": [
          { "gridChannelRenderer": { "channelId": "UCchannel000000000000003", "title": { "simpleText": "Gamma" } } },
          { "gridChannelRenderer": { "channelId": "UCchannel000000000000006", "title": { "simpleText": "Zeta" } } }
        ] } } ] }
        """;
        var handler = new RecordingHandler(Response.Bootstrap, Response.Json(home), Response.Json(first), Response.Json(second), Response.Json(third));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var page = await client.Channels.GetFeaturedChannelsPageAsync(ChannelId);
        Assert.Collection(page.Items,
            channel => Assert.Equal("Alpha", channel.Title),
            channel => Assert.Equal("Beta", channel.Title),
            channel => Assert.Equal("Gamma", channel.Title));
        var alpha = page.Items[0];
        Assert.Equal("UCchannel000000000000001", alpha.Id.Value);
        Assert.Equal("@alpha", alpha.Handle);
        Assert.Equal(1_200_000, alpha.SubscriberCount);
        Assert.Equal(new Uri("https://img/alpha.jpg"), Assert.Single(alpha.Thumbnails).Url);
        Assert.NotNull(page.Next);

        var exported = page.Next.Export();
        var restored = FeaturedChannelsContinuation.Import(exported);
        Assert.Throws<FormatException>(() => ChannelPlaylistsContinuation.Import(exported));
        var next = await client.Channels.GetFeaturedChannelsPageAsync(restored);
        Assert.Equal("Delta", Assert.Single(next.Items).Title);
        var later = await client.Channels.GetFeaturedChannelsPageAsync(Assert.IsType<FeaturedChannelsContinuation>(next.Next));
        Assert.Equal("Epsilon", Assert.Single(later.Items).Title);
        var lastCursor = Assert.IsType<FeaturedChannelsContinuation>(later.Next);
        Assert.Equal("TRACK_TWO", lastCursor.TrackingParams);
        var last = await client.Channels.GetFeaturedChannelsPageAsync(lastCursor);
        Assert.Equal("Zeta", Assert.Single(last.Items).Title);
        Assert.Null(last.Next);

        using var firstBody = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("SHELF_ONE", firstBody.RootElement.GetProperty("continuation").GetString());
        using var nextBody = JsonDocument.Parse(handler.Requests[3].Body);
        Assert.Equal("SHELF_ONE_NEXT", nextBody.RootElement.GetProperty("continuation").GetString());
        using var secondBody = JsonDocument.Parse(handler.Requests[4].Body);
        Assert.Equal("SHELF_TWO", secondBody.RootElement.GetProperty("continuation").GetString());
    }

    [Fact]
    public async Task GetFeaturedChannelsAsyncStreamsPagesToEndAndResolvesHandles()
    {
        const string home = """
        { "contents": { "twoColumnBrowseResultsRenderer": { "tabs": [
          { "tabRenderer": { "title": "Home", "selected": true, "content": { "sectionListRenderer": { "contents": [
            { "itemSectionRenderer": { "contents": [
              { "shelfRenderer": { "content": { "horizontalListRenderer": { "items": [
                { "gridChannelRenderer": { "channelId": "UCchannel000000000000001", "title": { "simpleText": "Alpha" } } },
                { "continuationItemRenderer": { "continuationEndpoint": { "continuationCommand": { "token": "MORE" } } } }
              ] } } } }
            ] } }
          ] } } } }
        ] } } }
        """;
        const string continuation = """
        { "onResponseReceivedEndpoints": [ { "appendContinuationItemsAction": { "continuationItems": [ { "gridChannelRenderer": { "channelId": "UCchannel000000000000002", "title": { "simpleText": "Beta" } } } ] } } ] }
        """;
        var handler = new RecordingHandler(Response.Json(
            $"""<link rel="canonical" href="https://www.youtube.com/channel/{ChannelId}">""", "text/html"),
            Response.Bootstrap, Response.Json(home), Response.Json(continuation));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var channels = new List<YoutubeAPI.Models.Channels.ChannelSummary>();
        await foreach (var channel in client.Channels.GetFeaturedChannelsAsync("@creator"))
            channels.Add(channel);

        Assert.Collection(channels,
            channel => Assert.Equal("Alpha", channel.Title),
            channel => Assert.Equal("Beta", channel.Title));
        Assert.EndsWith("/@creator", Uri.UnescapeDataString(handler.Requests[0].Uri.AbsolutePath), StringComparison.Ordinal);
        using var browseBody = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal(ChannelId, browseBody.RootElement.GetProperty("browseId").GetString());
        Assert.Equal("EghmZWF0dXJlZPIGBAoCMgA=", browseBody.RootElement.GetProperty("params").GetString());
    }

    private sealed class RecordingHandler(params Response[] responses) : HttpMessageHandler
    {
        private readonly Queue<Response> _responses = new(responses);
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest(request.RequestUri!, body));
            return _responses.Dequeue().Message;
        }
    }

    private sealed record RecordedRequest(Uri Uri, string Body);

    private sealed record Response(HttpResponseMessage Message)
    {
        public static Response Bootstrap => Json("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>", "text/html");
        public static Response Json(string body, string contentType = "application/json") => new(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) });
    }
}
