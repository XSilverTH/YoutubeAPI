using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class InteractiveModelTests
{
    [Fact]
    public async Task SearchVideoSummaryDetailsAreBoundToTheirOwningClientLifetime()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Search,
            Response.Player,
            Response.Next,
            Response.SecondSearch,
            Response.Player,
            Response.Next);
        using var httpClient = new HttpClient(handler);
        var firstClient = new YouTubeClient(httpClient);
        var results = new List<SearchResult>();
        await foreach (var result in firstClient.Search.GetResultsAsync("needle"))
            results.Add(result);

        var summary = Assert.IsType<VideoSearchResult>(Assert.Single(results)).Video;
        var copy = summary with { Title = "Copied video" };
        var video = await copy.GetDetailsAsync();
        Assert.Equal("Test video", video.Title);
        Assert.Collection(handler.Requests.Take(4),
            request => Assert.Equal("bootstrap", request.Endpoint),
            request => Assert.Equal("search", request.Endpoint),
            request => Assert.Equal("player", request.Endpoint),
            request => Assert.Equal("next", request.Endpoint));

        var json = JsonSerializer.Serialize(video, InteractiveModelJsonContext.Default.Video);
        using var document = JsonDocument.Parse(json);
        Assert.False(document.RootElement.TryGetProperty("Summary", out _));
        Assert.False(document.RootElement.TryGetProperty("Owner", out _));
        var unbound = video with { Owner = default };
        Assert.Equal(video, unbound);
        Assert.Equal(video.GetHashCode(), unbound.GetHashCode());

        firstClient.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => copy.GetDetailsAsync());

        using var secondClient = new YouTubeClient(httpClient);
        var secondResults = new List<SearchResult>();
        await foreach (var result in secondClient.Search.GetResultsAsync("needle"))
            secondResults.Add(result);
        var secondSummary = Assert.IsType<VideoSearchResult>(Assert.Single(secondResults)).Video;
        Assert.Equal("Second client video", secondSummary.Title);
        Assert.Equal("Test video", (await secondSummary.GetDetailsAsync()).Title);
    }

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var endpoint = request.RequestUri!.AbsolutePath.Trim('/').Split('/').LastOrDefault();
            endpoint = string.IsNullOrEmpty(endpoint) ? "bootstrap" : endpoint;
            Requests.Add(new RecordedRequest(endpoint,
                request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            var response = _responses.Dequeue();
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed record RecordedRequest(string Endpoint, string Body);

    private static class Response
    {
        public static HttpResponseMessage Bootstrap => JsonOrHtml(
            "<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>", "text/html");
        public static HttpResponseMessage Search => Json("""
            {"contents":{"twoColumnSearchResultsRenderer":{"primaryContents":{"sectionListRenderer":{"contents":[{"itemSectionRenderer":{"contents":[{"videoRenderer":{"videoId":"dQw4w9WgXcQ","title":{"simpleText":"Test video"}}}]}}]}}}}}
            """);
        public static HttpResponseMessage SecondSearch => Json("""
            {"contents":{"twoColumnSearchResultsRenderer":{"primaryContents":{"sectionListRenderer":{"contents":[{"itemSectionRenderer":{"contents":[{"videoRenderer":{"videoId":"dQw4w9WgXcQ","title":{"simpleText":"Second client video"}}}]}}]}}}}}
            """);
        public static HttpResponseMessage Player => Json("""
            {"playabilityStatus":{"status":"OK"},"videoDetails":{"videoId":"dQw4w9WgXcQ","title":"Test video","author":"Creator","channelId":"UC1234567890123456789012","lengthSeconds":"120"}}
            """);
        public static HttpResponseMessage Next => Json("{}");
        private static HttpResponseMessage Json(string body) => JsonOrHtml(body, "application/json");
        private static HttpResponseMessage JsonOrHtml(string body, string contentType) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Video))]
internal sealed partial class InteractiveModelJsonContext : JsonSerializerContext;
