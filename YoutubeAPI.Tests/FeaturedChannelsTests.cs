using System.Net;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests;

public sealed class FeaturedChannelsTests
{
    private const string CreatorId = "UCXuqSBlHAE6Xw-yeJA0Tunw";
    private const string ChannelOne = "UCG7J20LhUeLl6y_Emi7OJrA";
    private const string ChannelTwo = "UCHDxYLv8iovIbhrfl16CNyg";
    private const string Unrelated = "UCK8sQmJBp8GCxrOtXWBpyEA";

    private const string PanelEndpoint = """
        {
          "showEngagementPanelEndpoint": {
            "identifier": {"surface": "ENGAGEMENT_PANEL_SURFACE_BROWSE", "tag": "featured-panel"},
            "engagementPanel": {"engagementPanelSectionListRenderer": {"targetId": "featured-panel",
              "content": {"sectionListRenderer": {"contents": [
                {"itemSectionRenderer": {"targetId": "featured-items", "contents": [
                  {"continuationItemRenderer": {"continuationEndpoint": {"continuationCommand": {
                    "token": "featured-token", "request": "CONTINUATION_REQUEST_TYPE_BROWSE"
                  }}}}
                ]}}
              ]}}
            }}
          }
        }
        """;

    [Fact]
    public async Task StreamsPreviewsAndOnlyNewRowsFromTheCreatorsExpandedPanel()
    {
        var featured = RegularShelf(ChannelCard("gridChannelRenderer", ChannelOne), expand: true);
        var otherShelf = RegularShelf(ChannelCard("gridChannelRenderer", ChannelOne));
        var home = HomeWithSections($$"""{"itemSectionRenderer":{"contents":[{{featured}},{{otherShelf}}]} }""");
        var unrelated = AppendPanel("unrelated-items", ChannelCard("gridChannelRenderer", Unrelated));
        var expandedItems = $"{ChannelCard("gridChannelRenderer", ChannelOne)},{ChannelCard("gridChannelRenderer", ChannelTwo)}";
        var panel = PanelResponse($"{unrelated},{AppendPanel("expanded-items", expandedItems)}");
        using var http = new HttpClient(new FakeYouTube(home, panel));
        using var client = new YouTubeClient(http);

        var channels = new List<ChannelSummary>();
        await foreach (var channel in client.Channels.GetFeaturedChannelsAsync(CreatorId))
            channels.Add(channel);

        Assert.Collection(channels,
            first =>
            {
                Assert.Equal(ChannelOne, first.Id.Value);
                Assert.Equal("Creator's pick", first.Title);
                Assert.Equal("@Featured", first.Handle);
                Assert.Equal(1_200_000, first.SubscriberCount);
                Assert.Equal($"https://www.youtube.com/channel/{ChannelOne}", first.Url.AbsoluteUri);
                Assert.Equal("https://yt3.ggpht.com/avatar", Assert.Single(first.Thumbnails).Url.AbsoluteUri);
            },
            second => Assert.Equal(ChannelTwo, second.Id.Value));
    }

    [Fact]
    public void ParsesCompactChannelCardsInMobileHomeShelf()
    {
        var item = ChannelCard("compactChannelRenderer", ChannelOne);
        var shelf = RegularShelf(item).Replace("horizontalListRenderer", "verticalListRenderer", StringComparison.Ordinal);
        using var json = JsonDocument.Parse(HomeWithSections(shelf, "singleColumnBrowseResultsRenderer"));

        var result = FeaturedChannelsBrowseParser.ParseInitial(json.RootElement, ChannelId.Parse(CreatorId));

        Assert.Equal(ChannelOne, Assert.Single(result.Items).Id.Value);
        Assert.Empty(result.Cursors);
    }

