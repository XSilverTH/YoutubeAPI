using System.Net;
using System.Text;
using YoutubeAPI.Models.Search;
using Xunit;

namespace YoutubeAPI.Tests;

public class ClientTransportTests
{
    [Fact]
    public async Task InjectedHttpClientForwardsRequestsAndRemainsOwnedByCaller()
    {
        var handler = new CapturingHandler();
        using var httpClient = new HttpClient(handler);
        var client = new YouTubeClient(httpClient);

        await client.Search.GetPageAsync(new SearchRequest("transport test"));

        Assert.True(handler.SearchRequests > 0);
        Assert.Contains("transport test", handler.SearchBody, StringComparison.Ordinal);

        client.Dispose();
        using var response = await httpClient.GetAsync("https://example.com/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void InjectedHttpClientCannotBeNull()
    {
        Assert.Throws<ArgumentNullException>(() => new YouTubeClient((HttpClient)null!));
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public int SearchRequests { get; private set; }
        public string? SearchBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                SearchRequests++;
                SearchBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
            };
        }
    }
}
