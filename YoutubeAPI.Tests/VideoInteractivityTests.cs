using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Tests;

public sealed class VideoInteractivityTests
{
    // Player fields based on node-ytdl-core's chapters capture and MediaServiceCore's eyZEqSPeMwg end screen capture.
    // Extra entries exercise other endpoint shapes, missing values and forward compatibility.
    private const string Player = """
        {
          "playabilityStatus":{"status":"OK"},
          "videoDetails":{"videoId":"eyZEqSPeMwg","title":"Source video","lengthSeconds":"2067"},
          "cards":{"cardCollectionRenderer":{
            "headerText":{"simpleText":"From the creator"},"allowTeaserDismiss":true,"cards":[
              {"cardRenderer":{
                "cardId":"a","feature":"cards",
                "teaser":{"simpleCardTeaserRenderer":{"message":{"simpleText":"Python is trending"},"prominent":true}},
                "content":{"videoInfoCardContentRenderer":{"videoTitle":{"runs":[{"text":"Python "},{"text":"Tutorial"}]},"channelName":{"simpleText":"by Programming with Mosh"},
                  "viewCountText":{"simpleText":"883,988 views"},"lengthString":{"simpleText":"2:25:54"},
                  "videoThumbnail":{"thumbnails":[{"url":"//i.ytimg.com/vi/yE9v9rt6ziw/hqdefault.jpg","width":336,"height":188}]},
                  "action":{"watchEndpoint":{"videoId":"yE9v9rt6ziw","startTimeSeconds":5}}}},
                "cueRanges":[{"startCardActiveMs":"42160","endCardActiveMs":"47160","teaserDurationMs":"7000","iconAfterTeaserMs":"5000"},
                             {"startCardActiveMs":80000,"endCardActiveMs":85000,"teaserDurationMs":2000}]}},
              {"cardRenderer":{"content":{"playlistInfoCardContentRenderer":{"playlistTitle":{"simpleText":"Lessons"},"playlistVideoCount":{"simpleText":"104 videos"},
                "action":{"watchEndpoint":{"videoId":"rlI0ucCfCMs","playlistId":"PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u","index":2}}}}}},
              {"cardRenderer":{"content":{"channelInfoCardContentRenderer":{"title":{"simpleText":"Veritasium"},"description":{"simpleText":"Science"},
                "action":{"browseEndpoint":{"browseId":"UCHnyfMqiRRG1u-2MsSQLbXA"}}}}}},
              {"cardRenderer":{"content":{"linkInfoCardContentRenderer":{"title":"Science game","message":"Check it out",
                "action":{"urlEndpoint":{"url":"https://example.com/","target":"TARGET_NEW_WINDOW"}}}}}},
              {"cardRenderer":{"teaser":{"simpleCardTeaserRenderer":{"message":"View corrections","onTapCommand":{
                "changeEngagementPanelVisibilityAction":{"targetId":"engagement-panel-error-corrections"}}}}}},
              {"cardRenderer":{"content":{"futureInfoCardContentRenderer":{"title":"Future offer","description":"Details",
                "action":{"futureEndpoint":{},"commandMetadata":{"webCommandMetadata":{"url":"/future/details"}}}}},
                "cueRanges":[null,{"startCardActiveMs":"1e80","endCardActiveMs":-1}]}},
              {"chapterRenderer":{"title":"Chapter"}},{"compactVideoRenderer":{"title":"Not a card"}}
            ]}},
          "endscreen":{"endscreenRenderer":{"startMs":"2047398","elements":[
            {"endscreenElementRenderer":{"style":"CHANNEL","id":"sub","left":0.022807017,"width":0.15438597,"top":0.13084112,"aspectRatio":1,
              "title":{"simpleText":"Veritasium"},"metadata":{"simpleText":"An element of truth"},"isSubscribe":true,
              "callToAction":{"simpleText":"VISIT CHANNEL"},"startMs":"2047398","endMs":"2067398",
              "image":{"thumbnails":[{"url":"//yt3.ggpht.com/channel","width":400,"height":400}]},"endpoint":{"browseEndpoint":{"browseId":"UCHnyfMqiRRG1u-2MsSQLbXA"}}}},
            {"endscreenElementRenderer":{"style":"VIDEO","left":0.022807017,"width":0.32280701,"top":0.52454501,"aspectRatio":1.7777778,
              "startMs":"2047398","endMs":"2067398","endpoint":{"watchEndpoint":{"videoId":"CTUqmUHvd2Y"}},
              "thumbnailOverlays":[{"thumbnailOverlayTimeStatusRenderer":{"text":{"simpleText":"36:54"}}}]}},
            {"endscreenElementRenderer":{"style":"WEBSITE","startMs":2047398,"endMs":2067398,
              "icon":{"thumbnails":[{"url":"https://www.gstatic.com/youtube/img/annotations/link.png"}]},
              "endpoint":{"urlEndpoint":{"url":"https://www.youtube.com/redirect?event=endscreen&q=https%3A%2F%2Felementsoftruth.game%2F"}}}},
            {"endscreenElementRenderer":{"style":"PLAYLIST","left":"0.65","width":0.322807,"top":0.15306334,"height":0.3,"aspectRatio":1.7777778,
              "startMs":"2052398","endMs":"2062398","playlistLength":{"simpleText":"104 videos"},
              "endpoint":{"browseEndpoint":{"browseId":"VLPLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u"}}}},
            {"endscreenElementRenderer":{"style":"VIDEO","videoSelectionType":"BEST_FOR_VIEWER","title":"For you"}},
            {"endscreenElementRenderer":{"style":"VIDEO_MOST_RECENT_UPLOAD","endpoint":{"watchEndpoint":{"videoId":"CTUqmUHvd2Y"}}}},
            {"endscreenElementRenderer":{"style":"VIDEO","title":"No destination"}},
            {"endscreenElementRenderer":{"style":"FUTURE_STYLE","title":"Kept","left":"NaN",
              "endpoint":{"futureEndpoint":{},"commandMetadata":{"webCommandMetadata":{"url":"/future/details"}}}}}
          ]}},
          "playerOverlays":{"playerOverlayRenderer":{"endScreen":{"watchNextEndScreenRenderer":{"results":[{"endScreenVideoRenderer":{"title":"General recommendation"}}]}}}}
        }
        """;

