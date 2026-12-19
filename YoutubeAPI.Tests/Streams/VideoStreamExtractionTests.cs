using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Clients;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Streams;

public class VideoStreamExtractionTests
{
    private static readonly VideoId TestVideoId = VideoId.Parse("dQw4w9WgXcQ");

    [Fact]
    public async Task GetStreamManifestAsyncStandardVideoExtractsStreamsCaptionsDefaultAudioAndExpiry()
    {
        var handler = new StubPlayerHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/youtubei/v1/player")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var reqDoc = JsonDocument.Parse(body);
                var clientName = reqDoc.RootElement.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString();
                Assert.Equal("VISIONOS", clientName);
                Assert.False(request.Headers.Contains("Cookie"));
                Assert.False(request.Headers.Contains("Authorization"));

                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": {
                    "videoId": "dQw4w9WgXcQ",
                    "lengthSeconds": "212",
                    "isLive": false
                  },
                  "streamingData": {
                    "expiresInSeconds": "21540",
                    "formats": [
                      {
                        "itag": 18,
                        "url": "https://rr1.googlevideo.com/videoplayback?itag=18&expire=1800000500",
                        "mimeType": "video/mp4; codecs=\"avc1.42001E, mp4a.40.2\"",
                        "bitrate": 500000,
                        "width": 640,
                        "height": 360,
                        "fps": 30,
                        "qualityLabel": "360p",
                        "audioSampleRate": "44100",
                        "audioChannels": 2,
                        "audioQuality": "AUDIO_QUALITY_LOW"
                      }
                    ],
                    "adaptiveFormats": [
                      {
                        "itag": 137,
                        "url": "https://rr1.googlevideo.com/videoplayback?itag=137&expire=1800000100",
                        "mimeType": "video/mp4; codecs=\"avc1.640028\"",
                        "bitrate": 4000000,
                        "contentLength": "50000000",
                        "width": 1920,
                        "height": 1080,
                        "fps": 60,
                        "qualityLabel": "1080p60"
                      },
                      {
                        "itag": 251,
                        "url": "https://rr1.googlevideo.com/videoplayback?itag=251&lang=es&expire=1800000200",
                        "mimeType": "audio/webm; codecs=\"opus\"",
                        "bitrate": 192000,
                        "audioSampleRate": "48000",
                        "audioChannels": 2,
                        "audioQuality": "AUDIO_QUALITY_MEDIUM",
                        "isAutoDubbed": true,
                        "audioTrack": {
                          "displayName": "Spanish",
                          "id": "es.3",
                          "audioIsDefault": false
                        }
                      },
                      {
                        "itag": 251,
                        "url": "https://rr1.googlevideo.com/videoplayback?itag=251&lang=en&expire=1800000300",
                        "mimeType": "audio/webm; codecs=\"opus\"",
                        "bitrate": 160000,
                        "audioSampleRate": "48000",
                        "audioChannels": 2,
                        "audioQuality": "AUDIO_QUALITY_MEDIUM",
                        "audioTrack": {
                          "displayName": "English original",
                          "id": "en.4",
                          "audioIsDefault": true
                        }
                      }
                    ]
                  },
                  "captions": {
                    "playerCaptionsTracklistRenderer": {
                      "captionTracks": [
                        {
                          "baseUrl": "https://www.youtube.com/api/timedtext?v=dQw4w9WgXcQ&lang=en",
                          "name": { "simpleText": "English" },
                          "vssId": ".en",
                          "languageCode": "en"
                        },
                        {
                          "baseUrl": "https://www.youtube.com/api/timedtext?v=dQw4w9WgXcQ&lang=fr&fmt=srv3",
                          "name": { "runs": [ { "text": "French (auto-generated)" } ] },
                          "vssId": "a.fr",
                          "languageCode": "fr",
                          "kind": "asr"
                        }
                      ]
                    }
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);

