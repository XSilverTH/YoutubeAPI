using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Downloads;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Live;

public sealed class LiveDownloadTests
{
    private const string SampleVideoId = "jfKfPfyJRdk";

    [Fact]
    public async Task LiveHlsRecordingDownloadsFromStartWritesChatSidecarAndRespectsMaxDuration()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ytapi-live-dl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            const string hlsMasterUrl = "https://manifest.googlevideo.com/api/manifest/hls_variant/playlist_type/DVR/master.m3u8";
            const string hlsMediaUrl = "https://manifest.googlevideo.com/api/manifest/hls_playlist/itag/95/index.m3u8";

            var playerJson = $$"""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": {
                    "videoId": "jfKfPfyJRdk",
                    "title": "Test Live Recording",
                    "channelId": "UCSJ4gkVC6NrvII8umztf0Ow",
                    "author": "TestChannel",
                    "isLive": true,
                    "isLiveContent": true,
                    "isLiveDvrEnabled": true
                  },
                  "streamingData": {
                    "hlsManifestUrl": "{{hlsMasterUrl}}",
                    "expiresInSeconds": "21600"
                  }
                }
                """;

            var nextJson = """
                {
                  "contents": {
                    "twoColumnWatchNextResults": {
                      "conversationBar": {
                        "liveChatRenderer": {
                          "continuations": [{ "reloadContinuationData": { "continuation": "CHAT_TOK" } }]
                        }
                      }
                    }
                  }
                }
                """;

            var chatJson = """
                {
                  "continuationContents": {
                    "liveChatContinuation": {
                      "continuations": [],
                      "actions": [
                        { "addChatItemAction": { "item": { "liveChatTextMessageRenderer": { "id": "c1", "authorName": { "simpleText": "Viewer" }, "message": { "runs": [{ "text": "Saved in archive!" }] } } } } }
                      ]
                    }
                  }
                }
                """;

            var masterM3u8 = $"""
                #EXTM3U
                #EXT-X-STREAM-INF:BANDWIDTH=2000000,RESOLUTION=1280x720,FRAME-RATE=30,CODECS="avc1.4d401f,mp4a.40.2"
                {hlsMediaUrl}
                """;

            var mediaM3u8 = """
                #EXTM3U
                #EXT-X-TARGETDURATION:2
                #EXT-X-MEDIA-SEQUENCE:10
                #EXTINF:2.0,
                https://rr1.googlevideo.com/seg10.ts
                #EXTINF:2.0,
                https://rr1.googlevideo.com/seg11.ts
                #EXTINF:2.0,
                https://rr1.googlevideo.com/seg12.ts
                #EXTINF:2.0,
                https://rr1.googlevideo.com/seg13.ts
                #EXT-X-ENDLIST
                """;

            using var http = new HttpClient(new StubHandler(req =>
            {
                var uri = req.RequestUri!.AbsoluteUri;
                if (uri.Contains("/player", StringComparison.Ordinal)) return Json(playerJson);
                if (uri.Contains("/next", StringComparison.Ordinal)) return Json(nextJson);
                if (uri.Contains("/live_chat/get_live_chat", StringComparison.Ordinal)) return Json(chatJson);
                if (uri == hlsMasterUrl) return Text(masterM3u8);
                if (uri == hlsMediaUrl) return Text(mediaM3u8);
                if (uri.EndsWith("seg10.ts", StringComparison.Ordinal)) return Bytes("SEG10|"u8.ToArray());
                if (uri.EndsWith("seg11.ts", StringComparison.Ordinal)) return Bytes("SEG11|"u8.ToArray());
                if (uri.EndsWith("seg12.ts", StringComparison.Ordinal)) return Bytes("SEG12|"u8.ToArray());
                if (uri.EndsWith("seg13.ts", StringComparison.Ordinal)) return Bytes("SEG13|"u8.ToArray());
                return BootstrapHtml();
            }));

            // Force no-ffmpeg path using a private PATH? No, pass FfmpegPath = null and test LiveDownloadPipeline directly,
            // OR run through DownloadsClient with a fake PATH? Even cleaner: test with empty PATH/ffmpeg absent OR real ffmpeg!
            // Let's test LiveDownloadPipeline directly with ffmpegPath: null so we verify raw MPEG-TS byte concatenation deterministically!
            using var client = new YouTubeClient(http);
            var pipeline = new LiveDownloadPipeline(http, client.Live, TimeProvider.System);
            var video = await client.Videos.GetAsync(SampleVideoId);
            var outTemplate = Path.Combine(tempDir, "%(title)s.%(ext)s");
            var options = new DownloadOptions
            {
                OutputTemplate = outTemplate,
                Live = new LiveDownloadOptions
                {
                    FromStart = true,
                    MaxDuration = TimeSpan.FromSeconds(4),
                    WriteLiveChat = true,
                    LiveChatMode = LiveChatMode.TopChat
                }
            };

