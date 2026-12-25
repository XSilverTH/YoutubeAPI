using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Live;

public sealed class LiveMetadataAndDiscoveryTests
{
    private const string SampleVideoId = "jfKfPfyJRdk";
    private const string SampleChannelId = "UCSJ4gkVC6NrvII8umztf0Ow";

    [Fact]
    public async Task GetVideoAsyncParsesActiveLiveStreamDetailsAccurately()
    {
        var playerJson = """
            {
              "playabilityStatus": {
                "status": "OK",
                "liveStreamability": {
                  "liveStreamabilityRenderer": {
                    "pollDelayMs": "10000"
                  }
                }
              },
              "videoDetails": {
                "videoId": "jfKfPfyJRdk",
                "title": "lofi hip hop radio",
                "lengthSeconds": "0",
                "channelId": "UCSJ4gkVC6NrvII8umztf0Ow",
                "author": "Lofi Girl",
                "viewCount": "18200",
                "shortDescription": "Beats to relax/study to",
                "isLive": true,
                "isLiveContent": true,
                "isLiveDvrEnabled": true,
                "isLowLatencyLiveStream": true,
                "latencyClass": "MDE_STREAM_OPTIMIZATIONS_RENDERER_LATENCY_ULTRA_LOW",
                "maxDvrDurationSec": 43200
              },
              "microformat": {
                "playerMicroformatRenderer": {
                  "liveBroadcastDetails": {
                    "isLiveNow": true,
                    "startTimestamp": "2026-08-19T12:00:00+00:00"
                  }
                }
              }
            }
            """;

        var nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "results": {
                    "results": {
                      "contents": [
                        {
                          "videoPrimaryInfoRenderer": {
                            "title": { "runs": [{ "text": "lofi hip hop radio" }] },
                            "viewCount": {
                              "videoViewCountRenderer": {
                                "viewCount": { "runs": [{ "text": "18,432" }, { "text": " watching now" }] },
                                "isLive": true,
                                "originalViewCount": "18432"
                              }
                            },
                            "dateText": { "simpleText": "Started streaming on Aug 19, 2026" }
                          }
                        }
                      ]
                    }
                  },
                  "conversationBar": {
                    "liveChatRenderer": {
                      "continuations": [{ "reloadContinuationData": { "continuation": "CHAT_TOK" } }]
                    }
                  }
                }
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/player", StringComparison.Ordinal)) return Json(playerJson);
            if (path.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(SampleVideoId);

        Assert.Equal(LiveBroadcastState.Live, video.LiveState);
        Assert.NotNull(video.LiveDetails);
        Assert.Equal(LiveBroadcastState.Live, video.LiveDetails!.State);
        Assert.False(video.LiveDetails.IsPremiere);
        Assert.Equal(18432, video.LiveDetails.ConcurrentViewers);
        Assert.Equal(DateTimeOffset.Parse("2026-08-19T12:00:00+00:00", CultureInfo.InvariantCulture), video.LiveDetails.StartedAt);
        Assert.Null(video.LiveDetails.EndedAt);
        Assert.True(video.LiveDetails.IsDvrEnabled);
        Assert.Equal(TimeSpan.FromHours(12), video.LiveDetails.MaxDvrDuration);
        Assert.True(video.LiveDetails.IsLowLatency);
        Assert.Equal(LiveLatencyMode.UltraLow, video.LiveDetails.LatencyMode);
        Assert.True(video.LiveDetails.HasLiveChat);
        Assert.False(video.LiveDetails.HasLiveChatReplay);
        Assert.Equal(TimeSpan.FromSeconds(10), video.LiveDetails.HeartbeatInterval);
    }

