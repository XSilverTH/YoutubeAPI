using System.Globalization;
using System.Net;
using System.Text;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Live;

public sealed class LiveManifestAndUpdatesTests
{
    private const string SampleVideoId = "jfKfPfyJRdk";

    [Fact]
    public void HlsMasterAndMediaPlaylistParsersExtractVariantsAudiosAndSegments()
    {
        const string master = """
            #EXTM3U
            #EXT-X-INDEPENDENT-SEGMENTS
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio-aac",NAME="English",LANGUAGE="en",DEFAULT=YES,URI="https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/234/index.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=4500000,RESOLUTION=1920x1080,FRAME-RATE=60.000,CODECS="avc1.64002a,mp4a.40.2"
            https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/301/index.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=2200000,RESOLUTION=1280x720,FRAME-RATE=30.000,CODECS="avc1.4d401f,mp4a.40.2"
            https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/95/index.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=3000000,RESOLUTION=1920x1080,FRAME-RATE=30.000,CODECS="avc1.640028",AUDIO="audio-aac"
            relative/itag/299/index.m3u8
            """;

        var masterUri = new Uri("https://manifest.googlevideo.com/api/manifest/hls_variant/master.m3u8");
        var (videos, audios) = LiveManifestParser.ParseHlsMaster(master, masterUri);

        Assert.Equal(3, videos.Count);
        var v1080p60 = videos[0];
        Assert.Equal(301, v1080p60.Itag);
        Assert.Equal(1920, v1080p60.Width);
        Assert.Equal(1080, v1080p60.Height);
        Assert.Equal(60.0, v1080p60.Framerate);
        Assert.Equal("1080p60", v1080p60.QualityLabel);
        Assert.Equal("avc1.64002a", v1080p60.VideoCodec);
        Assert.Equal("mp4a.40.2", v1080p60.AudioCodec);
        Assert.True(v1080p60.IsMuxed);

        Assert.False(videos[2].IsMuxed);
        Assert.Equal("audio-aac", videos[2].AudioGroupId);
        Assert.Equal(299, videos[2].Itag);

        var audio = Assert.Single(audios);
        Assert.Equal(234, audio.Itag);
        Assert.Equal("en", audio.Language);
        Assert.True(audio.IsDefault);

        const string media = """
            #EXTM3U
            #EXT-X-VERSION:7
            #EXT-X-TARGETDURATION:2
            #EXT-X-MEDIA-SEQUENCE:100
            #EXT-X-MAP:URI="init.mp4"
            #EXT-X-PROGRAM-DATE-TIME:2026-08-19T12:00:00.000Z
            #EXTINF:2.000,
            seg_100.m4s
            #EXT-X-DISCONTINUITY
            #EXTINF:2.500,
            seg_101.m4s
            #EXT-X-ENDLIST
            """;

        var mediaUri = new Uri("https://manifest.googlevideo.com/live/index.m3u8");
        var playlist = LiveManifestParser.ParseHlsMediaPlaylist(media, mediaUri);

        Assert.Equal(100, playlist.MediaSequence);
        Assert.Equal(TimeSpan.FromSeconds(2), playlist.TargetDuration);
        Assert.True(playlist.IsEnded);
        Assert.Equal(new Uri("https://manifest.googlevideo.com/live/init.mp4"), playlist.InitializationSegmentUrl);
        Assert.Equal(2, playlist.Segments.Count);
        Assert.Equal(100, playlist.Segments[0].Sequence);
        Assert.Equal(DateTimeOffset.Parse("2026-08-19T12:00:00Z", CultureInfo.InvariantCulture), playlist.Segments[0].ProgramDateTime);
        Assert.True(playlist.Segments[1].IsDiscontinuity);
        Assert.Equal(TimeSpan.FromSeconds(4.5), playlist.TotalDuration);
    }

    [Fact]
    public void DashMpdParserExtractsVariantsAndDvrWindow()
    {
        const string mpd = """
            <?xml version="1.0" encoding="UTF-8"?>
            <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="dynamic" timeShiftBufferDepth="PT4H0M0S" maxSegmentDuration="PT2S">
              <Period>
                <AdaptationSet mimeType="video/mp4">
                  <Representation id="299" codecs="avc1.64002a" width="1920" height="1080" frameRate="60/1" bandwidth="5000000">
                    <BaseURL>https://rr1.googlevideo.com/videoplayback?itag=299</BaseURL>
                  </Representation>
                </AdaptationSet>
                <AdaptationSet mimeType="audio/webm" lang="en">
                  <Representation id="251" codecs="opus" bandwidth="128000">
                    <BaseURL>https://rr1.googlevideo.com/videoplayback?itag=251</BaseURL>
                  </Representation>
                </AdaptationSet>
              </Period>
            </MPD>
            """;

        var (videos, audios, dvr, segDur) = LiveManifestParser.ParseDashMpd(
            mpd, new Uri("https://manifest.googlevideo.com/api/manifest/dash/manifest.mpd"));

        Assert.Equal(TimeSpan.FromHours(4), dvr);
        Assert.Equal(TimeSpan.FromSeconds(2), segDur);
        var video = Assert.Single(videos);
        Assert.Equal(299, video.Itag);
        Assert.Equal(LiveStreamProtocol.Dash, video.Protocol);
        Assert.Equal("1080p60", video.QualityLabel);
        Assert.False(video.IsMuxed);

        var audio = Assert.Single(audios);
        Assert.Equal(251, audio.Itag);
        Assert.Equal("opus", audio.AudioCodec);
        Assert.Equal("en", audio.Language);
    }