            var observedDurations = new List<TimeSpan>();
            var job = new DownloadJob(VideoId.Parse(SampleVideoId), (j, ct) =>
                pipeline.RecordAsync(
                    j,
                    video,
                    options,
                    ffmpegPath: null,
                    (_, _, _) => Task.FromResult<string?>(null),
                    (path, _) => (path, null, false),
                    (_, _, _) => Task.CompletedTask,
                    ct));
            job.ProgressChanged += p =>
            {
                if (p.RecordedDuration is { } d) observedDurations.Add(d);
            };

            await job.StartAsync();
            var result = await job.WaitAsync();

            Assert.False(result.Skipped);
            Assert.EndsWith(".ts", result.Path);
            Assert.True(File.Exists(result.Path));

            // FromStart = true + MaxDuration = 4s should capture seg10 (2s) + seg11 (2s) and stop cleanly before seg12!
            var recordedContent = await File.ReadAllTextAsync(result.Path);
            Assert.Equal("SEG10|SEG11|", recordedContent);
            Assert.Contains(TimeSpan.FromSeconds(4), observedDurations);

            // Live chat sidecar should be published alongside the recording!
            var chatSidecar = Assert.Single(result.Sidecars, s => s.EndsWith(".live_chat.ndjson", StringComparison.Ordinal));
            var chatLines = await File.ReadAllLinesAsync(chatSidecar);
            var line = Assert.Single(chatLines);
            Assert.Contains("Saved in archive!", line);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ArchiveLiveChatAsyncWritesNdjsonFile()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ytapi-chat-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var nextJson = """
                {
                  "contents": {
                    "twoColumnWatchNextResults": {
                      "conversationBar": {
                        "liveChatRenderer": {
                          "isReplay": true,
                          "continuations": [{ "reloadContinuationData": { "continuation": "R_TOK" } }]
                        }
                      }
                    }
                  }
                }
                """;
            var replayJson = """
                {
                  "continuationContents": {
                    "liveChatContinuation": {
                      "continuations": [],
                      "actions": [
                        {
                          "replayChatItemAction": {
                            "videoOffsetTimeMsec": "5000",
                            "actions": [
                              { "addChatItemAction": { "item": { "liveChatTextMessageRenderer": { "id": "x1", "authorName": { "simpleText": "Alice" }, "message": { "runs": [{ "text": "Archived replay line" }] } } } } }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
                """;

            using var http = new HttpClient(new StubHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                if (path.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
                if (path.EndsWith("/live_chat/get_live_chat_replay", StringComparison.Ordinal)) return Json(replayJson);
                return BootstrapHtml();
            }));
            using var client = new YouTubeClient(http);

            var dest = Path.Combine(tempDir, "chat.ndjson");
            var written = await client.Downloads.ArchiveLiveChatAsync(SampleVideoId, dest);

            Assert.Equal(Path.GetFullPath(dest), written);
            var lines = await File.ReadAllLinesAsync(written);
            var evt = JsonSerializer.Deserialize(Assert.Single(lines), LiveChatArchive.LiveChatArchiveJsonContext.Default.LiveChatEvent);
            var text = Assert.IsType<LiveChatTextMessage>(evt);
            Assert.Equal("Alice", text.Author.Name);
            Assert.Equal("Archived replay line", text.Message);
            Assert.Equal(TimeSpan.FromSeconds(5), text.VideoOffset);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadUpcomingStreamThrowsClearMessageUnlessWaitForLiveEnabled()
    {
        var upcomingPlayer = """
            {
              "playabilityStatus": { "status": "LIVE_STREAM_OFFLINE", "reason": "Live in 1 hour" },
              "videoDetails": { "videoId": "jfKfPfyJRdk", "title": "Upcoming", "isUpcoming": true }
            }
            """;

        using var http = new HttpClient(new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/player", StringComparison.Ordinal)) return Json(upcomingPlayer);
            if (req.RequestUri.AbsolutePath.EndsWith("/next", StringComparison.Ordinal)) return Json("{}");
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var ex = await Assert.ThrowsAsync<ResourceUnavailableException>(() =>
            client.Downloads.DownloadAsync(SampleVideoId));
        Assert.Contains("WaitForLive", ex.Message);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/vnd.apple.mpegurl")
    };

    private static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes)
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
}
