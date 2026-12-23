using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Tests;

public sealed class VideoSuggestionsClientTests
{
    private const string SourceVideoId = "eyZEqSPeMwg";
    private const string AutoplayVideoId = "dQw4w9WgXcQ";
    private const string SidebarVideoId = "CTUqmUHvd2Y";
    private const string SidebarPage2VideoId = "CevxZvSJLk8";
    private const string SidebarPage3VideoId = "09R8_2nJtjg";
    private const string FilterCreatorVideo1 = "YQHsXMglC9A";
    private const string FilterCreatorVideo2 = "hT_nvWreIhg";
    private const string LinkedVideoId = "2Vv-BfVoq4g";
    private const string DynamicSelectedVideoId = "TlB_eWDSMt4";
    private const string SuggestedPlaylistId = "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u";

    private const string BootstrapHtml =
        "<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CLIENT_VERSION\":\"2.20260828.01.00\"</html>";

    private const string SourcePlayerJson = """
        {
          "playabilityStatus": { "status": "OK" },
          "videoDetails": {
            "videoId": "eyZEqSPeMwg",
            "title": "Source Video Title",
            "author": "Veritasium",
            "channelId": "UCHnyfMqiRRG1u-2MsSQLbXA",
            "lengthSeconds": "600"
          },
          "cards": {
            "cardCollectionRenderer": {
              "headerText": { "simpleText": "From the creator" },
              "cards": [
                {
                  "cardRenderer": {
                    "content": {
                      "videoInfoCardContentRenderer": {
                        "videoTitle": { "simpleText": "Card Video" },
                        "action": { "watchEndpoint": { "videoId": "CTUqmUHvd2Y" } }
                      }
                    },
                    "cueRanges": [{ "startCardActiveMs": "1000", "endCardActiveMs": "5000" }]
                  }
                }
              ]
            }
          },
          "endscreen": {
            "endscreenRenderer": {
              "startMs": "580000",
              "elements": [
                {
                  "endscreenElementRenderer": {
                    "id": "es-best-with-id",
                    "style": "VIDEO",
                    "videoSelectionType": "BEST_FOR_VIEWER",
                    "title": { "simpleText": "Best For Viewer With ID" },
                    "startMs": "580000",
                    "endMs": "600000",
                    "endpoint": { "watchEndpoint": { "videoId": "TlB_eWDSMt4" } }
                  }
                },
                {
                  "endscreenElementRenderer": {
                    "id": "es-best-no-id",
                    "style": "VIDEO",
                    "videoSelectionType": "BEST_FOR_VIEWER",
                    "title": { "simpleText": "Best For Viewer Without ID" },
                    "startMs": "580000",
                    "endMs": "600000"
                  }
                }
              ]
            }
          },
          "annotations": [
            {
              "playerAnnotationsExpandedRenderer": {
                "annotationId": "promo-1",
                "featuredVideo": {
                  "startTimeMs": "5000",
                  "endTimeMs": "15000",
                  "title": { "simpleText": "Featured Promo" },
                  "navigationEndpoint": { "watchEndpoint": { "videoId": "CTUqmUHvd2Y" } }
                }
              }
            }
          ]
        }
        """;