    private const string Watch = """
        {"engagementPanels":[{"engagementPanelSectionListRenderer":{
          "targetId":"engagement-panel-structured-description","content":{"structuredDescriptionContentRenderer":{"items":[
            {"videoDescriptionInfocardsSectionRenderer":{"sectionTitle":{"simpleText":"Info cards"},
              "creatorCustomUrlButtons":[{"buttonViewModel":{"title":"Description link"}}],"infocards":[
                {"compactInfocardRenderer":{"content":{"structuredDescriptionVideoLockupRenderer":{"title":"Duplicate from description",
                  "navigationEndpoint":{"watchEndpoint":{"videoId":"yE9v9rt6ziw","startTimeSeconds":5}}}}}},
                {"compactInfocardRenderer":{"content":{"mediaLockupRenderer":{"title":"Untimed card","subtitle":"Watch this",
                  "thumbnailDetails":{"thumbnails":[{"url":"https://i.ytimg.com/vi/TlB_eWDSMt4/hqdefault.jpg"}]},
                  "endpoint":{"watchEndpoint":{"videoId":"TlB_eWDSMt4"}}}}}}
              ]}},
            {"expandableVideoDescriptionBodyRenderer":{"descriptionBodyText":{"runs":[{"text":"Unrelated link"}]}}},
            {"horizontalCardListRenderer":{"cards":[{"videoInfoCardContentRenderer":{"videoTitle":"Unrelated recommendation"}}]}}
          ]}}}}]}
        """;

