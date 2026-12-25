using System.Net;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Tests;

public sealed class ChannelPlaylistsClientTests
{
    private const string CreatorId = "UCBJycsmduvYEL83R_U4JriQ";
    private const string ShowId = "PLBsP89CPrMeNIuvr9j3_EQaMwaNJ6rhuQ";
    private const string PlaylistId = "PLBsP89CPrMeMV1oP42Zn2DrWpnFoSaufA";
    private const string NextPlaylistId = "PLBsP89CPrMeP1Xi1zQX87mq3mhkvFHWZ4";

    [Fact]
    public async Task ChannelPlaylistGridIncludesPlaylistBackedShowsAndContinuesInOrder()
    {
        var show = Card(ShowId, "SHOW", "Documentary series", "5 episodes", "VL" + ShowId);
        var playlist = Card(PlaylistId, "PLAYLIST", "Creator's picks", "6 videos");
        var nonPlaylist = Card("PLBsP89CPrMeO7uztAu6YxSB10cRMpjgiY", "SHOW", "Sports coverage", "2 episodes", CreatorId);
        var differentPlaylist = Card("PLBsP89CPrMePNK7yIxcyRdiIFentQVHra", "SHOW", "Mismatched show", "9 episodes", "VL" + PlaylistId);
        var firstPage = $$"""
            {
              "contents": { "twoColumnBrowseResultsRenderer": { "tabs": [{ "tabRenderer": {
                "title": "Playlists", "selected": true,
                "content": { "sectionListRenderer": { "contents": [{ "itemSectionRenderer": { "contents": [{ "gridRenderer": {
                  "items": [{{show}}, {{playlist}}, {{nonPlaylist}}, {{differentPlaylist}}, {
                    "continuationItemRenderer": { "continuationEndpoint": { "continuationCommand": { "token": "next-grid" } } }
                  }]
                } }] } }] } }
              } }] } }
            }
            """;
        var nextPlaylist = Card(NextPlaylistId, "PLAYLIST", "More picks", "1 video");
        var nextPage = $$"""
            { "onResponseReceivedActions": [{ "appendContinuationItemsAction": {
              "continuationItems": [{{nextPlaylist}}]
            } }] }
            """;
        using var http = new HttpClient(new BrowseTransport(firstPage, nextPage));
        using var client = new YouTubeClient(http);

        var page = await client.Channels.GetPlaylistsPageAsync(CreatorId);

        Assert.Collection(page.Items,
            item =>
            {
                Assert.Equal(ShowId, item.Id.Value);
                Assert.Equal("Documentary series", item.Title);
                Assert.Equal(5, item.ItemCount);
                Assert.Equal("https://i.ytimg.com/playlist-thumbnail.jpg", Assert.Single(item.Thumbnails).Url.AbsoluteUri);
            },
            item =>
            {
                Assert.Equal(PlaylistId, item.Id.Value);
                Assert.Equal(6, item.ItemCount);
            });
        Assert.NotNull(page.Next);
        var restored = ChannelPlaylistsContinuation.Import(page.Next.Export());
        Assert.Equal(CreatorId, restored.Channel);

        var following = await client.Channels.GetPlaylistsPageAsync(restored);

        Assert.Equal(NextPlaylistId, Assert.Single(following.Items).Id.Value);
        Assert.Null(following.Next);
    }

    private static string Card(string id, string kind, string title, string count, string? browseId = null) => $$"""
        { "lockupViewModel": {
          "contentId": "{{id}}", "contentType": "LOCKUP_CONTENT_TYPE_{{kind}}",
          "metadata": { "lockupMetadataViewModel": { "title": { "content": "{{title}}" } } },
          "contentImage": { "collectionThumbnailViewModel": { "primaryThumbnail": { "thumbnailViewModel": {
            "image": { "sources": [{ "url": "https://i.ytimg.com/playlist-thumbnail.jpg", "width": 320, "height": 180 }] },
            "overlays": [{ "thumbnailOverlayBadgeViewModel": { "thumbnailBadges": [
              { "thumbnailBadgeViewModel": { "text": "{{count}}" } }
            ] } }]
          } } } },
          "rendererContext": { "commandContext": { "onTap": { "innertubeCommand": {
            "browseEndpoint": { "browseId": {{JsonSerializer.Serialize(browseId)}} }
          } } } }
        } }
        """;

    private sealed class BrowseTransport(string firstPage, string nextPage) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        <html>"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"</html>
                        """)
                };

            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var payload = doc.RootElement;
            var response = payload.TryGetProperty("continuation", out var token)
                ? token.GetString() == "next-grid" ? nextPage : "{}"
                : payload.TryGetProperty("browseId", out var id) && id.GetString() == CreatorId ? firstPage : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }
    }
}