    [Fact]
    public async Task WatchMetadataUpdatesStreamsViewersLikesAndStopsWhenBroadcastEnds()
    {
        var call = 0;
        var update1 = """
            {
              "continuation": { "timedContinuationData": { "continuation": "UM_NEXT", "timeoutMs": 1 } },
              "actions": [
                { "updateViewershipAction": { "viewCount": { "videoViewCountRenderer": { "isLive": true, "originalViewCount": "5120", "viewCount": { "simpleText": "5,120 watching now" } } } } },
                { "updateTitleAction": { "title": { "runs": [{ "text": "Live Coding Session" }] } } },
                { "updateToggleButtonTextAction": { "buttonId": "LIKE_BUTTON", "defaultText": { "simpleText": "420" } } }
              ]
            }
            """;
        var update2 = """
            {
              "actions": [
                { "updateViewershipAction": { "viewCount": { "videoViewCountRenderer": { "isLive": false, "originalViewCount": "5200", "viewCount": { "simpleText": "5,200 views" } } } } }
              ]
            }
            """;

        var fakeTime = new FastForwardTimeProvider();
        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/updated_metadata", StringComparison.Ordinal))
                return Json(Interlocked.Increment(ref call) == 1 ? update1 : update2);
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { TimeProvider = fakeTime });

        var updates = new List<LiveMetadataUpdate>();
        await foreach (var u in client.Live.WatchMetadataUpdatesAsync(SampleVideoId))
            updates.Add(u);

        Assert.Equal(2, updates.Count);
        Assert.Equal(5120, updates[0].ConcurrentViewers);
        Assert.Equal(420, updates[0].LikeCount);
        Assert.Equal("Live Coding Session", updates[0].Title);
        Assert.True(updates[0].IsLive);
        Assert.False(updates[1].IsLive);
    }

    [Fact]
    public async Task WaitUntilLiveAsyncPollsUntilTransitionToLive()
    {
        var playerCalls = 0;
        var upcomingJson = """
            {
              "playabilityStatus": {
                "status": "LIVE_STREAM_OFFLINE",
                "liveStreamability": { "liveStreamabilityRenderer": { "pollDelayMs": "100" } }
              },
              "videoDetails": { "videoId": "jfKfPfyJRdk", "title": "Soon", "isUpcoming": true }
            }
            """;
        var liveJson = """
            {
              "playabilityStatus": { "status": "OK" },
              "videoDetails": { "videoId": "jfKfPfyJRdk", "title": "Now Live!", "isLive": true, "isLiveContent": true }
            }
            """;

        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/player", StringComparison.Ordinal))
                return Json(Interlocked.Increment(ref playerCalls) == 1 ? upcomingJson : liveJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/next", StringComparison.Ordinal))
                return Json("{}");
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var observed = new List<LiveBroadcastState>();
        var progress = new SyncProgress<LiveStatusSnapshot>(s => observed.Add(s.State));

        var finalStatus = await client.Live.WaitUntilLiveAsync(SampleVideoId, new WaitUntilLiveOptions
        {
            PollInterval = TimeSpan.FromMilliseconds(10),
            Progress = progress
        });

        Assert.Equal(LiveBroadcastState.Live, finalStatus.State);
        Assert.Equal([LiveBroadcastState.Upcoming, LiveBroadcastState.Live], observed);
    }

    [Fact]
    public async Task WaitUntilLiveAsyncThrowsWhenBroadcastHasEnded()
    {
        var endedJson = """
            {
              "playabilityStatus": { "status": "OK" },
              "videoDetails": { "videoId": "jfKfPfyJRdk", "title": "Ended", "isLiveContent": true, "lengthSeconds": "100" }
            }
            """;

        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/player", StringComparison.Ordinal)) return Json(endedJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/next", StringComparison.Ordinal)) return Json("{}");
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        await Assert.ThrowsAsync<ResourceUnavailableException>(() =>
            client.Live.WaitUntilLiveAsync(SampleVideoId));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage BootstrapHtml() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("""{"INNERTUBE_API_KEY":"TEST_KEY","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""", Encoding.UTF8, "text/html")
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    private sealed class FastForwardTimeProvider : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            return base.CreateTimer(callback, state, TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan);
        }
    }
}