    [Fact]
    public void CardsKeepSeparateActiveAndTeaserWindowsAndTypedActions()
    {
        var cards = Assert.IsType<VideoCards>(Parse(Player).Cards);
        Assert.Equal("From the creator", cards.Header);
        Assert.True(cards.AllowTeaserDismiss);
        Assert.Equal(6, cards.Items.Count);
        var video = cards.Items[0];
        var destination = Assert.IsType<VideoDestination>(video.Destination);
        Assert.Equal("yE9v9rt6ziw", destination.Id.Value);
        Assert.Equal(TimeSpan.FromSeconds(5), destination.Start);
        Assert.Equal("Python Tutorial", video.Title);
        Assert.Equal("Python is trending", video.Teaser?.Text);
        Assert.True(video.Teaser?.IsProminent);
        Assert.Equal("883,988 views", video.Metadata);
        Assert.Equal("by Programming with Mosh", video.Byline);
        Assert.Equal("2:25:54", video.DurationText);
        Assert.Equal("https://i.ytimg.com/vi/yE9v9rt6ziw/hqdefault.jpg", Assert.Single(video.Thumbnails).Url.AbsoluteUri);
        Assert.Equal(TimeSpan.FromSeconds(5), video.Cues[0].IconAfterTeaser);
        var firstEnd = TimeSpan.FromMilliseconds(47160);
        Assert.Empty(cards.GetActiveCards(firstEnd));
        Assert.Same(video, Assert.Single(cards.GetScheduledTeasers(firstEnd)));
        Assert.Empty(cards.GetScheduledTeasers(TimeSpan.FromMilliseconds(49160)));
        Assert.Same(video, Assert.Single(cards.GetActiveCards(TimeSpan.FromSeconds(83))));
        Assert.Empty(cards.GetScheduledTeasers(TimeSpan.FromSeconds(83)));
        var playlist = Assert.IsType<PlaylistDestination>(cards.Items[1].Destination);
        Assert.Equal("PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u", playlist.Id.Value);
        Assert.Equal("rlI0ucCfCMs", playlist.EntryVideoId?.Value);
        Assert.Equal(2, playlist.Index);
        Assert.Equal("UCHnyfMqiRRG1u-2MsSQLbXA", Assert.IsType<ChannelDestination>(cards.Items[2].Destination).Id.Value);
        Assert.Equal("Science", cards.Items[2].Description);
        Assert.Equal("Check it out", cards.Items[3].Message);
        Assert.True(Assert.IsType<ExternalLinkDestination>(cards.Items[3].Destination).OpensInNewWindow);
        Assert.IsType<VideoCorrectionsDestination>(cards.Items[4].Destination);
        var unknown = cards.Items[5];
        Assert.Equal("Future offer", unknown.Title);
        Assert.Equal("https://www.youtube.com/future/details", Assert.IsType<UnknownDestination>(unknown.Destination).Url?.AbsoluteUri);
        Assert.Empty(unknown.Cues);
    }