    [Fact]
    public void ParsesChannelLockupInModernShelfWithBrowsePanel()
    {
        var shelf = $$"""
            {"gridShelfViewModel": {
              "header": {"shelfHeaderViewModel": {"title": {"content": "More from us"},
                "rendererContext": {"commandContext": {"onTap": {"innertubeCommand": {{PanelEndpoint}} } } }
              } },
              "contents": [{"richItemRenderer": {"content": {"lockupViewModel": {
                "contentId": "{{ChannelTwo}}", "contentType": "LOCKUP_CONTENT_TYPE_CHANNEL",
                "metadata": {"lockupMetadataViewModel": {"title": {"content": "Our second channel"} } },
                "contentImage": {"avatarViewModel": {"image": {"sources": [{"url": "https://yt3.ggpht.com/avatar"}]} } },
                "rendererContext": {"commandContext": {"onTap": {"innertubeCommand": {"browseEndpoint": {
                  "browseId": "{{ChannelTwo}}", "canonicalBaseUrl": "/@Featured"
                } } } } }
              } } } }]
            } }
            """;
        using var json = JsonDocument.Parse(HomeWithSections(shelf));

        var result = FeaturedChannelsBrowseParser.ParseInitial(json.RootElement, ChannelId.Parse(CreatorId));
        var channel = Assert.Single(result.Items);

        Assert.Equal(ChannelTwo, channel.Id.Value);
        Assert.Equal("Our second channel", channel.Title);
        Assert.Equal("@Featured", channel.Handle);
        Assert.Null(channel.SubscriberCount);
        Assert.Single(channel.Thumbnails);
    }

    [Fact]
    public void EmptyHomeDoesNotCollectChannelsFromRecommendationsSubscriptionsOrOtherTabs()
    {
        var unrelated = ChannelCard("channelRenderer", Unrelated);
        var ignoredContinuation = """
            {"continuationItemRenderer": {"continuationEndpoint": {"continuationCommand": {
              "request": "CONTINUATION_REQUEST_TYPE_BROWSE", "token": "not-featured"
            }}}}
            """;
        var home = $$"""
            {"itemSectionRenderer": {"contents": [
              {"shelfRenderer": {"title": {"simpleText": "Recommended channels"},
                "content": {"horizontalListRenderer": {"items": [{{unrelated}}, {{ignoredContinuation}}]} } } },
              {"gridRenderer": {"items": [{{unrelated}}]} },
              {"recommendationsShelfRenderer": {"contents": [{{unrelated}}]} },
              {{unrelated}}, {{ignoredContinuation}}
            ]} }
            """;
        var otherTab = $$"""
            ,{"tabRenderer": {"title": "Subscriptions", "endpoint": {"browseEndpoint": {"browseId": "FEchannels"} },
              "content": {"sectionListRenderer": {"contents": [{{RegularShelf(unrelated)}}]} } } }
            """;
        using var json = JsonDocument.Parse(HomeWithSections(home, otherTab: otherTab));

        var result = FeaturedChannelsBrowseParser.ParseInitial(json.RootElement, ChannelId.Parse(CreatorId));
        Assert.Empty(result.Items);
        Assert.Empty(result.Cursors);
    }

    [Fact]
    public void UnrelatedResponseAndMismatchedPanelAreNotAnEmptyChannel()
    {
        using var unexpectedHome = JsonDocument.Parse("""{"contents":{"twoColumnBrowseResultsRenderer":{"tabs":[]}}}""");
        using var wrongPanel = JsonDocument.Parse(PanelResponse(AppendPanel("unrelated-items", ChannelCard("gridChannelRenderer", Unrelated))));

        Assert.Throws<YouTubeProtocolException>(() =>
            FeaturedChannelsBrowseParser.ParseInitial(unexpectedHome.RootElement, ChannelId.Parse(CreatorId)));
        Assert.Throws<YouTubeProtocolException>(() => FeaturedChannelsBrowseParser.ParseContinuation(
            wrongPanel.RootElement, new("expanded-token", null, PanelTargetId: "featured-items")));
    }