    [Fact]
    public async Task GetVideoAsyncMarksCompletedLiveStreamAsEndedNotLive()
    {
        var playerJson = """
            {
              "playabilityStatus": { "status": "OK" },
              "videoDetails": {
                "videoId": "jfKfPfyJRdk",
                "title": "Past Stream Archive",
                "lengthSeconds": "3600",
                "channelId": "UCSJ4gkVC6NrvII8umztf0Ow",
                "author": "Lofi Girl",
                "viewCount": "95000",
                "shortDescription": "Archive",
                "isLiveContent": true,
                "isLiveDvrEnabled": true
              },
              "microformat": {
                "playerMicroformatRenderer": {
                  "liveBroadcastDetails": {
                    "isLiveNow": false,
                    "startTimestamp": "2026-08-10T10:00:00+00:00",
                    "endTimestamp": "2026-08-10T11:00:00+00:00"
                  }
                }
              }
            }
            """;

        var nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "results": {
                    "results": {
                      "contents": [
                        {
                          "videoPrimaryInfoRenderer": {
                            "title": { "runs": [{ "text": "Past Stream Archive" }] },
                            "viewCount": { "videoViewCountRenderer": { "viewCount": { "simpleText": "95,000 views" } } },
                            "dateText": { "simpleText": "Streamed live on Aug 10, 2026" }
                          }
                        }
                      ]
                    }
                  },
                  "conversationBar": {
                    "liveChatRenderer": {
                      "isReplay": true,
                      "continuations": [{ "reloadContinuationData": { "continuation": "REPLAY_TOK" } }]
                    }
                  }
                }
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/player", StringComparison.Ordinal)) return Json(playerJson);
            if (path.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(SampleVideoId);

        Assert.Equal(LiveBroadcastState.Ended, video.LiveState);
        Assert.NotNull(video.LiveDetails);
        Assert.Equal(LiveBroadcastState.Ended, video.LiveDetails!.State);
        Assert.Equal(DateTimeOffset.Parse("2026-08-10T10:00:00+00:00", CultureInfo.InvariantCulture), video.LiveDetails.StartedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-08-10T11:00:00+00:00", CultureInfo.InvariantCulture), video.LiveDetails.EndedAt);
        Assert.False(video.LiveDetails.HasLiveChat);
        Assert.True(video.LiveDetails.HasLiveChatReplay);
    }

    [Fact]
    public async Task GetVideoAsyncParsesUpcomingPremiereWithoutThrowing()
    {
        var schedEpoch = new DateTimeOffset(2027, 1, 15, 18, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var playerJson = $$"""
            {
              "playabilityStatus": {
                "status": "LIVE_STREAM_OFFLINE",
                "reason": "Premieres in 2 hours",
                "liveStreamability": {
                  "liveStreamabilityRenderer": {
                    "pollDelayMs": "30000",
                    "offlineSlate": {
                      "liveStreamOfflineSlateRenderer": {
                        "scheduledStartTime": "{{schedEpoch}}",
                        "mainText": { "runs": [{ "text": "Premieres in 2 hours" }] },
                        "subtitleText": { "simpleText": "Jan 15, 6:00 PM" }
                      }
                    }
                  }
                }
              },
              "videoDetails": {
                "videoId": "jfKfPfyJRdk",
                "title": "New Video Premiere",
                "lengthSeconds": "612",
                "channelId": "UCSJ4gkVC6NrvII8umztf0Ow",
                "author": "Lofi Girl",
                "isUpcoming": true,
                "isLiveContent": false
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/player", StringComparison.Ordinal)) return Json(playerJson);
            if (path.EndsWith("/next", StringComparison.Ordinal)) return Json("{}");
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(SampleVideoId);

        Assert.Equal(LiveBroadcastState.Upcoming, video.LiveState);
        Assert.NotNull(video.LiveDetails);
        Assert.True(video.LiveDetails!.IsPremiere);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(schedEpoch), video.LiveDetails.ScheduledStartTime);
        Assert.Equal(TimeSpan.FromSeconds(30), video.LiveDetails.HeartbeatInterval);
        Assert.Contains("Premieres in 2 hours", video.LiveDetails.OfflineMessage);
    }

    [Fact]
    public async Task SearchWithLiveKindSendsLiveParamAndParsesLiveSummaries()
    {
        string? capturedBody = null;
        var searchJson = """
            {
              "contents": {
                "twoColumnSearchResultsRenderer": {
                  "primaryContents": {
                    "sectionListRenderer": {
                      "contents": [
                        {
                          "itemSectionRenderer": {
                            "contents": [
                              {
                                "videoRenderer": {
                                  "videoId": "jfKfPfyJRdk",
                                  "title": { "runs": [{ "text": "Lofi Live Radio" }] },
                                  "ownerText": { "runs": [{ "text": "Lofi Girl", "navigationEndpoint": { "browseEndpoint": { "browseId": "UCSJ4gkVC6NrvII8umztf0Ow" } } }] },
                                  "viewCountText": { "runs": [{ "text": "7,856" }, { "text": " watching" }] },
                                  "badges": [{ "metadataBadgeRenderer": { "style": "BADGE_STYLE_TYPE_LIVE_NOW", "label": "LIVE" } }]
                                }
                              },
                              {
                                "videoRenderer": {
                                  "videoId": "4t4AQ15yj1M",
                                  "title": { "runs": [{ "text": "Upcoming Concert" }] },
                                  "ownerText": { "runs": [{ "text": "Lofi Girl" }] },
                                  "viewCountText": { "runs": [{ "text": "120" }, { "text": " waiting" }] },
                                  "upcomingEventData": { "startTime": "1800000000" }
                                }
                              }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/search", StringComparison.Ordinal))
            {
                capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return Json(searchJson);
            }
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var page = await client.Search.GetPageAsync("lofi", SearchKind.Live);

        Assert.NotNull(capturedBody);
        using (var doc = JsonDocument.Parse(capturedBody!))
        {
            Assert.Equal("EgJAAQ%3D%3D", doc.RootElement.GetProperty("params").GetString());
        }

        Assert.Equal(2, page.Items.Count);
        var live = Assert.IsType<VideoSearchResult>(page.Items[0]).Video;
        Assert.Equal(LiveBroadcastState.Live, live.LiveState);
        Assert.Equal(7856, live.ConcurrentViewers);

        var upcoming = Assert.IsType<VideoSearchResult>(page.Items[1]).Video;
        Assert.Equal(LiveBroadcastState.Upcoming, upcoming.LiveState);
        Assert.Equal(120, upcoming.ConcurrentViewers);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1800000000), upcoming.ScheduledStartTime);
    }

    [Theory]
    [InlineData("Live", "{}")]
    [InlineData("En direct", """{"commandMetadata":{"webCommandMetadata":{"url":"/@LofiGirl/streams"}}}""")]
    public async Task ChannelLiveTabActiveStreamsAndContinuationWorkEndToEnd(string tabTitle, string tabEndpoint)
    {
        var liveTabJson = $$"""
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [
                    {
                      "tabRenderer": {
                        "title": "{{tabTitle}}",
                        "endpoint": {{tabEndpoint}},
                        "selected": true,
                        "content": {
                          "richGridRenderer": {
                            "header": {
                              "chipBarViewModel": {
                                "chips": [
                                  {
                                    "chipViewModel": {
                                      "text": "Popular",
                                      "tapCommand": {
                                        "innertubeCommand": {
                                          "continuationCommand": { "token": "POPULAR_LIVE_TOKEN" }
                                        }
                                      }
                                    }
                                  }
                                ]
                              }
                            },
                            "contents": [
                              {
                                "richItemRenderer": {
                                  "content": {
                                    "lockupViewModel": {
                                      "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                                      "contentId": "jfKfPfyJRdk",
                                      "contentImage": {
                                        "thumbnailViewModel": {
                                          "overlays": [
                                            { "thumbnailBottomOverlayViewModel": { "badges": [{ "thumbnailBadgeViewModel": { "text": "LIVE", "badgeStyle": "THUMBNAIL_OVERLAY_BADGE_STYLE_LIVE" } }] } }
                                          ]
                                        }
                                      },
                                      "metadata": {
                                        "lockupMetadataViewModel": {
                                          "title": { "content": "Active Stream" },
                                          "metadata": { "contentMetadataViewModel": { "metadataRows": [{ "metadataParts": [{ "text": { "content": "5.5K watching" } }] }] } }
                                        }
                                      }
                                    }
                                  }
                                }
                              },
                              {
                                "richItemRenderer": {
                                  "content": {
                                    "lockupViewModel": {
                                      "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                                      "contentId": "4t4AQ15yj1M",
                                      "metadata": {
                                        "lockupMetadataViewModel": {
                                          "title": { "content": "Past Stream" },
                                          "metadata": { "contentMetadataViewModel": { "metadataRows": [{ "metadataParts": [{ "text": { "content": "12K views" } }, { "text": { "content": "Streamed 2 days ago" } }] }] } }
                                        }
                                      }
                                    }
                                  }
                                }
                              },
                              { "continuationItemRenderer": { "continuationEndpoint": { "continuationCommand": { "token": "LIVE_PAGE_2" } } } }
                            ]
                          }
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var resolveLiveJson = """
            {
              "endpoint": {
                "watchEndpoint": { "videoId": "jfKfPfyJRdk" }
              }
            }
            """;

        var playerJson = """
            {
              "playabilityStatus": { "status": "OK" },
              "videoDetails": {
                "videoId": "jfKfPfyJRdk",
                "title": "Active Stream",
                "channelId": "UCSJ4gkVC6NrvII8umztf0Ow",
                "author": "Lofi Girl",
                "isLive": true,
                "isLiveContent": true
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/browse", StringComparison.Ordinal)) return Json(liveTabJson);
            if (path.EndsWith("/resolve_url", StringComparison.Ordinal)) return Json(resolveLiveJson);
            if (path.EndsWith("/player", StringComparison.Ordinal)) return Json(playerJson);
            if (path.EndsWith("/next", StringComparison.Ordinal)) return Json("{}");
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var page = await client.Channels.GetLiveStreamsPageAsync(SampleChannelId);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(LiveBroadcastState.Live, page.Items[0].LiveState);
        Assert.Equal(5500, page.Items[0].ConcurrentViewers);
        Assert.Equal(LiveBroadcastState.Ended, page.Items[1].LiveState);
        Assert.NotNull(page.Next);

        var imported = ChannelLiveStreamsContinuation.Import(page.Next!.Export());
        Assert.Equal("LIVE_PAGE_2", imported.Token);
        Assert.Equal(ChannelVideoSort.Newest, imported.Sort);

        var activeList = await client.Channels.GetActiveLiveStreamsAsync(SampleChannelId);
        var onlyLive = Assert.Single(activeList);
        Assert.Equal(SampleVideoId, onlyLive.Id.Value);

        var activeVideo = await client.Channels.GetActiveLiveStreamAsync(SampleChannelId);
        Assert.NotNull(activeVideo);
        Assert.Equal(SampleVideoId, activeVideo!.Id.Value);
        Assert.Equal(LiveBroadcastState.Live, activeVideo.LiveState);
    }

    [Fact]
    public async Task GetActiveLiveStreamAsyncReturnsNullWhenChannelIsOffline()
    {
        var offlineResolveJson = """
            {
              "endpoint": {
                "browseEndpoint": { "browseId": "UCSJ4gkVC6NrvII8umztf0Ow" }
              }
            }
            """;

        var homeTabFallbackJson = """
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [
                    { "tabRenderer": { "title": "Home", "selected": true, "content": {} } }
                  ]
                }
              }
            }
            """;

        using var http = new HttpClient(new RoutingHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/resolve_url", StringComparison.Ordinal)) return Json(offlineResolveJson);
            if (path.EndsWith("/browse", StringComparison.Ordinal)) return Json(homeTabFallbackJson);
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var active = await client.Channels.GetActiveLiveStreamAsync(SampleChannelId);
        Assert.Null(active);

        var liveTab = await client.Channels.GetLiveStreamsPageAsync(SampleChannelId);
        Assert.Empty(liveTab.Items);
    }

    [Fact]
    public void LiveStoryboardResolvesSheetUrlAndFrameCount()
    {
        var liveSb = new YoutubeAPI.Models.Videos.LiveStoryboard(
            "https://i.ytimg.com/sb/jfKfPfyJRdk/storyboard3_L0/M$M.jpg?sqp=abc",
            160, 90, 5, 5);

        Assert.Equal(25, liveSb.FramesPerSheet);
        Assert.Equal(
            new Uri("https://i.ytimg.com/sb/jfKfPfyJRdk/storyboard3_L0/M42.jpg?sqp=abc"),
            liveSb.GetSheetUrl(42));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage BootstrapHtml() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("""{"INNERTUBE_API_KEY":"TEST_KEY","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"}""", Encoding.UTF8, "text/html")
    };

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