    [Fact]
    public void EndScreenKeepsCoordinatesIndependentWindowsAndOriginalNavigation()
    {
        var screen = Assert.IsType<VideoEndScreen>(Parse(Player).EndScreen);
        Assert.Equal(TimeSpan.FromMilliseconds(2047398), screen.Window.Start);
        Assert.Null(screen.Window.End);
        Assert.Equal(8, screen.Elements.Count);
        var channel = screen.Elements[0];
        Assert.True(channel.IsSubscribe);
        Assert.Equal("VISIT CHANNEL", channel.CallToAction);
        Assert.IsType<ChannelDestination>(channel.Destination);
        var layout = channel.Layout;
        var pixels = layout.GetPixelBounds(1920, 1080);
        Assert.NotNull(pixels);
        Assert.Equal(0.022807017 * 1920, pixels.Value.Left, 8);
        Assert.Equal(0.13084112 * 1080, pixels.Value.Top, 8);
        Assert.Equal(pixels.Value.Width, pixels.Value.Height);
        Assert.Null(layout.Height);
        Assert.Equal("CTUqmUHvd2Y", Assert.IsType<VideoDestination>(screen.Elements[1].Destination).Id.Value);
        Assert.Equal("36:54", screen.Elements[1].DurationText);
        var link = Assert.IsType<ExternalLinkDestination>(screen.Elements[2].Destination);
        Assert.Equal("https://elementsoftruth.game/", link.TargetUrl.AbsoluteUri);
        Assert.Contains("/redirect?", link.Url?.AbsoluteUri);
        Assert.Single(screen.Elements[2].Icons);
        var playlist = screen.Elements[3];
        Assert.Equal("104 videos", playlist.PlaylistLength);
        Assert.Null(Assert.IsType<PlaylistDestination>(playlist.Destination).EntryVideoId);
        Assert.Equal(0.65, playlist.Layout.Left);
        Assert.Equal(324, playlist.Layout.GetPixelBounds(1920, 1080)?.Height);
        Assert.DoesNotContain(playlist, screen.GetActiveElements(TimeSpan.FromMilliseconds(2052397)));
        Assert.Contains(playlist, screen.GetActiveElements(TimeSpan.FromMilliseconds(2052398)));
        Assert.DoesNotContain(playlist, screen.GetActiveElements(TimeSpan.FromMilliseconds(2062398)));
        var dynamic = Assert.IsType<RecommendedVideoDestination>(screen.Elements[4].Destination);
        Assert.Equal(VideoRecommendationKind.BestForViewer, dynamic.Selection);
        Assert.Null(dynamic.SelectedVideoId);
        Assert.Equal("CTUqmUHvd2Y", Assert.IsType<RecommendedVideoDestination>(screen.Elements[5].Destination).SelectedVideoId?.Value);
        Assert.Null(screen.Elements[6].Destination);
        Assert.Null(screen.Elements[7].Layout.Left);
        Assert.Equal("FUTURE_STYLE", screen.Elements[7].Style);
        Assert.IsType<UnknownDestination>(screen.Elements[7].Destination);
    }

    [Fact]
    public void WatchCardsAreUntimedAndDoNotIncludeOtherDescriptionItems()
    {
        var watch = Parse(Watch, watchNext: true);
        var cards = Assert.IsType<VideoCards>(watch.Cards);
        Assert.Equal("Info cards", cards.Header);
        Assert.Equal(2, cards.Items.Count);
        var untimed = cards.Items[1];
        Assert.Equal("Untimed card", untimed.Title);
        Assert.Equal("Watch this", untimed.Byline);
        Assert.Equal("TlB_eWDSMt4", Assert.IsType<VideoDestination>(untimed.Destination).Id.Value);
        Assert.Single(untimed.Thumbnails);
        Assert.Empty(cards.GetActiveCards(TimeSpan.Zero));
        Assert.Empty(cards.GetScheduledTeasers(TimeSpan.Zero));
        Assert.Null(watch.EndScreen);
    }