    private const string SourceNextJson = """
        {
          "overlay": {
            "reelPlayerOverlayRenderer": {
              "relatedVideo": {
                "reelRelatedVideoRenderer": {
                  "title": { "simpleText": "Linked Full Video" },
                  "navigationEndpoint": { "watchEndpoint": { "videoId": "2Vv-BfVoq4g" } }
                }
              }
            }
          },
          "playerOverlays": {
            "playerOverlayRenderer": {
              "autonavToggle": { "autoplaySwitchButtonRenderer": { "enabled": true } },
              "autoplay": {
                "playerOverlayAutoplayRenderer": {
                  "title": { "simpleText": "Up next" },
                  "videoId": "dQw4w9WgXcQ",
                  "videoTitle": { "simpleText": "Autoplay Candidate" },
                  "countDownSecs": 10,
                  "countDownSecsForFullscreen": 5
                }
              },
              "endScreen": {
                "watchNextEndScreenRenderer": {
                  "title": { "simpleText": "Watch next" },
                  "results": [
                    {
                      "endScreenVideoRenderer": {
                        "videoId": "CTUqmUHvd2Y",
                        "title": { "simpleText": "After Video Item" },
                        "lengthInSeconds": 180
                      }
                    }
                  ]
                }
              }
            }
          },
          "contents": {
            "twoColumnWatchNextResults": {
              "secondaryResults": {
                "secondaryResults": {
                  "results": [
                    {
                      "relatedChipCloudRenderer": {
                        "content": {
                          "chipCloudRenderer": {
                            "chips": [
                              {
                                "chipCloudChipRenderer": {
                                  "text": { "simpleText": "All" },
                                  "isSelected": true,
                                  "navigationEndpoint": { "relatedChipCommand": {} }
                                }
                              },
                              {
                                "chipCloudChipRenderer": {
                                  "text": { "simpleText": "From creator" },
                                  "isSelected": false,
                                  "navigationEndpoint": {
                                    "continuationCommand": { "token": "chip-from-creator-page1" }
                                  }
                                }
                              }
                            ]
                          }
                        }
                      }
                    },
                    {
                      "compactVideoRenderer": {
                        "videoId": "CTUqmUHvd2Y",
                        "title": { "simpleText": "Sidebar Page 1 Video" }
                      }
                    },
                    {
                      "compactPlaylistRenderer": {
                        "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u",
                        "title": { "simpleText": "Sidebar Playlist" },
                        "videoCountShortText": { "simpleText": "10" },
                        "navigationEndpoint": {
                          "watchEndpoint": {
                            "videoId": "CTUqmUHvd2Y",
                            "playlistId": "PLHI1ZlIXQzpFLRE-4WmqJjPykZ8-p968u"
                          }
                        }
                      }
                    },
                    {
                      "continuationItemRenderer": {
                        "continuationEndpoint": {
                          "continuationCommand": { "token": "sidebar-page-2" }
                        }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

    private const string SidebarPage2Json = """
        {
          "onResponseReceivedEndpoints": [
            {
              "appendContinuationItemsAction": {
                "continuationItems": [
                  {
                    "compactVideoRenderer": {
                      "videoId": "CevxZvSJLk8",
                      "title": { "simpleText": "Sidebar Page 2 Video" }
                    }
                  },
                  {
                    "continuationItemRenderer": {
                      "continuationEndpoint": {
                        "continuationCommand": { "token": "sidebar-page-3" }
                      }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

    private const string SidebarPage3Json = """
        {
          "onResponseReceivedEndpoints": [
            {
              "appendContinuationItemsAction": {
                "continuationItems": [
                  {
                    "compactVideoRenderer": {
                      "videoId": "09R8_2nJtjg",
                      "title": { "simpleText": "Sidebar Page 3 Video" }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

    private const string FilterCreatorPage1Json = """
        {
          "onResponseReceivedEndpoints": [
            {
              "reloadContinuationItemsCommand": {
                "continuationItems": [
                  {
                    "compactVideoRenderer": {
                      "videoId": "YQHsXMglC9A",
                      "title": { "simpleText": "Creator Filter Video 1" }
                    }
                  },
                  {
                    "continuationItemRenderer": {
                      "continuationEndpoint": {
                        "continuationCommand": { "token": "chip-from-creator-page2" }
                      }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

    private const string FilterCreatorPage2Json = """
        {
          "onResponseReceivedEndpoints": [
            {
              "appendContinuationItemsAction": {
                "continuationItems": [
                  {
                    "compactVideoRenderer": {
                      "videoId": "hT_nvWreIhg",
                      "title": { "simpleText": "Creator Filter Video 2" }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

    private const string PlaylistBrowseJson = """
        {
          "header": {
            "playlistHeaderRenderer": {
              "title": { "simpleText": "Loaded Suggested Playlist" },
              "numVideosText": { "simpleText": "10 videos" }
            }
          }
        }
        """;

    [Fact]
    public async Task VideoGetAsyncCachesSuggestionsWithZeroExtraHttpRequests()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(SourceVideoId);
        var requestsAfterGet = handler.Requests.Count;
        Assert.Equal(["/", "/youtubei/v1/next", "/youtubei/v1/player"],
            handler.Requests.Select(r => r.Path).Order(StringComparer.Ordinal));

        var suggestions = await video.GetSuggestionsAsync();
        var autoplay = await video.GetAutoplayAsync();
        var afterVideo = await video.GetAfterVideoSuggestionsAsync();
        var relatedPage = await video.GetRelatedPageAsync();

        // ZERO additional HTTP requests!
        Assert.Equal(requestsAfterGet, handler.Requests.Count);

        Assert.Equal(SourceVideoId, suggestions.VideoId.Value);
        Assert.Equal(AutoplayVideoId, autoplay?.Video.Id.Value);
        Assert.Equal("Watch next", afterVideo?.Title);
        Assert.Equal(2, relatedPage.Items.Count);
        Assert.Equal("sidebar-page-2", relatedPage.Next?.Token);
    }

    [Fact]
    public async Task StandaloneGetSuggestionsByUrlFetchesPlayerAndNextWithBoundSurfaces()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var suggestions = await client.Videos.GetSuggestionsAsync($"https://www.youtube.com/watch?v={SourceVideoId}");

        Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/player");
        Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/next");

        Assert.Equal(SourceVideoId, suggestions.VideoId.Value);
        Assert.NotNull(suggestions.Autoplay);
        Assert.NotNull(suggestions.Cards);
        Assert.NotNull(suggestions.EndScreen);
        Assert.Single(suggestions.FeaturedPromotions);
        Assert.NotNull(suggestions.AfterVideo);
        Assert.Equal(2, suggestions.Sidebar.Items.Count);
        Assert.NotNull(suggestions.LinkedVideo);
    }

    [Fact]
    public async Task AutoplayAfterVideoAndRelatedPageOnlySendNextNotPlayer()
    {
        // GetAutoplayAsync -> /next only
        using (var handler = new SuggestionsStubHandler())
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            var autoplay = await client.Videos.GetAutoplayAsync(SourceVideoId);
            Assert.Equal(AutoplayVideoId, autoplay?.Video.Id.Value);
            Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/next");
            Assert.DoesNotContain(handler.Requests, r => r.Path == "/youtubei/v1/player");
        }

        // GetAfterVideoSuggestionsAsync -> /next only
        using (var handler = new SuggestionsStubHandler())
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            var afterVideo = await client.Videos.GetAfterVideoSuggestionsAsync(SourceVideoId);
            Assert.NotNull(afterVideo);
            Assert.Single(afterVideo!.Items);
            Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/next");
            Assert.DoesNotContain(handler.Requests, r => r.Path == "/youtubei/v1/player");
        }

        // GetRelatedPageAsync -> /next only
        using (var handler = new SuggestionsStubHandler())
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            var page = await client.Videos.GetRelatedPageAsync(SourceVideoId);
            Assert.Equal(2, page.Items.Count);
            Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/next");
            Assert.DoesNotContain(handler.Requests, r => r.Path == "/youtubei/v1/player");
        }
    }

    [Fact]
    public async Task StreamingRelatedAndSuggestionsSidebarPaginatesAcrossMultiplePages()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        // Stream via client.Videos.GetRelatedAsync across 3 pages (page 1 has 2 items, page 2 has 1, page 3 has 1)
        var streamedFromClient = new List<VideoSuggestionItem>();
        await foreach (var item in client.Videos.GetRelatedAsync(SourceVideoId))
            streamedFromClient.Add(item);

        Assert.Equal(4, streamedFromClient.Count);
        Assert.Equal(SidebarVideoId, Assert.IsType<SuggestedVideo>(streamedFromClient[0]).Video.Id.Value);
        Assert.Equal(SuggestedPlaylistId, Assert.IsType<SuggestedPlaylist>(streamedFromClient[1]).Playlist.Id.Value);
        Assert.Equal(SidebarPage2VideoId, Assert.IsType<SuggestedVideo>(streamedFromClient[2]).Video.Id.Value);
        Assert.Equal(SidebarPage3VideoId, Assert.IsType<SuggestedVideo>(streamedFromClient[3]).Video.Id.Value);

        // Stream via suggestions.GetSidebarAsync() across the same 3 pages
        var suggestions = await client.Videos.GetSuggestionsAsync(SourceVideoId);
        var streamedFromModel = new List<VideoSuggestionItem>();
        await foreach (var item in suggestions.GetSidebarAsync())
            streamedFromModel.Add(item);

        Assert.Equal(4, streamedFromModel.Count);
        Assert.Equal(SidebarPage2VideoId, Assert.IsType<SuggestedVideo>(streamedFromModel[2]).Video.Id.Value);
        Assert.Equal(SidebarPage3VideoId, Assert.IsType<SuggestedVideo>(streamedFromModel[3]).Video.Id.Value);
    }

    [Fact]
    public async Task FilterChipSwitchingSupportsContinuationAndDefaultAllChip()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var suggestions = await client.Videos.GetSuggestionsAsync(SourceVideoId);
        Assert.Equal(2, suggestions.Sidebar.Filters.Count);

        var allChip = suggestions.Sidebar.Filters[0];
        var creatorChip = suggestions.Sidebar.Filters[1];
        Assert.Equal("All", allChip.Title);
        Assert.Equal("From creator", creatorChip.Title);

        // Continuation-token chip: single page via GetPageAsync()
        var creatorPage = await creatorChip.GetPageAsync();
        Assert.Equal(FilterCreatorVideo1, Assert.IsType<SuggestedVideo>(Assert.Single(creatorPage.Items)).Video.Id.Value);
        Assert.Equal("chip-from-creator-page2", creatorPage.Next?.Token);
        Assert.Contains(handler.Requests, r => r.Path == "/youtubei/v1/next" && r.Continuation == "chip-from-creator-page1");

        // Continuation-token chip: stream all pages via GetItemsAsync()
        var creatorItems = new List<VideoSuggestionItem>();
        await foreach (var item in creatorChip.GetItemsAsync())
            creatorItems.Add(item);
        Assert.Equal(2, creatorItems.Count);
        Assert.Equal(FilterCreatorVideo1, Assert.IsType<SuggestedVideo>(creatorItems[0]).Video.Id.Value);
        Assert.Equal(FilterCreatorVideo2, Assert.IsType<SuggestedVideo>(creatorItems[1]).Video.Id.Value);

        // Default "All" chip (no continuation token): GetPageAsync() + GetItemsAsync()
        var allPage = await allChip.GetPageAsync();
        Assert.Equal(2, allPage.Items.Count);
        Assert.Equal(SidebarVideoId, Assert.IsType<SuggestedVideo>(allPage.Items[0]).Video.Id.Value);

        var allItems = new List<VideoSuggestionItem>();
        await foreach (var item in allChip.GetItemsAsync())
            allItems.Add(item);
        Assert.Equal(4, allItems.Count);
        Assert.Equal(SidebarPage3VideoId, Assert.IsType<SuggestedVideo>(allItems[3]).Video.Id.Value);
    }

    [Fact]
    public async Task BoundFluentNavigationWorksAndThrowsObjectDisposedAfterDispose()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        var client = new YouTubeClient(http);

        var suggestions = await client.Videos.GetSuggestionsAsync(SourceVideoId);

        // autoplay.GetVideoAsync() and autoplay.GetNextSuggestionsAsync()
        var autoplay = Assert.IsType<AutoplaySuggestion>(suggestions.Autoplay);
        var autoplayVideo = await autoplay.GetVideoAsync();
        Assert.Equal(AutoplayVideoId, autoplayVideo.Id.Value);
        Assert.Equal($"Video {AutoplayVideoId}", autoplayVideo.Title);

        var nextSuggestions = await autoplay.GetNextSuggestionsAsync();
        Assert.Equal(AutoplayVideoId, nextSuggestions.VideoId.Value);

        // suggestedVideo.GetVideoAsync()
        var suggestedVideo = Assert.IsType<SuggestedVideo>(suggestions.Sidebar.Items[0]);
        var loadedSidebarVideo = await suggestedVideo.GetVideoAsync();
        Assert.Equal(SidebarVideoId, loadedSidebarVideo.Id.Value);

        // suggestedPlaylist.GetPlaylistAsync()
        var suggestedPlaylist = Assert.IsType<SuggestedPlaylist>(suggestions.Sidebar.Items[1]);
        var loadedPlaylist = await suggestedPlaylist.GetPlaylistAsync();
        Assert.Equal(SuggestedPlaylistId, loadedPlaylist.Id.Value);
        Assert.Equal("Loaded Suggested Playlist", loadedPlaylist.Title);

        // linkedVideo.GetVideoAsync()
        var linkedVideo = Assert.IsType<RelatedVideoLink>(suggestions.LinkedVideo);
        var loadedLinked = await linkedVideo.GetVideoAsync();
        Assert.Equal(LinkedVideoId, loadedLinked.Id.Value);

        // recommendedVideoDestination.GetVideoAsync() with and without SelectedVideoId
        var endScreen = Assert.IsType<VideoEndScreen>(suggestions.EndScreen);
        var recWithId = Assert.IsType<RecommendedVideoDestination>(endScreen.Elements[0].Destination);
        var recWithoutId = Assert.IsType<RecommendedVideoDestination>(endScreen.Elements[1].Destination);

        var dynamicVideo = await recWithId.GetVideoAsync();
        Assert.Equal(DynamicSelectedVideoId, dynamicVideo.Id.Value);
        await Assert.ThrowsAsync<InvalidOperationException>(() => recWithoutId.GetVideoAsync());

        var creatorFilter = suggestions.Sidebar.Filters[1];

        // Dispose client and verify ObjectDisposedException across bound models
        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => autoplay.GetVideoAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => autoplay.GetNextSuggestionsAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => suggestedVideo.GetVideoAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => suggestedPlaylist.GetPlaylistAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => linkedVideo.GetVideoAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => recWithId.GetVideoAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => creatorFilter.GetPageAsync());
    }

    [Fact]
    public async Task ErrorHandlingMapsLoginRequiredPlayabilityErrorAndMalformedNext()
    {
        const string loginRequiredPlayer = """
            {
              "playabilityStatus": {
                "status": "LOGIN_REQUIRED",
                "reason": "Sign in to confirm your age"
              }
            }
            """;

        // 1. Unauthenticated LOGIN_REQUIRED -> AuthenticationRequiredException
        using (var handler = new ErrorStubHandler(loginRequiredPlayer, "{}"))
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
                client.Videos.GetSuggestionsAsync(SourceVideoId));
        }

        // 2. Authenticated LOGIN_REQUIRED -> AuthenticationExpiredException
        var auth = YouTubeCookieAuthentication.FromCookies([
            new Cookie("SAPISID", "test-sapisid-value", "/", ".youtube.com")
        ]);
        using (var handler = new ErrorStubHandler(loginRequiredPlayer, "{}"))
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http, new YouTubeClientOptions { Authentication = auth }))
        {
            await Assert.ThrowsAsync<AuthenticationExpiredException>(() =>
                client.Videos.GetSuggestionsAsync(SourceVideoId));
        }

        // 3. ERROR playability with empty next -> ResourceUnavailableException
        const string errorPlayer = """
            {
              "playabilityStatus": {
                "status": "ERROR",
                "reason": "This video is unavailable"
              }
            }
            """;
        using (var handler = new ErrorStubHandler(errorPlayer, "{}"))
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            await Assert.ThrowsAsync<ResourceUnavailableException>(() =>
                client.Videos.GetSuggestionsAsync(SourceVideoId));
        }

        // 4. Malformed / error next response -> YouTubeProtocolException
        using (var handler = new ErrorStubHandler(SourcePlayerJson, """{"error":{"code":400,"message":"Bad Request"}}"""))
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            await Assert.ThrowsAsync<YouTubeProtocolException>(() =>
                client.Videos.GetSuggestionsAsync(SourceVideoId));
        }

        using (var handler = new ErrorStubHandler(SourcePlayerJson, "[]"))
        using (var http = new HttpClient(handler))
        using (var client = new YouTubeClient(http))
        {
            await Assert.ThrowsAsync<YouTubeProtocolException>(() =>
                client.Videos.GetAutoplayAsync(SourceVideoId));
        }
    }

    [Fact]
    public async Task SourceGeneratedJsonSerializationExcludesInternalAndComputedPropertiesAndIncludesPolymorphicKind()
    {
        using var handler = new SuggestionsStubHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var video = await client.Videos.GetAsync(SourceVideoId);
        var suggestions = await video.GetSuggestionsAsync();

        // Serialize Video and verify CachedSuggestions / Owner are not leaked
        var videoJson = JsonSerializer.Serialize(video, VideoSuggestionsJsonContext.Default.Video);
        using (var videoDoc = JsonDocument.Parse(videoJson))
        {
            AssertPropertyAbsentRecursive(videoDoc.RootElement, "owner");
            AssertPropertyAbsentRecursive(videoDoc.RootElement, "cachedSuggestions");
        }

        // Serialize VideoSuggestions using source-generated JsonSerializerContext
        var suggestionsJson = JsonSerializer.Serialize(suggestions, VideoSuggestionsJsonContext.Default.VideoSuggestions);
        using var doc = JsonDocument.Parse(suggestionsJson);
        var root = doc.RootElement;

        // Verify ignored/internal/computed properties never leak anywhere in the JSON graph
        AssertPropertyAbsentRecursive(root, "owner");
        AssertPropertyAbsentRecursive(root, "target");
        AssertPropertyAbsentRecursive(root, "cachedSuggestions");
        AssertPropertyAbsentRecursive(root, "hasMore");
        AssertPropertyAbsentRecursive(root, "videos");
        AssertPropertyAbsentRecursive(root, "playlists");

        // Verify polymorphic discriminators ("kind":"video", "kind":"playlist")
        var sidebarItems = root.GetProperty("sidebar").GetProperty("items");
        Assert.Equal(2, sidebarItems.GetArrayLength());
        Assert.Equal("video", sidebarItems[0].GetProperty("kind").GetString());
        Assert.Equal("playlist", sidebarItems[1].GetProperty("kind").GetString());

        var afterVideoItems = root.GetProperty("afterVideo").GetProperty("items");
        Assert.Equal("video", afterVideoItems[0].GetProperty("kind").GetString());

        // Also verify VideoSuggestionsAtTime excludes HasAny
        var atTime = suggestions.GetActiveAt(TimeSpan.FromSeconds(10));
        var atTimeJson = JsonSerializer.Serialize(atTime, VideoSuggestionsJsonContext.Default.VideoSuggestionsAtTime);
        using var atTimeDoc = JsonDocument.Parse(atTimeJson);
        AssertPropertyAbsentRecursive(atTimeDoc.RootElement, "hasAny");
    }

    private static void AssertPropertyAbsentRecursive(JsonElement element, string forbiddenPropertyName)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    Assert.False(
                        string.Equals(prop.Name, forbiddenPropertyName, StringComparison.OrdinalIgnoreCase),
                        $"Unexpected serialized property '{prop.Name}' found in JSON.");
                    AssertPropertyAbsentRecursive(prop.Value, forbiddenPropertyName);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    AssertPropertyAbsentRecursive(item, forbiddenPropertyName);
                break;
        }
    }

    private sealed record RecordedRequest(string Path, string? VideoId, string? Continuation, string? BrowseId);

    private sealed class SuggestionsStubHandler : HttpMessageHandler
    {
        public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/")
            {
                Requests.Enqueue(new RecordedRequest(path, null, null, null));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BootstrapHtml, Encoding.UTF8, "text/html")
                };
            }

            var bodyText = request.Content is null
                ? "{}"
                : await request.Content.ReadAsStringAsync(cancellationToken);
            using var body = JsonDocument.Parse(bodyText);
            var root = body.RootElement;
            var videoId = root.TryGetProperty("videoId", out var vid) ? vid.GetString() : null;
            var continuation = root.TryGetProperty("continuation", out var cont) ? cont.GetString() : null;
            var browseId = root.TryGetProperty("browseId", out var bid) ? bid.GetString() : null;

            Requests.Enqueue(new RecordedRequest(path, videoId, continuation, browseId));

            var json = path switch
            {
                "/youtubei/v1/player" => videoId == SourceVideoId
                    ? SourcePlayerJson
                    : $$$"""{"playabilityStatus":{"status":"OK"},"videoDetails":{"videoId":"{{{videoId}}}","title":"Video {{{videoId}}}","author":"Stub Channel","channelId":"UC1234567890123456789012","lengthSeconds":"120"}}""",
                "/youtubei/v1/next" when continuation is not null => continuation switch
                {
                    "sidebar-page-2" => SidebarPage2Json,
                    "sidebar-page-3" => SidebarPage3Json,
                    "chip-from-creator-page1" => FilterCreatorPage1Json,
                    "chip-from-creator-page2" => FilterCreatorPage2Json,
                    _ => "{}"
                },
                "/youtubei/v1/next" => videoId == SourceVideoId
                    ? SourceNextJson
                    : "{}",
                "/youtubei/v1/browse" => PlaylistBrowseJson,
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class ErrorStubHandler(string playerJson, string nextJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(BootstrapHtml, Encoding.UTF8, "text/html")
                });
            }

            var json = path switch
            {
                "/youtubei/v1/player" => playerJson,
                "/youtubei/v1/next" => nextJson,
                _ => throw new InvalidOperationException($"Unexpected request: {request.RequestUri}")
            };

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Video))]
[JsonSerializable(typeof(VideoSuggestions))]
[JsonSerializable(typeof(VideoSuggestionsAtTime))]
internal sealed partial class VideoSuggestionsJsonContext : JsonSerializerContext;