    [Fact]
    public async Task LinusTechTipsContinuationAddsTheChannelMissingFromTheHomePreview()
    {
        // The capture omits tracking data and replaces the live continuation tokens with fixture values.
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "FeaturedChannelsLinusTechTips.json");
        using var fixture = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        using var http = new HttpClient(new FakeYouTube(fixture.RootElement.GetProperty("home").GetRawText(),
            fixture.RootElement.GetProperty("panel").GetRawText()));
        using var client = new YouTubeClient(http);

        var preview = await client.Channels.GetFeaturedChannelsPageAsync(CreatorId);
        Assert.Equal(12, preview.Items.Count);
        Assert.Equal("ShortCircuit", preview.Items[0].Title);
        Assert.DoesNotContain(preview.Items, channel => channel.Title == "exLinusDeutsch");

        var next = Assert.IsType<FeaturedChannelsContinuation>(preview.Next);
        var restored = FeaturedChannelsContinuation.Import(next.Export());
        var expanded = await client.Channels.GetFeaturedChannelsPageAsync(restored);
        var extra = Assert.Single(expanded.Items);
        Assert.Equal("exLinusDeutsch", extra.Title);
        Assert.Equal("@Linus_DE", extra.Handle);
        Assert.Null(expanded.Next);
    }

    private static string ChannelCard(string renderer, string id) => $$"""
        {"{{renderer}}": {
          "channelId": "{{id}}", "thumbnail": {"thumbnails": [{"url": "//yt3.ggpht.com/avatar", "width": 88, "height": 88}]},
          "subscriberCountText": {"simpleText": "1.2M subscribers"}, "title": {"simpleText": "Creator's pick"},
          "navigationEndpoint": {"browseEndpoint": {"browseId": "{{id}}", "canonicalBaseUrl": "/@Featured"} }
        } }
        """;

    private static string RegularShelf(string items, bool expand = false)
    {
        var menuEndpoint = PanelEndpoint.Replace("featured-", "expanded-", StringComparison.Ordinal);
        var menu = expand
            ? $$""","menu":{"menuRenderer":{"topLevelButtons":[{"buttonRenderer":{"navigationEndpoint":{{menuEndpoint}} } }]} }"""
            : string.Empty;
        return $$"""
            {"shelfRenderer": {"title": {"runs": [{"text": "Creator's picks"}]}, "endpoint": {{PanelEndpoint}},
              "content": {"horizontalListRenderer": {"items": [{{items}}]} } {{menu}}
            } }
            """;
    }

    private static string HomeWithSections(string sections, string layout = "twoColumnBrowseResultsRenderer", string otherTab = "") => $$"""
        {
          "metadata": {"channelMetadataRenderer": {"externalId": "{{CreatorId}}"} },
          "contents": {"{{layout}}": {"tabs": [
            {"tabRenderer": {"selected": true, "title": "Startseite",
              "endpoint": {"browseEndpoint": {"browseId": "{{CreatorId}}", "params": "EghmZWF0dXJlZPIGBAoCMgA%3D"},
                "commandMetadata": {"webCommandMetadata": {"url": "/@creator/featured"} } },
              "content": {"sectionListRenderer": {"contents": [{{sections}}]} }
            } } {{otherTab}}
          ]} }
        }
        """;

    private static string PanelResponse(string actions) => $$"""{"onResponseReceivedEndpoints": [{{actions}}]}""";

    private static string AppendPanel(string target, string items) => $$"""
        {"appendContinuationItemsAction": {"targetId": "{{target}}",
          "continuationItems": [{"gridRenderer": {"items": [{{items}}]} }] } }
        """;

    private sealed class FakeYouTube(string home, string panel) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string bootstrap = """
                <html>"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"</html>
                """;
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(bootstrap) };

            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var payload = doc.RootElement;
            var response = payload.TryGetProperty("continuation", out var token)
                ? token.GetString() == "expanded-token" ? panel : "{}"
                : payload.TryGetProperty("browseId", out var id) && id.GetString() == CreatorId ? home : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) };
        }
    }
}