    [Theory]
    [InlineData(190, true)]
    [InlineData(88, false)]
    public void WatchTeasersPairWithDescriptionRowsOnlyForDistinctOffsets(int secondOffset, bool pair)
    {
        static string Teaser(int offset, int start, string text) => FormattableString.Invariant($$$$$$$$"""
            {"cardRenderer":{"teaser":{"simpleCardTeaserRenderer":{"message":"{{{{{{{{text}}}}}}}}","onTapCommand":{
              "showEngagementPanelEndpoint":{"panelIdentifier":"engagement-panel-structured-description","engagementPanelExtras":{
                "sectionListEngagementPanelExtras":{"scrollToItemSectionIdentifier":"infocards-item-section","scrollToItemSectionOffsetDistance":{{{{{{{{offset}}}}}}}}}
              }}}}},
              "cueRanges":[{"startCardActiveMs":"{{{{{{{{start}}}}}}}}","endCardActiveMs":"0","teaserDurationMs":"6000"}]}}
            """);
        // Teasers are in cue order, while the offsets refer to the separate scroll order.
        var response = $$$$$$$$"""
            {"cards":{"cardCollectionRenderer":{"cards":[{{{{{{{{Teaser(secondOffset, 100, "Second")}}}}}}}},{{{{{{{{Teaser(88, 200, "First")}}}}}}}}]}},
            "engagementPanels":[{"engagementPanelSectionListRenderer":{"panelIdentifier":"engagement-panel-structured-description",
              "content":{"structuredDescriptionContentRenderer":{"items":[{"videoDescriptionInfocardsSectionRenderer":{"infocards":[
                {"compactInfocardRenderer":{"content":{"structuredDescriptionVideoLockupRenderer":{"title":"First row",
                  "navigationEndpoint":{"watchEndpoint":{"videoId":"y1px8hBl7zg"}}}}}},
                {"compactInfocardRenderer":{"content":{"mediaLockupRenderer":{"title":"Shop",
                  "endpoint":{"urlEndpoint":{"url":"https://www.youtube.com/redirect?event=infocard&q=pbsspacetime.com%2Fshop"}}}}}}
              ]}}]}}}}]}
            """;
        var cards = Assert.IsType<VideoCards>(Parse(response, watchNext: true).Cards);
        Assert.Equal(pair ? 2 : 4, cards.Items.Count);
        var second = cards.Items[0];
        Assert.Equal("Second", second.Teaser?.Text);
        Assert.Null(Assert.Single(second.Cues).Availability.End);
        Assert.True(second.IsTeaserScheduledAt(TimeSpan.FromSeconds(1)));
        Assert.False(second.IsActiveAt(TimeSpan.FromSeconds(1)));
        var link = Assert.IsType<ExternalLinkDestination>((pair ? second : cards.Items[^1]).Destination);
        Assert.Equal("https://pbsspacetime.com/shop", link.TargetUrl.AbsoluteUri);
        Assert.Contains("event=infocard", link.Url?.Query);
        if (pair)
            Assert.Equal("y1px8hBl7zg", Assert.IsType<VideoDestination>(cards.Items[1].Destination).Id.Value);
        else
            Assert.Null(second.Destination);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"cards":[],"endscreen":{"endscreenRenderer":null}}""")]
    [InlineData("""{"contents":{"cardRenderer":{},"chapterRenderer":{},"endScreenVideoRenderer":{}}}""")]
    public void AbsentAndUnrelatedMetadataStayAbsent(string json)
    {
        var metadata = Parse(json, watchNext: true);
        Assert.Null(metadata.Cards);
        Assert.Null(metadata.EndScreen);
    }

    [Fact]
    public async Task VideoUsesExistingRequestsAndOnlyFetchesTargetWhenNavigated()
    {
        using var handler = new InteractiveHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);
        var video = await client.Videos.GetAsync("eyZEqSPeMwg");
        var cards = Assert.IsType<VideoCards>(video.Interactivity.Cards);
        Assert.Equal(7, cards.Items.Count);
        Assert.Equal("Python Tutorial", cards.Items[0].Title);
        Assert.Equal("Untimed card", cards.Items[^1].Title);
        Assert.NotNull(video.Interactivity.EndScreen);
        Assert.Equal(["/", "/youtubei/v1/next", "/youtubei/v1/player"], handler.Requests.Order(StringComparer.Ordinal));

        var target = Assert.IsType<VideoDestination>(cards.Items[^1].Destination);
        Assert.Equal("TlB_eWDSMt4", (await target.GetVideoAsync()).Id.Value);
        Assert.Equal(2, handler.Requests.Count(path => path == "/youtubei/v1/player"));
        Assert.Equal(2, handler.Requests.Count(path => path == "/youtubei/v1/next"));
        client.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { _ = target.GetVideoAsync(); });
    }

    private static VideoInteractivity Parse(string json, bool watchNext = false)
    {
        using var document = JsonDocument.Parse(json);
        return VideoInteractivityParser.Parse(document.RootElement, watchNext);
    }

    private sealed class InteractiveHandler : HttpMessageHandler
    {
        internal ConcurrentBag<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add(path);
            if (path == "/") return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CLIENT_VERSION\":\"test-version\"</html>")
            };
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var source = body.RootElement.GetProperty("videoId").GetString() == "eyZEqSPeMwg";
            var json = path switch
            {
                "/youtubei/v1/player" => source ? Player : """{"videoDetails":{"videoId":"TlB_eWDSMt4","title":"Linked video"}}""",
                "/youtubei/v1/next" => source ? Watch : "{}",
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
