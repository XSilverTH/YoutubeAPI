using System.Net;
using System.Text;
using System.Text.Json;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class ResourceClientTests
{
    [Fact]
    public async Task SearchResultsUseSuppliedQueryAndKindAndFollowContinuationLazily()
    {
        var handler = new RecordingHandler(
            RequestResponse.Bootstrap,
            RequestResponse.SearchPage("first-token", "dQw4w9WgXcQ", "First result"),
            RequestResponse.SearchPage(null, "abcdefghijk", "Second result"));
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);
        var stream = client.Search.GetResultsAsync("needle phrase", SearchKind.Video);

        Assert.Empty(handler.Requests);
        var results = new List<YoutubeAPI.Models.Search.SearchResult>();
        await foreach (var searchResult in stream)
            results.Add(searchResult);

        Assert.Collection(results,
            result =>
            {
                var video = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(result).Video;
                Assert.Equal("dQw4w9WgXcQ", video.Id.Value);
                Assert.Equal("First result", video.Title);
            },
            result =>
            {
                var video = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(result).Video;
                Assert.Equal("abcdefghijk", video.Id.Value);
                Assert.Equal("Second result", video.Title);
            });
        Assert.Equal(3, handler.Requests.Count);
        using var first = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.Equal("needle phrase", first.RootElement.GetProperty("query").GetString());
        Assert.Equal("EgIQAQ%3D%3D", first.RootElement.GetProperty("params").GetString());
        using var next = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("first-token", next.RootElement.GetProperty("continuation").GetString());
    }


    [Fact]
    public async Task SearchCancellationBetweenPagesDoesNotIssueAnotherRequest()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new RecordingHandler(
            RequestResponse.Bootstrap,
            RequestResponse.SearchPage("first-token", "dQw4w9WgXcQ", "First result"),
            RequestResponse.SearchPage(null, "abcdefghijk", "Second result"));
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        await using var results = client.Search.GetResultsAsync("needle", SearchKind.Video, cancellation.Token)
            .GetAsyncEnumerator();
        Assert.Empty(handler.Requests);
        Assert.True(await results.MoveNextAsync());
        Assert.Equal("dQw4w9WgXcQ", Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(results.Current).Video.Id.Value);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => results.MoveNextAsync().AsTask());

        Assert.Equal(2, handler.Requests.Count);
    }


    [Fact]
    public async Task PlaylistCreationIncludesInitialVideosInSingleCreateRequest()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        var handler = new RecordingHandler(
            RequestResponse.Bootstrap,
            RequestResponse.CreatePlaylist);
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient, new YouTubeClientOptions { Authentication = authentication });
        var initialVideos = new[] { new VideoId("dQw4w9WgXcQ"), new VideoId("abcdefghijk") };

        var playlistId = await client.Playlists.CreateAsync(
            "Created playlist", PlaylistPrivacy.Unlisted, "Initial description", initialVideos);

        Assert.Equal("PLcreated123", playlistId.Value);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Contains("playlist/create", handler.Requests[1].Uri, StringComparison.Ordinal);
        using var request = JsonDocument.Parse(handler.Requests[1].Body);
        var root = request.RootElement;
        Assert.Equal("Created playlist", root.GetProperty("title").GetString());
        Assert.Equal("Initial description", root.GetProperty("description").GetString());
        Assert.Equal("UNLISTED", root.GetProperty("privacyStatus").GetString());
        var videoIds = root.GetProperty("videoIds").EnumerateArray();
        Assert.Collection(videoIds,
            video => Assert.Equal("dQw4w9WgXcQ", video.GetString()),
            video => Assert.Equal("abcdefghijk", video.GetString()));
    }

    [Fact]
    public async Task PlaylistUrlSupportsItemsPageAndStreamAndRemovalUsesCanonicalIds()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        var handler = new RecordingHandler(
            RequestResponse.Bootstrap,
            RequestResponse.PlaylistItems,
            RequestResponse.PlaylistItems,
            RequestResponse.EditPlaylistItem);
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient,
            new YouTubeClientOptions { Authentication = authentication });
        const string playlistUrl = "https://www.youtube.com/playlist?list=PLcreated123";

        var page = await client.Playlists.GetItemsPageAsync(playlistUrl);
        Assert.Collection(page.Items,
            item =>
            {
                Assert.Equal("setVideoId123", item.Id?.Value);
                Assert.True(item.IsAvailable);
                Assert.Equal("dQw4w9WgXcQ", item.Video?.Id.Value);
            });

        var streamed = new List<YoutubeAPI.Models.Playlists.PlaylistItem>();
        await foreach (var item in client.Playlists.GetItemsAsync(playlistUrl))
            streamed.Add(item);
        Assert.Single(streamed);
        Assert.Equal("setVideoId123", streamed[0].Id?.Value);

        await client.Playlists.RemoveItemAsync(playlistUrl, new PlaylistItemId("setVideoId123"));
        Assert.Equal(4, handler.Requests.Count);
        using var edit = JsonDocument.Parse(handler.Requests[3].Body);
        var actions = edit.RootElement.GetProperty("actions");
        Assert.Equal("PLcreated123", edit.RootElement.GetProperty("playlistId").GetString());
        Assert.Collection(actions.EnumerateArray(), action =>
        {
            Assert.Equal("ACTION_REMOVE_VIDEO_BY_SET_VIDEO_ID", action.GetProperty("action").GetString());
            Assert.Equal("setVideoId123", action.GetProperty("setVideoId").GetString());
        });
    }

    private sealed class RecordingHandler(params RequestResponse[] responses) : HttpMessageHandler
    {
        private readonly Queue<RequestResponse> _responses = new(responses);
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content == null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.ToString(), body));
            var next = _responses.Dequeue();
            next.Response.RequestMessage = request;
            return next.Response;
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Uri, string Body);

    private sealed record RequestResponse(HttpResponseMessage Response)
    {
        public static RequestResponse SearchPage(string? continuation, string? videoId = null, string? title = null)
        {
            var videoJson = videoId == null
                ? ""
                : $$$$$$"""{"videoRenderer":{"videoId":"{{{{{{videoId}}}}}}","title":{"simpleText":"{{{{{{title}}}}}}"}}}""";
            var continuationJson = continuation == null
                ? "{}"
                : $$$$$$"""{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"{{{{{{continuation}}}}}}"}}}}""";
            var body = $$$$$$"""
                {
                  "contents": {
                    "twoColumnSearchResultsRenderer": {
                      "primaryContents": {
                        "sectionListRenderer": {
                          "contents": [
                            {"itemSectionRenderer":{"contents":[{{{{{{videoJson}}}}}}]}},
                            {{{{{{continuationJson}}}}}}
                          ]
                        }
                      }
                    }
                  }
                }
                """;
            return new RequestResponse(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }

        public static RequestResponse Bootstrap => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>",
                Encoding.UTF8, "text/html")
        });

        public static RequestResponse CreatePlaylist => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"playlistId\":\"PLcreated123\"}", Encoding.UTF8, "application/json")
        });

        public static RequestResponse PlaylistItems => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"contents":[{"playlistVideoRenderer":{"videoId":"dQw4w9WgXcQ","title":{"simpleText":"Video"},"setVideoId":"setVideoId123","isPlayable":true}}]}""",
                Encoding.UTF8, "application/json")
        });

        public static RequestResponse EditPlaylistItem => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"status":"STATUS_SUCCEEDED"}""", Encoding.UTF8, "application/json")
        });
    }
}
