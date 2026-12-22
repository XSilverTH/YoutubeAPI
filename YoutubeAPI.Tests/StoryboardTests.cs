using System.Net;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class StoryboardTests
{
    private static readonly VideoId Id = VideoId.Parse("abcdefghijk");

    // The three-level player format documented by Invidious and captured in plugin.video.youtube's
    // seekpreview fixtures for a 5:43:54 video. ID and signatures are redacted.
    private const string PlayerResponse = """
        {
          "playabilityStatus": { "status": "OK" },
          "videoDetails": { "videoId": "abcdefghijk", "lengthSeconds": "20634", "title": "Fixture" },
          "storyboards": {
            "playerStoryboardSpecRenderer": {
              "spec": "https://i.ytimg.com/sb/abcdefghijk/storyboard3_L$L/$N.jpg?sqp=-oaymwE|48#27#100#10#10#0#default#rs$A|80#45#2065#10#10#10000#M$M#rs$B|160#90#2065#5#5#10000#M$M#rs$Mopaque"
            }
          }
        }
        """;

    [Fact]
    public void ParsesPlayerLevelsAndExpandsOriginalSheetUrls()
    {
        using var session = new InnerTubeSession();
        var manifest = Parse(PlayerResponse, session);
        Assert.Equal(TimeSpan.FromSeconds(20634), manifest.Duration);
        Assert.Equal(new[] { (48, 27), (80, 45), (160, 90) }, manifest.Levels.Select(level => (level.Width, level.Height)));
        Assert.Equal([1, 21, 83], manifest.Levels.Select(level => level.SheetCount));
        var overview = manifest.Levels[0];
        Assert.Equal(0, overview.IntervalMilliseconds);
        Assert.Equal(TimeSpan.FromMilliseconds(206340), overview.FrameInterval);
        Assert.Equal("https://i.ytimg.com/sb/abcdefghijk/storyboard3_L0/default.jpg?sqp=-oaymwE&sigh=rs$A", overview.GetSheet(0).Url.AbsoluteUri);
        var largest = Assert.IsType<Storyboard>(manifest.GetBestLevel());
        Assert.Equal(2, largest.Level);
        Assert.Equal(TimeSpan.FromSeconds(10), largest.FrameInterval);
        Assert.Equal("https://i.ytimg.com/sb/abcdefghijk/storyboard3_L2/M82.jpg?sqp=-oaymwE&sigh=rs$Mopaque", largest.GetSheet(82).Url.AbsoluteUri);
        Assert.Equal(1, manifest.GetBestLevel(maxHeight: 45)?.Level);
        Assert.Equal(0, manifest.GetBestLevel(maxWidth: 60, maxHeight: 90)?.Level);
        Assert.Null(manifest.GetBestLevel(maxWidth: 47));
        Assert.Null(manifest.GetLevel(3));
    }

    [Fact]
    public void ResolvesFrameBoundariesAndNeverEnumeratesPaddingOnFinalSheet()
    {
        using var session = new InnerTubeSession();
        var manifest = Parse(PlayerResponse, session);
        var level = manifest.GetLevel(2)!;
        var boundary = TimeSpan.FromSeconds(250);
        Assert.Null(manifest.GetFrameAt(TimeSpan.FromTicks(-1)));
        Assert.Equal(0, manifest.GetFrameAt(TimeSpan.Zero)?.Index);
        var before = level.GetFrameAt(boundary - TimeSpan.FromTicks(1))!.Value;
        Assert.Equal((24, 0, 640, 360), (before.Index, before.Sheet.Index, before.X, before.Y));
        var at = level.GetFrameAt(boundary)!.Value;
        Assert.Equal((25, 1, 0, 0), (at.Index, at.Sheet.Index, at.X, at.Y));
        var after = level.GetFrameAt(TimeSpan.FromSeconds(260))!.Value;
        Assert.Equal((26, 1, 160, 0), (after.Index, after.Sheet.Index, after.X, after.Y));
        var final = level.GetFrameAt(manifest.Duration!.Value)!.Value;
        Assert.Equal((2063, 82, 480, 180), (final.Index, final.Sheet.Index, final.X, final.Y));
        Assert.Equal(TimeSpan.FromSeconds(20630), final.Timestamp);
        Assert.Equal(TimeSpan.FromSeconds(20640), level.GetFrame(2064).Timestamp);
        Assert.Null(level.GetFrameAt(manifest.Duration.Value + TimeSpan.FromTicks(1)));
        Assert.Equal((2050, 15), (final.Sheet.FirstFrameIndex, final.Sheet.FrameCount));
        Assert.Equal(2065, level.Frames.Count());
        Assert.Equal(82, level.Sheets.Last().Index);
        Assert.Throws<ArgumentOutOfRangeException>(() => level.GetFrame(2065));
        Assert.Throws<ArgumentOutOfRangeException>(() => level.GetSheet(83));
    }

    [Fact]
    public void InferredIntervalPreservesFractionalTickBoundaries()
    {
        const string response = """
            {"videoDetails":{"lengthSeconds":"1"},"storyboards":{"playerStoryboardSpecRenderer":{"spec":"/sb/abc/$N.jpg|8#4#3#3#1#0#default#s"}}}
            """;
        using var session = new InnerTubeSession();
        var level = Parse(response, session).Levels[0];
        var start = TimeSpan.FromTicks(3333334);
        Assert.Equal(start, level.GetFrame(1).Timestamp);
        Assert.Equal(0, level.GetFrameAt(start - TimeSpan.FromTicks(1))?.Index);
        Assert.Equal(1, level.GetFrameAt(start)?.Index);
        Assert.Equal(2, level.GetFrameAt(TimeSpan.FromSeconds(1))?.Index);
    }

    [Fact]
    public void HandlesIrregularLevelsAndUnknownTimingWithoutRenumbering()
    {
        const string response = """
            {"storyboards":{"playerStoryboardSpecRenderer":{"spec":"//i9.ytimg.com/sb/abc/L$L/$N.webp?expire=1900000000&sigh=old|not-a-level|96#160#9#2#3#0#sheet-$M#rs$abc|80#45#6#3#1#1500#img-$M#rs$def"}}}
            """;
        using var session = new InnerTubeSession();
        var manifest = Parse(response, session);
        Assert.Null(manifest.Duration);
        Assert.Equal([1, 2], manifest.Levels.Select(level => level.Level));
        var level = manifest.GetBestLevel()!;
        Assert.Equal((2, 3, 2), (level.Columns, level.Rows, level.SheetCount));
        Assert.Null(level.FrameInterval);
        Assert.Null(level.GetFrame(8).Timestamp);
        Assert.Null(level.GetFrameAt(TimeSpan.FromSeconds(1)));
        var frame = manifest.GetFrameAt(TimeSpan.FromSeconds(1.5))!.Value;
        Assert.Equal((1, 80, 45), (frame.Index, frame.Width, frame.Height));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1900000000), level.ExpiresAt);
        Assert.Equal("https://i9.ytimg.com/sb/abc/L1/sheet-1.webp?expire=1900000000&sigh=rs$abc", level.GetSheet(1).Url.AbsoluteUri);
    }

    [Fact]
    public void DistinguishesLiveAndStaticFromAnimatedHoverThumbnails()
    {
        const string response = """
            {
              "storyboards": {"playerLiveStoryboardSpecRenderer":{"spec":"https://i.ytimg.com/sb/abcdefghijk/storyboard_live_120/$M.jpg#106#60#3#3"}},
              "movingThumbnailRenderer": {"movingThumbnailDetails":{"thumbnails":[{"url":"https://i.ytimg.com/an_webp/abcdefghijk/mqdefault_6s.webp"}]}}
            }
            """;
        using var session = new InnerTubeSession();
        var manifest = Parse(response, session);
        var live = Assert.IsType<LiveStoryboard>(manifest.Live);
        Assert.Equal((106, 60, 3, 3), (live.Width, live.Height, live.Columns, live.Rows));
        Assert.EndsWith("/$M.jpg", live.UrlTemplate);
        Assert.Empty(manifest.Levels);
        Assert.Null(manifest.GetFrameAt(TimeSpan.Zero));
        Assert.Empty(Parse("{\"playabilityStatus\":{\"status\":\"OK\"}}", session).Levels);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"storyboards\":[]}")]
    [InlineData("{\"storyboards\":{\"playerStoryboardSpecRenderer\":{\"spec\":2}}}")]
    [InlineData("{\"storyboards\":{\"playerStoryboardSpecRenderer\":{\"spec\":\"https://i.ytimg.com.example/sb/$N.jpg|80#45#1#1#1#0#default#s\"}}}")]
    [InlineData("{\"storyboards\":{\"playerStoryboardSpecRenderer\":{\"spec\":\"https://i.ytimg.com/sb/$N.jpg|80#45#9#1#1#0#default#s\"}}}")]
    [InlineData("{\"storyboards\":{\"playerStoryboardSpecRenderer\":{\"spec\":\"https://i.ytimg.com/sb/$N.jpg|80#45#1#2147483647#2147483647#0#default#s\"}}}")]
    public void RejectsMalformedManifest(string response)
    {
        using var session = new InnerTubeSession();
        if (response == "{")
            Assert.ThrowsAny<JsonException>(() => Parse(response, session));
        else
            Assert.Throws<YouTubeProtocolException>(() => Parse(response, session));
    }

    [Fact]
    public async Task AttachedAndClientApisReusePlayerResponseWithoutLoadingAnySheets()
    {
        var handler = new PlayerTransport();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);
        var video = await client.Videos.GetAsync(Id);
        var attached = await video.GetStoryboardManifestAsync();
        var typed = await client.Videos.GetStoryboardManifestAsync(Id);
        var fromUrl = await client.Videos.GetStoryboardManifestAsync("https://youtu.be/abcdefghijk");
        Assert.Equal(Id, fromUrl.VideoId);
        Assert.Equal(attached.GetFrameAt(TimeSpan.FromSeconds(15))!.Value.Sheet.Url, typed.GetFrameAt(TimeSpan.FromSeconds(15))!.Value.Sheet.Url);
        Assert.Equal(3, fromUrl.Levels.Count);
        Assert.Equal(1, handler.PlayerRequests);
    }

    [Fact]
    public async Task FindsStoryboardsInInitialWatchPlayerResponseWhenEndpointOmitsThem()
    {
        var watchPlayer = PlayerResponse.Replace("\"Fixture\"", """ "string with \" and } characters" """, StringComparison.Ordinal);
        var transport = new PlayerTransport(
            player: _ => """{"playabilityStatus":{"status":"OK"},"videoDetails":{"lengthSeconds":"20634"}}""",
            watch: $"<script>var ytInitialPlayerResponse = {watchPlayer}; anotherFunction();</script>");
        using var http = new HttpClient(transport);
        using var client = new YouTubeClient(http);
        var manifest = await client.Videos.GetStoryboardManifestAsync(Id);
        Assert.Equal(2, manifest.GetBestLevel()?.Level);
        Assert.Equal(1, transport.WatchRequests);
    }

    [Fact]
    public async Task VideoWithNoStoryboardsReturnsEmptyManifest()
    {
        var transport = new PlayerTransport(player: _ => """{"playabilityStatus":{"status":"OK"}}""", watch: "<html></html>");
        using var http = new HttpClient(transport);
        using var client = new YouTubeClient(http);
        var manifest = await client.Videos.GetStoryboardManifestAsync(Id);
        Assert.Empty(manifest.Levels);
        Assert.Null(manifest.GetFrameAt(TimeSpan.Zero));
    }

    [Fact]
    public async Task ReacquiringManifestAfterRejectedSheetRequestsFreshPlayerUrls()
    {
        var transport = new PlayerTransport(player: request => request == 1
            ? PlayerResponse : PlayerResponse.Replace("rs$A", "rs$NEW", StringComparison.Ordinal),
            sheet: uri => uri.Query.Contains("rs$NEW", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([42]) }
                : new HttpResponseMessage(HttpStatusCode.Forbidden));
        using var http = new HttpClient(transport);
        using var client = new YouTubeClient(http);
        using var stream = new MemoryStream();

        var expired = await client.Videos.GetStoryboardManifestAsync(Id);
        await Assert.ThrowsAsync<ResourceUnavailableException>(() => expired.Levels[0].GetSheet(0).DownloadAsync(stream));
        var refreshed = await client.Videos.GetStoryboardManifestAsync(Id);
        await refreshed.Levels[0].GetSheet(0).DownloadAsync(stream);
        Assert.Equal(new byte[] { 42 }, stream.ToArray());
        Assert.Equal(2, transport.PlayerRequests);
    }

    private static StoryboardManifest Parse(string json, InnerTubeSession session)
    {
        using var doc = JsonDocument.Parse(json);
        return StoryboardParser.Parse(Id, doc.RootElement, new StoryboardAssets(session));
    }

    private sealed class PlayerTransport(Func<int, string>? player = null, string? watch = null,
        Func<Uri, HttpResponseMessage>? sheet = null) : HttpMessageHandler
    {
        public int PlayerRequests { get; private set; }
        public int WatchRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (sheet is not null && uri.Host == "i.ytimg.com")
                return Task.FromResult(sheet(uri));
            Assert.Equal("www.youtube.com", uri.Host);
            var response = uri.AbsolutePath switch
            {
                "/" => "<html></html>",
                "/youtubei/v1/player" => PlayerResponseForRequest(),
                "/youtubei/v1/next" => "{}",
                "/watch" => WatchResponse(),
                _ => throw new InvalidOperationException($"Unexpected request: {uri}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response) });
        }

        private string PlayerResponseForRequest()
        {
            PlayerRequests++;
            return player?.Invoke(PlayerRequests) ?? PlayerResponse;
        }

        private string WatchResponse()
        {
            WatchRequests++;
            return watch ?? throw new InvalidOperationException("The watch-page fallback was not expected.");
        }
    }
}