        Assert.False(manifest.IsLive);
        Assert.Equal(TimeSpan.FromSeconds(212), manifest.Duration);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800000100), manifest.ExpiresAt);
        Assert.Equal(InnerTubeClientContext.VisionOs.UserAgent, manifest.UserAgent);
        Assert.Equal("VISIONOS", manifest.ClientProfile);
        Assert.False(manifest.UsedExperimentalFastStartup);

        Assert.Single(manifest.MuxedStreams);
        Assert.Equal("avc1.42001E", manifest.MuxedStreams[0].VideoCodec);
        Assert.Equal("mp4a.40.2", manifest.MuxedStreams[0].AudioCodec);

        Assert.Single(manifest.VideoOnlyStreams);
        Assert.Equal(1080, manifest.VideoOnlyStreams[0].Height);
        Assert.Equal(60, manifest.VideoOnlyStreams[0].Framerate);
        Assert.Equal(50000000, manifest.VideoOnlyStreams[0].ContentLength);

        Assert.Equal(2, manifest.AudioOnlyStreams.Count);
        var bestAudio = manifest.GetBestAudioStream();
        Assert.NotNull(bestAudio);
        Assert.True(bestAudio.IsDefault);
        Assert.Equal("en", bestAudio.AudioLanguage);
        Assert.Contains("lang=en", bestAudio.Url);

        Assert.Equal(2, manifest.ClosedCaptions.Count);
        Assert.Equal("https://www.youtube.com/api/timedtext?v=dQw4w9WgXcQ&lang=en&fmt=vtt", manifest.ClosedCaptions[0].Url);
        Assert.False(manifest.ClosedCaptions[0].IsAutoGenerated);
        Assert.Equal("https://www.youtube.com/api/timedtext?v=dQw4w9WgXcQ&lang=fr&fmt=vtt", manifest.ClosedCaptions[1].Url);
        Assert.True(manifest.ClosedCaptions[1].IsAutoGenerated);
    }

    [Fact]
    public async Task GetStreamManifestAsyncFallsBackToWebAndDeciphersSignatureAndNToken()
    {
        const string playerJs = """
            var ab = {
                xy: function(a, b) { var c = a[0]; a[0] = a[b % a.length]; a[b % a.length] = c },
                yz: function(a, b) { a.splice(0, b) },
                zx: function(a) { a.reverse() }
            };
            var sigFunc = function(a) {
                a = a.split("");
                ab.zx(a, 0);
                ab.yz(a, 2);
                ab.xy(a, 3);
                return a.join("");
            };
            var signatureTimestamp = 19999;
            var _yt_player = {};
            (function(g) {
                var window = this;
                var om = function(a, b, c) {
                    a = new g.kP(a, !0);
                    a.set("alr", "yes");
                    return a;
                };
                g.kP = function(u, b) {
                    this.params = {};
                    this.set = function(k, v) { this.params[k] = v; };
                    this.get = function(k) { return this.params[k]; };
                    this.transform = function() {
                        if (this.params["s"]) this.params["s"] = sigFunc(this.params["s"]);
                        if (this.params["n"]) this.params["n"] = "solved_" + this.params["n"];
                    };
                };
            })(_yt_player);
            """;

        int? sentSignatureTimestamp = null;
        var seenClients = new List<string>();
        var handler = new StubPlayerHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00","jsUrl":"/s/player/test123/base.js"}""");

            if (request.Method == HttpMethod.Get && path == "/s/player/test123/base.js")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(playerJs, Encoding.UTF8, "application/javascript") };

            if (request.Method == HttpMethod.Post && path == "/youtubei/v1/player")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var reqDoc = JsonDocument.Parse(body);
                var clientName = reqDoc.RootElement.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString()!;
                Assert.False(reqDoc.RootElement.TryGetProperty("params", out _));
                seenClients.Add(clientName);

                if (clientName is "VISIONOS" or "TVHTML5")
                {
                    return JsonResponse("""{"playabilityStatus":{"status":"UNPLAYABLE","reason":"Client not supported"}}""");
                }

                if (reqDoc.RootElement.TryGetProperty("playbackContext", out var pc) &&
                    pc.TryGetProperty("contentPlaybackContext", out var cpc) &&
                    cpc.TryGetProperty("signatureTimestamp", out var stsEl))
                {
                    sentSignatureTimestamp = stsEl.GetInt32();
                }

                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": { "lengthSeconds": "120" },
                  "streamingData": {
                    "expiresInSeconds": "3600",
                    "adaptiveFormats": [
                      {
                        "itag": 137,
                        "signatureCipher": "s=abcdefgh&sp=sig&url=https%3A%2F%2Frr2.googlevideo.com%2Fvideoplayback%3Fitag%3D137%26n%3DrawN123",
                        "mimeType": "video/mp4; codecs=\"avc1.640028\"",
                        "bitrate": 3000000,
                        "width": 1920,
                        "height": 1080,
                        "qualityLabel": "1080p"
                      },
                      {
                        "itag": 140,
                        "url": "https://rr2.googlevideo.com/videoplayback?itag=140&n=rawN123",
                        "mimeType": "audio/mp4; codecs=\"mp4a.40.2\"",
                        "bitrate": 128000
                      }
                    ]
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var fixedTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedTime);
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(new YouTubeClientOptions { TimeProvider = timeProvider }, httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var manifest = await client.GetStreamManifestAsync(TestVideoId);

        Assert.Equal(["VISIONOS", "TVHTML5", "WEB"], seenClients);
        Assert.Equal(19999, sentSignatureTimestamp);
        Assert.Equal(InnerTubeClientContext.Web.UserAgent, manifest.UserAgent);
        Assert.Equal("WEB", manifest.ClientProfile);
        Assert.False(manifest.UsedExperimentalFastStartup);
        Assert.Equal(fixedTime.AddSeconds(3600), manifest.ExpiresAt);

        Assert.Single(manifest.VideoOnlyStreams);
        var videoUrl = manifest.VideoOnlyStreams[0].Url;
        Assert.Contains("sig=cedfba", videoUrl);
        Assert.Contains("n=solved_rawN123", videoUrl);

        Assert.Single(manifest.AudioOnlyStreams);
        Assert.Contains("n=solved_rawN123", manifest.AudioOnlyStreams[0].Url);
    }

    [Fact]
    public async Task GetStreamManifestAsyncAuthenticatedAgeRestrictedUsesAuthAndFallsBackToTv()
    {
        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid-secret\n");

        var requests = new List<(string ClientName, bool HasAuth, bool HasCookie, string? PoToken, string? Params)>();
        var handler = new StubPlayerHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Get && path == "/iframe_api")
                return HtmlResponse("var scriptUrl = '/s/player/abc123/base.js';");

            if (request.Method == HttpMethod.Get && path == "/s/player/abc123/base.js")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("var signatureTimestamp=20111;", Encoding.UTF8, "application/javascript") };

            if (request.Method == HttpMethod.Post && path == "/youtubei/v1/player")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var reqDoc = JsonDocument.Parse(body);
                var clientEl = reqDoc.RootElement.GetProperty("context").GetProperty("client");
                var clientName = clientEl.GetProperty("clientName").GetString()!;
                string? poToken = clientEl.TryGetProperty("serviceIntegrityDimensions", out var sid) &&
                                  sid.TryGetProperty("poToken", out var pt)
                    ? pt.GetString()
                    : null;

                requests.Add((
                    clientName,
                    request.Headers.Contains("Authorization"),
                    request.Headers.Contains("Cookie"),
                    poToken,
                    reqDoc.RootElement.TryGetProperty("params", out var playerParams) ? playerParams.GetString() : null));

                if (clientName == "WEB")
                {
                    return JsonResponse("""{"playabilityStatus":{"status":"UNPLAYABLE","reason":"Sign in / PO token check"}}""");
                }

                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": { "lengthSeconds": "95" },
                  "streamingData": {
                    "formats": [
                      {
                        "itag": 18,
                        "url": "https://rr3.googlevideo.com/videoplayback?itag=18&expire=1800001000",
                        "mimeType": "video/mp4; codecs=\"avc1.42001E, mp4a.40.2\"",
                        "bitrate": 500000,
                        "height": 360
                      }
                    ]
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions
            {
                Authentication = auth,
                InnerTube = new InnerTubeOptions { ProofOfOriginToken = "test-po-token" }
            },
            httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var manifest = await client.GetStreamManifestAsync(TestVideoId);

        Assert.Equal(2, requests.Count);
        Assert.Equal("WEB", requests[0].ClientName);
        Assert.True(requests[0].HasAuth);
        Assert.True(requests[0].HasCookie);
        Assert.Equal("test-po-token", requests[0].PoToken);
        Assert.Null(requests[0].Params);

        Assert.Equal("TVHTML5", requests[1].ClientName);
        Assert.True(requests[1].HasAuth);
        Assert.True(requests[1].HasCookie);
        Assert.Equal("test-po-token", requests[1].PoToken);
        Assert.Equal("eAFgAQ", requests[1].Params);

        Assert.Single(manifest.MuxedStreams);
        Assert.Equal(InnerTubeClientContext.TvSamsung.UserAgent, manifest.UserAgent);
        Assert.Equal("TVHTML5", manifest.ClientProfile);
        Assert.True(manifest.UsedExperimentalFastStartup);
    }

    [Fact]
    public async Task GetStreamManifestAsyncLiveVideoExtractsHlsDashAndPathExpiry()
    {
        var handler = new StubPlayerHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/youtubei/v1/player")
            {
                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": {
                    "videoId": "dQw4w9WgXcQ",
                    "lengthSeconds": "0",
                    "isLive": true,
                    "isLiveContent": true
                  },
                  "streamingData": {
                    "expiresInSeconds": "21600",
                    "hlsManifestUrl": "https://manifest.googlevideo.com/api/manifest/hls_variant/expire/1800002222/file/index.m3u8",
                    "dashManifestUrl": "https://manifest.googlevideo.com/api/manifest/dash/expire/1800003333/file/manifest.mpd"
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var manifest = await client.GetStreamManifestAsync(TestVideoId);

        Assert.True(manifest.IsLive);
        Assert.Null(manifest.Duration);
        Assert.Contains("hls_variant", manifest.HlsManifestUrl);
        Assert.Contains("dash", manifest.DashManifestUrl);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800002222), manifest.ExpiresAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStreamManifestAsyncLoginRequiredThrowsAppropriateAuthException(bool authenticated)
    {
        var handler = new StubPlayerHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/youtubei/v1/player")
                return JsonResponse("""{"playabilityStatus":{"status":"LOGIN_REQUIRED","reason":"Sign in to confirm your age"}}""");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var options = new YouTubeClientOptions
        {
            Authentication = authenticated
                ? YouTubeCookieAuthentication.FromNetscape(".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\tsec\n")
                : null
        };

        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(options, httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        if (authenticated)
        {
            await Assert.ThrowsAsync<AuthenticationExpiredException>(() => client.GetStreamManifestAsync(TestVideoId));
        }
        else
        {
            await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.GetStreamManifestAsync(TestVideoId));
        }
    }

    [Fact]
    public async Task GetStreamManifestAsyncLiveStreamOfflineThrowsResourceUnavailable()
    {
        var handler = new StubPlayerHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/youtubei/v1/player")
                return JsonResponse("""{"playabilityStatus":{"status":"LIVE_STREAM_OFFLINE","reason":"This live event will begin in a few moments."}}""");

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var ex = await Assert.ThrowsAsync<ResourceUnavailableException>(() => client.GetStreamManifestAsync(TestVideoId));
        Assert.Contains("live event", ex.Message);
    }

    [Fact]
    public async Task GetStreamManifestAsyncAuthenticatedWithoutPoTokenTriesTvFirstAndDoesNotFalseTriggerAuthExpired()
    {
        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid-secret\n");

        var seenClients = new List<string>();
        var handler = new StubPlayerHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Get && path == "/iframe_api")
                return HtmlResponse("var scriptUrl = '/s/player/abc123/base.js';");

            if (request.Method == HttpMethod.Get && path == "/s/player/abc123/base.js")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("var signatureTimestamp=20111;", Encoding.UTF8, "application/javascript") };

            if (request.Method == HttpMethod.Post && path == "/youtubei/v1/player")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var reqDoc = JsonDocument.Parse(body);
                var clientName = reqDoc.RootElement.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString()!;
                seenClients.Add(clientName);

                if (clientName is "TVHTML5" or "WEB")
                {
                    return JsonResponse("""{"playabilityStatus":{"status":"OK"},"videoDetails":{"lengthSeconds":"60"}}""");
                }

                return JsonResponse("""{"playabilityStatus":{"status":"LOGIN_REQUIRED","reason":"Sign in to confirm you're not a bot"}}""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = auth },
            httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var ex = await Assert.ThrowsAsync<ResourceUnavailableException>(() => client.GetStreamManifestAsync(TestVideoId));
        Assert.Contains("No playable streams", ex.Message);
        Assert.Equal(["TVHTML5", "TVHTML5", "WEB", "ANDROID_VR", "VISIONOS"], seenClients);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStreamManifestAsyncPreRollAdsComputesAvailableAtFromAdPlacementsAndAdSlots(bool authenticated)
    {
        var requests = new List<string?>();
        var handler = new StubPlayerHandler(request =>
        {
            if (request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""");

            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/youtubei/v1/player")
            {
                using var requestJson = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                requests.Add(requestJson.RootElement.TryGetProperty("params", out var playerParams) ? playerParams.GetString() : null);
                // The server may ignore the requested parameter and still return a valid pre-roll delay.
                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "videoDetails": { "lengthSeconds": "180" },
                  "adPlacements": [
                    {
                      "adPlacementRenderer": {
                        "config": { "adPlacementConfig": { "kind": "AD_PLACEMENT_KIND_START" } },
                        "renderer": {
                          "instreamVideoAdRenderer": {
                            "skipOffsetMilliseconds": 5000,
                            "playerVars": "length_seconds=30&foo=bar"
                          }
                        }
                      }
                    },
                    {
                      "adPlacementRenderer": {
                        "config": { "adPlacementConfig": { "kind": "AD_PLACEMENT_KIND_END" } },
                        "renderer": {
                          "instreamVideoAdRenderer": {
                            "playerVars": "length_seconds=15"
                          }
                        }
                      }
                    }
                  ],
                  "adSlots": [
                    {
                      "adSlotRenderer": {
                        "adSlotMetadata": { "triggerEvent": "SLOT_TRIGGER_EVENT_BEFORE_CONTENT" },
                        "fulfillmentContent": {
                          "fulfilledLayout": {
                            "playerBytesAdLayoutRenderer": {
                              "renderingContent": {
                                "playerBytesSequentialLayoutRenderer": {
                                  "sequentialLayouts": [
                                    {
                                      "playerBytesAdLayoutRenderer": {
                                        "renderingContent": {
                                          "instreamVideoAdRenderer": {
                                            "playerVars": "length_seconds=6"
                                          }
                                        }
                                      }
                                    },
                                    {
                                      "playerBytesAdLayoutRenderer": {
                                        "renderingContent": {
                                          "instreamVideoAdRenderer": {
                                            "skipOffsetMilliseconds": 0,
                                            "playerVars": "length_seconds=20"
                                          }
                                        }
                                      }
                                    }
                                  ]
                                }
                              }
                            }
                          }
                        }
                      }
                    }
                  ],
                  "streamingData": {
                    "expiresInSeconds": "3600",
                    "formats": [
                      {
                        "itag": 18,
                        "url": "https://rr1.googlevideo.com/videoplayback?itag=18",
                        "mimeType": "video/mp4; codecs=\"avc1.42001E, mp4a.40.2\"",
                        "bitrate": 500000
                      }
                    ]
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var fixedTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, 200, TimeSpan.Zero);
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions
            {
                Authentication = authenticated ? StreamingAuthentication() : null,
                TimeProvider = new FixedTimeProvider(fixedTime)
            },
            httpClient);
        var client = new YouTubeVideosClient(new VideosHandler(session), new RatingsHandler(session),
            new YouTubeCommentsClient(new CommentsHandler(session)), session);

        var manifest = await client.GetStreamManifestAsync(TestVideoId);

        // ceil(10:00:00.200) = 10:00:01 + (5s from skipOffset + 6s from sequential ad + 0s from immediate-skip ad) = 10:00:12
        var expected = new DateTimeOffset(2026, 12, 1, 10, 0, 12, TimeSpan.Zero);
        Assert.Equal(expected, manifest.AvailableAt);
        Assert.Equal(authenticated ? "eAFgAQ" : null, Assert.Single(requests));
        Assert.Equal(authenticated, manifest.UsedExperimentalFastStartup);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task GetStreamManifestAsyncSkipsFastStartupWithoutBothOptInsAndAuthenticationCookies(
        bool clientOptIn, bool requestOptIn, bool signedIn)
    {
        using var http = new HttpClient(PlayerRequests((_, profile, playerParams) =>
        {
            Assert.Equal("TVHTML5", profile);
            Assert.Null(playerParams);
            return VodResponse("stock");
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions
        {
            Authentication = signedIn
                ? StreamingAuthentication()
                : YouTubeCookieAuthentication.FromNetscape(".youtube.com\tTRUE\t/\tTRUE\t2147483647\tPREF\tlang=en\n"),
            EnableExperimentalFastStartup = clientOptIn
        });

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId, requestOptIn, CancellationToken.None);

        Assert.Equal("TVHTML5", manifest.ClientProfile);
        Assert.False(manifest.UsedExperimentalFastStartup);
        Assert.EndsWith("/stock", Assert.Single(manifest.MuxedStreams).Url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("malformed JSON")]
    [InlineData("wrong JSON root")]
    [InlineData("no streams")]
    [InlineData("invalid URL")]
    [InlineData("login required")]
    [InlineData("forbidden")]
    [InlineData("HTTP 401")]
    public async Task GetStreamManifestAsyncRetriesStockTvWhenFastStartupIsUnusable(string failure)
    {
        var requests = new List<(string, string?)>();
        using var http = new HttpClient(PlayerRequests((request, profile, playerParams) =>
        {
            requests.Add((profile, playerParams));
            Assert.True(request.Headers.Contains("Authorization"));
            return playerParams is null ? VodResponse("stock") : failure switch
            {
                "malformed JSON" => JsonResponse("{"),
                "wrong JSON root" => JsonResponse("[]"),
                "no streams" => JsonResponse("""{"playabilityStatus":{"status":"OK"},"streamingData":{}}"""),
                "invalid URL" => JsonResponse("""{"streamingData":{"formats":[{"itag":18,"url":"/unusable/relative","mimeType":"video/mp4"}]}}"""),
                "login required" => JsonResponse("""{"playabilityStatus":{"status":"LOGIN_REQUIRED"}}"""),
                "forbidden" => new HttpResponseMessage(HttpStatusCode.Forbidden),
                "HTTP 401" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                _ => throw new ArgumentOutOfRangeException(nameof(failure))
            };
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);

        Assert.Equal([("TVHTML5", "eAFgAQ"), ("TVHTML5", null)], requests);
        Assert.Equal("TVHTML5", manifest.ClientProfile);
        Assert.False(manifest.UsedExperimentalFastStartup);
        Assert.EndsWith("/stock", Assert.Single(manifest.MuxedStreams).Url, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetStreamManifestAsyncExposesOnlyStockLiveManifest()
    {
        var requests = new List<(string, string?)>();
        using var http = new HttpClient(PlayerRequests((_, profile, playerParams) =>
        {
            requests.Add((profile, playerParams));
            var variant = playerParams is null ? "stock" : "fast";
            return JsonResponse($$"""
                {
                  "playabilityStatus":{"status":"OK"},
                  "videoDetails":{"isLive":true},
                  "streamingData":{"hlsManifestUrl":"https://manifest.googlevideo.com/{{variant}}/index.m3u8"}
                }
                """);
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);

        Assert.Equal([("TVHTML5", "eAFgAQ"), ("TVHTML5", null)], requests);
        Assert.Equal("TVHTML5", manifest.ClientProfile);
        Assert.True(manifest.IsLive);
        Assert.False(manifest.UsedExperimentalFastStartup);
        Assert.Equal("https://manifest.googlevideo.com/stock/index.m3u8", manifest.HlsManifestUrl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetStreamManifestAsyncDoesNotFallBackAfterGlobalRateLimitOrCancellation(bool cancel)
    {
        using var cancellation = new CancellationTokenSource();
        var requests = new List<(string, string?)>();
        using var http = new HttpClient(PlayerRequests((_, profile, playerParams) =>
        {
            requests.Add((profile, playerParams));
            if (cancel)
            {
                cancellation.Cancel();
                cancellation.Token.ThrowIfCancellationRequested();
            }

            return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.Videos.GetStreamManifestAsync(TestVideoId, cancellation.Token));
        else
            await Assert.ThrowsAsync<RateLimitedException>(() => client.Videos.GetStreamManifestAsync(TestVideoId));

        Assert.Equal(("TVHTML5", "eAFgAQ"), Assert.Single(requests));
    }

    [Fact]
    public async Task GetStreamManifestAsyncFallsBackFromTclPlayerVariantToSolvableVariant()
    {
        if (!YoutubeAPI.Infrastructure.Cipher.JsCipherEvaluator.IsAvailable)
            return;

        const string tvPlayerJs = """
            var signatureTimestamp = 20788;
            var _yt_player = {};
            (function(g) {
                var window = this;
                function Ja(u, b) {
                    const n = /[?&]n=([^&]+)/.exec(u);
                    this.params = n ? { n: decodeURIComponent(n[1]) } : {};
                    if (this.params["n"]) {
                        this.params["n"] = "solved_" + this.params["n"];
                    }
                    this.set = function(k, v) { this.params[k] = v; };
                    this.get = function(k) { return this.params[k]; };
                }
                function QQ(a, b, c) {
                    b = b === void 0 ? "" : b;
                    c = c === void 0 ? "" : c;
                    a = new Ja(a, !0);
                    a.set("alr", "yes");
                    c && a.set(b, "deciphered_" + c);
                    return a;
                }
            })(_yt_player);
            """;

        var requestedPaths = new List<string>();
        int? sentSignatureTimestamp = null;
        var handler = new StubPlayerHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            requestedPaths.Add(path);

            if (request.Method == HttpMethod.Get && path == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00","jsUrl":"/s/player/05692067/player_es6_tcl.vflset/en_US/base.js"}""");

            if (request.Method == HttpMethod.Get && path == "/s/player/05692067/tv-player-ias.vflset/tv-player-ias.js")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(tvPlayerJs, Encoding.UTF8, "application/javascript") };

            if (request.Method == HttpMethod.Post && path == "/youtubei/v1/player")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var reqDoc = JsonDocument.Parse(body);
                if (reqDoc.RootElement.TryGetProperty("playbackContext", out var pc) &&
                    pc.TryGetProperty("contentPlaybackContext", out var cpc) &&
                    cpc.TryGetProperty("signatureTimestamp", out var stsEl))
                {
                    sentSignatureTimestamp = stsEl.GetInt32();
                }

                return JsonResponse("""
                {
                  "playabilityStatus": { "status": "OK" },
                  "streamingData": {
                    "expiresInSeconds": "3600",
                    "adaptiveFormats": [
                      {
                        "itag": 135,
                        "signatureCipher": "s=rawSig1&sp=sig&url=https%3A%2F%2Frr2.googlevideo.com%2Fvideoplayback%3Fitag%3D135%26n%3DrawN1",
                        "mimeType": "video/mp4; codecs=\"avc1.4d401f\"",
                        "bitrate": 1000000,
                        "width": 854,
                        "height": 480
                      }
                    ]
                  }
                }
                """);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);

        Assert.DoesNotContain("/s/player/05692067/player_es6_tcl.vflset/en_US/base.js", requestedPaths);
        Assert.Contains("/s/player/05692067/tv-player-ias.vflset/tv-player-ias.js", requestedPaths);
        Assert.Equal(20788, sentSignatureTimestamp);
        var video = Assert.Single(manifest.VideoOnlyStreams);
        Assert.Contains("sig=deciphered_rawSig1", video.Url);
        Assert.Contains("n=solved_rawN1", video.Url);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnresolvedTvAndWebChallengesRequireAnAlternativeClient(bool alternativeAvailable)
    {
        var requests = new List<(string, string?)>();
        using var http = new HttpClient(PlayerRequests((_, profile, playerParams) =>
        {
            requests.Add((profile, playerParams));
            if (profile is "TVHTML5" or "WEB")
                return VodResponse("videoplayback?itag=400&n=rawN");
            return alternativeAvailable
                ? VodResponse("usable")
                : JsonResponse("""{"playabilityStatus":{"status":"UNPLAYABLE"}}""");
        }));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        if (alternativeAvailable)
        {
            var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);
            Assert.Equal([("TVHTML5", "eAFgAQ"), ("TVHTML5", null), ("WEB", null), ("ANDROID_VR", null)], requests);
            Assert.EndsWith("/usable", Assert.Single(manifest.MuxedStreams).Url, StringComparison.Ordinal);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<ResourceUnavailableException>(
                () => client.Videos.GetStreamManifestAsync(TestVideoId));
            Assert.Contains("JavaScript", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task TvManifestKeepsDirectFormatsButDropsUnresolvedChallenges()
    {
        using var http = new HttpClient(PlayerRequests((_, _, _) => JsonResponse("""
            {"streamingData":{"formats":[
              {"itag":18,"url":"https://rr3.googlevideo.com/usable","mimeType":"video/mp4"},
              {"itag":22,"url":"https://rr3.googlevideo.com/videoplayback?n=rawN","mimeType":"video/mp4"}
            ]}}
            """)));
        using var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = StreamingAuthentication() });

        var manifest = await client.Videos.GetStreamManifestAsync(TestVideoId);
        Assert.Equal("TVHTML5", manifest.ClientProfile);
        Assert.Equal(18, Assert.Single(manifest.MuxedStreams).Itag);
    }

    private static YouTubeCookieAuthentication StreamingAuthentication() => YouTubeCookieAuthentication.FromNetscape(
        ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid-secret\n");

    private static StubPlayerHandler PlayerRequests(Func<HttpRequestMessage, string, string?, HttpResponseMessage> responder) =>
        new(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path == "/")
                return HtmlResponse("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00","jsUrl":"/s/player/test123/base.js"}""");

            if (request.Method == HttpMethod.Get && path == "/s/player/test123/base.js")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("var signatureTimestamp=20111;") };

            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/youtubei/v1/player", path);
            using var document = JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var root = document.RootElement;
            var profile = root.GetProperty("context").GetProperty("client");
            Assert.False(profile.TryGetProperty("params", out _));
            return responder(request, profile.GetProperty("clientName").GetString()!,
                root.TryGetProperty("params", out var playerParams) ? playerParams.GetString() : null);
        });

    private static HttpResponseMessage VodResponse(string variant) =>
        JsonResponse($$"""
            {
              "playabilityStatus":{"status":"OK"},
              "streamingData":{"formats":[{"itag":18,"url":"https://rr3.googlevideo.com/{{variant}}","mimeType":"video/mp4"}]}
            }
            """);

    private static HttpResponseMessage HtmlResponse(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubPlayerHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responder(request));
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
