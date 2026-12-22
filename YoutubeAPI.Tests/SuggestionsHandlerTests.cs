using System.Net;
using System.Text;
using Xunit;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Tests;

public sealed class SuggestionsHandlerTests
{
    [Fact]
    public async Task GetSuggestionsAsyncUsesYoutubeXhrClientAndParsesNestedArrayResponse()
    {
        Uri? capturedUri = null;
        var handler = new StubHandler(request =>
        {
            capturedUri = request.RequestUri;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """["linux",[["linux",0,[512,433]],["linux mint",0,[512]],["Linux",0,[512]],["  linux gaming  ",0,[512]]],{"k":1}]""",
                    Encoding.UTF8,
                    "application/json")
            };
        });

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient, new YouTubeClientOptions
        {
            Language = "en",
            Region = "US"
        });

        var suggestions = await client.Search.GetSuggestionsAsync("linux");

        Assert.NotNull(capturedUri);
        Assert.Equal("suggestqueries-clients6.youtube.com", capturedUri.Host);
        Assert.Contains("client=youtube", capturedUri.Query, StringComparison.Ordinal);
        Assert.Contains("xhr=t", capturedUri.Query, StringComparison.Ordinal);
        Assert.Contains("ds=yt", capturedUri.Query, StringComparison.Ordinal);
        Assert.Equal(["linux", "linux mint", "linux gaming"], suggestions);
    }

    [Fact]
    public async Task GetSuggestionsAsyncThrowsYouTubeRequestExceptionOnHttpError()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var ex = await Assert.ThrowsAsync<YouTubeRequestException>(
            () => client.Search.GetSuggestionsAsync("linux"));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(responder(request));
        }
    }
}
