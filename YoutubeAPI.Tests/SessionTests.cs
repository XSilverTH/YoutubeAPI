using System.Net;
using System.Text;
using System.Text.Json;
using YoutubeAPI.Models.Continuations;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests;

public class SessionTests
{
    [Theory]
    [InlineData("Authorization: Bearer secret-token", "secret-token")]
    [InlineData("Cookie: SAPISID=secret-cookie", "secret-cookie")]
    [InlineData("key=secret-key&continuation=secret-continuation", "secret-key")]
    [InlineData("SAPISIDHASH 123_secret-hash", "123_secret-hash")]
    public void SanitizeRemovesSecretMaterial(string input, string secret)
    {
        var sanitized = InnerTubeSession.Sanitize(input);

        Assert.DoesNotContain(secret, sanitized, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProfileBootstrapFailureCanBeRetried()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com	TRUE	/	TRUE	2147483647	SAPISID	test-sapisid\n");
        var handler = new RetryingAccountMenuHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication },
            httpClient);
        var account = new AccountHandler(session);

        await Assert.ThrowsAsync<YouTubeProtocolException>(() => account.GetProfileAsync(CancellationToken.None));
        var profile = await account.GetProfileAsync(CancellationToken.None);

        Assert.Equal("Test User", profile.DisplayName);
        Assert.Equal(2, handler.AccountMenuRequests);
    }

    [Fact]
    public async Task AccountMenuFailureDiagnosticsDescribeStructureWithoutPayloadValues()
    {
        const string secret = "diagnostic-secret-sentinel";
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            $".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\t{secret}\n");
        using var httpClient = new HttpClient(new SignedOutAccountMenuHandler(secret));
        using var session = new InnerTubeSession(
            new YouTubeClientOptions
            {
                Authentication = authentication,
                InnerTube = new InnerTubeOptions { AuthUser = 2, PageId = "private-page" }
            },
            httpClient);

        var exception = await Assert.ThrowsAsync<AuthenticationExpiredException>(() =>
            new AccountHandler(session).GetProfileAsync(CancellationToken.None));
        var message = exception.Message;

        Assert.Contains("popup", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("signInEndpointPresent=true", message, StringComparison.Ordinal);
        Assert.Contains("unknownPopupRenderer", message, StringComparison.Ordinal);
        Assert.Contains("responseContext.mainAppWebResponseContext.loggedOut=true", message, StringComparison.Ordinal);
        Assert.Contains("responseStatus=200", message, StringComparison.Ordinal);
        Assert.Contains("authUser=2", message, StringComparison.Ordinal);
        Assert.Contains("pageIdPresent=true", message, StringComparison.Ordinal);
        Assert.Contains("authorizationPresent=true", message, StringComparison.Ordinal);
        Assert.Contains("SAPISID", message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-page", message, StringComparison.Ordinal);
        Assert.DoesNotContain("malicious", message, StringComparison.Ordinal);
    }

    private sealed class SignedOutAccountMenuHandler(string secret) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Post)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
                });

            const string hostileName = "malicious\nAuthorization: bearer-secret";
            var content = JsonSerializer.Serialize(new
            {
                actions = new object[]
                {
                    new Dictionary<string, object> { ["unrecognizedAction"] = new Dictionary<string, string> { [hostileName] = secret } },
                    new
                    {
                        openPopupAction = new
                        {
                            popup = new
                            {
                                unknownPopupRenderer = new { unexpectedValue = secret },
                                multiPageMenuRenderer = new
                                {
                                    sections = new[]
                                    {
                                        new
                                        {
                                            multiPageMenuSectionRenderer = new
                                            {
                                                items = new[]
                                                {
                                                    new
                                                    {
                                                        compactLinkRenderer = new
                                                        {
                                                            navigationEndpoint = new
                                                            {
                                                                signInEndpoint = new
                                                                {
                                                                    urlEndpoint = new
                                                                    {
                                                                        url = $"https://private.invalid/?token={secret}"
                                                                    }
                                                                }
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                },
                                header = new
                                {
                                    unknownHeaderRenderer = new { text = new { simpleText = secret } }
                                }
                            }
                        }
                    }
                },
                responseContext = new { mainAppWebResponseContext = new { loggedOut = true } },
                privateScalar = secret
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task AccountProfileRejectsLoggedOutEvenWhenProfileDataIsPresent()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        using var httpClient = new HttpClient(new HomeResponseHandler(
            """{"responseContext":{"loggedOut":true},"actions":[{"openPopupAction":{"popup":{"multiPageMenuRenderer":{"header":{"accountHeaderRenderer":{"accountName":{"simpleText":"Stale profile"}}}}}}}]}"""));
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication }, httpClient);

        await Assert.ThrowsAsync<AuthenticationExpiredException>(() =>
            new AccountHandler(session).GetProfileAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AuthenticatedHomeRejectsExplicitLoggedOutOnInitialAndContinuationPages()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        using var initialClient = new HttpClient(new HomeResponseHandler(
            """{"responseContext":{"loggedOut":true}}"""));
        using var initialSession = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication }, initialClient);
        var initialFeeds = new FeedsHandler(initialSession);
        await Assert.ThrowsAsync<AuthenticationExpiredException>(() =>
            initialFeeds.GetHomePageAsync(CancellationToken.None));

        using var continuationClient = new HttpClient(new HomeResponseHandler(
            """{"responseContext":{"mainAppWebResponseContext":{"loggedOut":true}}}"""));
        using var continuationSession = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication }, continuationClient);
        var continuationFeeds = new FeedsHandler(continuationSession);
        await Assert.ThrowsAsync<AuthenticationExpiredException>(() =>
            continuationFeeds.GetHomePageAsync(new HomeContinuation("home-token"), CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"responseContext":{"loggedOut":false}}""")]
    [InlineData("""{"responseContext":{"loggedOut":"true"}}""")]
    [InlineData("{}")]
    public async Task AuthenticatedHomeDoesNotTreatFalseOrUnknownLoggedOutAsExpired(string response)
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        using var httpClient = new HttpClient(new HomeResponseHandler(response));
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication }, httpClient);

        var page = await new FeedsHandler(session).GetHomePageAsync(CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task AnonymousHomeRemainsUsableWhenResponseReportsLoggedOut()
    {
        using var httpClient = new HttpClient(new HomeResponseHandler(
            """{"responseContext":{"mainAppWebResponseContext":{"loggedOut":true}}}"""));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        var page = await new FeedsHandler(session).GetHomePageAsync(CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Fact]
    public void UnauthenticatedSessionThrowsOnEnsureAuthenticated()
    {
        using var session = new InnerTubeSession(new YouTubeClientOptions());
        Assert.Throws<AuthenticationRequiredException>(session.EnsureAuthenticated);
    }


    [Fact]
    public async Task UnauthenticatedClientAccountOperationsThrow()
    {
        using var client = new YouTubeClient();
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.GetProfileAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
            client.Channels.SubscribeAsync(ChannelReference.FromId(new ChannelId("UC1234567890123456789012"))));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
            client.Channels.UnsubscribeAsync(ChannelReference.FromId(new ChannelId("UC1234567890123456789012"))));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.GetSubscriptionsFeedPageAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.GetSubscribedChannelsPageAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.GetHistoryPageAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Playlists.GetMinePageAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
            client.Videos.GetRatingAsync(new VideoId("dQw4w9WgXcQ")));
    }

    [Fact]
    public async Task AccountProfileAcceptsRenamedAccountHeaderRenderer()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        var handler = new AccountMenuHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication },
            httpClient);


        var profile = await new AccountHandler(session).GetProfileAsync(CancellationToken.None);

        Assert.Equal("Test User", profile.DisplayName);
        Assert.Equal("@testuser", profile.Handle);
    }
    private sealed class RetryingAccountMenuHandler : HttpMessageHandler
    {
        public int AccountMenuRequests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                AccountMenuRequests++;
                var content = AccountMenuRequests == 1
                    ? "{}"
                    : """{"actions":[{"openPopupAction":{"popup":{"multiPageMenuRenderer":{"header":{"accountHeaderRenderer":{"accountName":{"simpleText":"Test User"},"channelHandle":{"simpleText":"@testuser"}}}}}}}]}""";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(content, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
            });
        }
    }

    private sealed class AccountMenuHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"actions":[{"openPopupAction":{"popup":{"multiPageMenuRenderer":{"header":{"accountHeaderRenderer":{"accountName":{"simpleText":"Test User"},"channelHandle":{"simpleText":"@testuser"}}}}}}}]}""",
                        Encoding.UTF8,
                        "application/json")
                });

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html></html>", Encoding.UTF8, "text/html")
            });
        }
    }

    [Fact]
    public async Task SearchRequestWritesJsonPayload()
    {
        var handler = new CapturingHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);
        var search = new SearchHandler(session);

        await search.GetPageAsync(new Models.Search.SearchRequest("test"), CancellationToken.None);

        Assert.NotNull(handler.SearchBody);
        using var payload = JsonDocument.Parse(handler.SearchBody);
        Assert.Equal("test", payload.RootElement.GetProperty("query").GetString());
        Assert.Equal("WEB", payload.RootElement.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString());
    }

    [Fact]
    public async Task ChannelHandleResolutionRateLimitIsNotReportedAsNotFound()
    {
        using var httpClient = new HttpClient(new StatusHandler(HttpStatusCode.TooManyRequests));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        await Assert.ThrowsAsync<RateLimitedException>(() =>
            session.ResolveChannelIdAsync(ChannelReference.FromHandle("creator"), CancellationToken.None));
    }

    [Theory]
    [InlineData("""<script>var config={"channelId":"UC0000000000000000000001"};</script><link href="https://www.youtube.com/channel/UC1234567890123456789012" rel="canonical">""")]
    [InlineData("""<script>var ytInitialData={"contents":{"channelId":"UC0000000000000000000001"},"metadata":{"channelMetadataRenderer":{"externalId":"UC1234567890123456789012"}}};</script>""")]
    public async Task ChannelHandleResolutionUsesThePageOwnerRatherThanTheFirstChannelId(string html)
    {
        using var httpClient = new HttpClient(new StatusHandler(HttpStatusCode.OK, html));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        var id = await session.ResolveChannelIdAsync(ChannelReference.FromHandle("creator"), CancellationToken.None);

        Assert.Equal("UC1234567890123456789012", id.Value);
    }

    [Fact]
    public async Task ChannelHandleResolutionDoesNotUseAnUnrelatedChannelId()
    {
        using var httpClient = new HttpClient(new StatusHandler(HttpStatusCode.OK,
            """<script>var ytInitialData={"contents":{"channelId":"UC0000000000000000000001"}};</script>"""));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            session.ResolveChannelIdAsync(ChannelReference.FromHandle("creator"), CancellationToken.None));
    }

    [Fact]
    public async Task UnavailableChannelSortDoesNotReturnNewestVideos()
    {
        using var httpClient = new HttpClient(new StatusHandler(HttpStatusCode.OK, "{}"));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        await Assert.ThrowsAsync<ResourceUnavailableException>(() =>
            new ChannelsHandler(session).GetVideosPageAsync(
                ChannelReference.FromId(new ChannelId("UC1234567890123456789012")),
                Models.Enums.ChannelVideoSort.Popular,
                CancellationToken.None));
    }

    [Fact]
    public async Task TranscriptCaptionRetrievalFailureIsNotReportedAsEmptyTranscript()
    {
        using var httpClient = new HttpClient(new StatusHandler(HttpStatusCode.ServiceUnavailable, "{}"));
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        await Assert.ThrowsAsync<YouTubeRequestException>(() =>
            new VideosHandler(session).GetTranscriptAsync(
                new VideoId("dQw4w9WgXcQ"), new TranscriptTrackId("en"), CancellationToken.None));
    }

    private sealed class StatusHandler(HttpStatusCode statusCode, string content = "") : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
        }
    }
    private sealed class HomeResponseHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    request.Method == HttpMethod.Post ? content : "<html></html>",
                    Encoding.UTF8,
                    request.Method == HttpMethod.Post ? "application/json" : "text/html")
            });
        }
    }


    [Fact]
    public async Task ProfileCacheIsSharedAcrossAccountFeedsAndPlaylistsHandlers()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        var handler = new CountingEndpointHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication },
            httpClient);

        var feeds = new FeedsHandler(session);
        var playlists = new PlaylistsHandler(session);
        var account = new AccountHandler(session);

        await Task.WhenAll(
            feeds.GetSubscriptionsPageAsync(CancellationToken.None),
            feeds.GetSubscribedChannelsPageAsync(CancellationToken.None),
            feeds.GetHistoryPageAsync(CancellationToken.None),
            playlists.GetMinePageAsync(CancellationToken.None),
            account.GetProfileAsync(CancellationToken.None));

        // Subsequent calls also reuse the session-cached profile
        await feeds.GetSubscriptionsPageAsync(CancellationToken.None);
        await playlists.GetMinePageAsync(CancellationToken.None);

        Assert.Equal(1, handler.Count("account/account_menu"));
        Assert.Equal(1, handler.Count("GET /"));
    }

    [Fact]
    public async Task VideoPlayerAndNextResponsesAreCoalescedAndCacheExpiresWithTtl()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        var timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var handler = new CountingEndpointHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(
            new YouTubeClientOptions { Authentication = authentication, TimeProvider = timeProvider },
            httpClient);

        var videos = new VideosHandler(session);
        var ratings = new RatingsHandler(session);
        var comments = new CommentsHandler(session);
        var videoId = new VideoId("dQw4w9WgXcQ");

        var videoTask = videos.GetAsync(videoId, CancellationToken.None);
        var progressTask = videos.GetPlaybackProgressAsync(videoId, CancellationToken.None);
        var ratingTask = ratings.GetAsync(videoId, CancellationToken.None);
        var commentsTask = comments.GetThreadsPageAsync(videoId, Models.Enums.CommentSort.Top, CancellationToken.None);

        await Task.WhenAll(videoTask, progressTask, ratingTask, commentsTask);

        var video = await videoTask;
        Assert.Equal(Models.Enums.VideoRating.Like, await ratingTask);
        Assert.Equal(1, handler.Count("player"));
        Assert.Equal(1, handler.Count("next"));

        // Rating mutation invalidates cached /next for this video
        await ratings.SetAsync(videoId, Models.Enums.VideoRating.None, CancellationToken.None);
        _ = await ratings.GetAsync(videoId, CancellationToken.None);
        Assert.Equal(2, handler.Count("next"));

        // Advancing past 20s TTL expires both /player and /next cache entries
        timeProvider.Advance(TimeSpan.FromSeconds(25));
        _ = await videos.GetAsync(videoId, CancellationToken.None);
        Assert.Equal(2, handler.Count("player"));
        Assert.Equal(3, handler.Count("next"));
    }

    [Fact]
    public async Task ReplayHeatmapUsesWatchDataAndAttachedVideoReusesItsTimeline()
    {
        var handler = new CountingEndpointHandler(nextResponse:
            """
            {
              "frameworkUpdates": {"entityBatchUpdate": {"mutations": [{"payload": {
                "macroMarkersListEntity": {
                  "externalVideoId": "dQw4w9WgXcQ",
                  "markersList": {
                    "markerType": "MARKER_TYPE_HEATMAP",
                    "markers": [{"startMillis": "0", "durationMillis": "2140", "intensityScoreNormalized": 1}]
                  }
                }
              }}]}}
            }
            """);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http, new YouTubeClientOptions { TimeProvider = clock });
        const string url = "https://youtu.be/dQw4w9WgXcQ";

        var heatmap = Assert.IsType<Models.Videos.VideoReplayHeatmap>(await client.Videos.GetReplayHeatmapAsync(url));
        Assert.Equal(TimeSpan.FromMilliseconds(2140), heatmap.HighestIntensitySegment?.Duration);
        Assert.Equal(0, handler.Count("player"));
        Assert.Equal(1, handler.Count("next"));

        var video = await client.Videos.GetAsync(VideoId.Parse(url));
        Assert.NotNull(video.ReplayHeatmap);
        Assert.Equal(1, handler.Count("player"));
        Assert.Equal(1, handler.Count("next"));

        clock.Advance(TimeSpan.FromSeconds(25));
        Assert.Same(video.ReplayHeatmap, await video.GetReplayHeatmapAsync());
        Assert.Equal(1, handler.Count("next"));
    }

    [Fact]
    public async Task ReplayHeatmapDistinguishesUnavailableDataFromRequestFailure()
    {
        var unavailable = new CountingEndpointHandler(nextResponse: """{"contents":{}}""");
        using var unavailableHttp = new HttpClient(unavailable);
        using var unavailableClient = new YouTubeClient(unavailableHttp);
        var id = VideoId.Parse("dQw4w9WgXcQ");
        Assert.Null(await unavailableClient.Videos.GetReplayHeatmapAsync(id));

        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var failed = new CountingEndpointHandler(nextStatus: HttpStatusCode.ServiceUnavailable);
        using var failedHttp = new HttpClient(failed);
        using var failedClient = new YouTubeClient(failedHttp, new YouTubeClientOptions { TimeProvider = clock });
        var video = await failedClient.Videos.GetAsync(id);
        Assert.Null(video.ReplayHeatmap);
        await Assert.ThrowsAsync<YouTubeRequestException>(() => video.GetReplayHeatmapAsync());
        await Assert.ThrowsAsync<YouTubeRequestException>(() => failedClient.Videos.GetReplayHeatmapAsync(id));
    }

    [Fact]
    public async Task AttachedVideoReusesKnownAbsenceAfterCacheExpiration()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var handler = new CountingEndpointHandler(nextResponse: """{"contents":{}}""");
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http, new YouTubeClientOptions { TimeProvider = clock });

        var video = await client.Videos.GetAsync("dQw4w9WgXcQ");
        clock.Advance(TimeSpan.FromSeconds(25));

        Assert.Null(await video.GetReplayHeatmapAsync());
        Assert.Equal(1, handler.Count("next"));
    }

    [Fact]
    public async Task ChannelHandleResolutionAndHeaderMetadataAreCachedAcrossHandlers()
    {
        var handler = new CountingEndpointHandler();
        using var httpClient = new HttpClient(handler);
        using var session = new InnerTubeSession(new YouTubeClientOptions(), httpClient);
        var channels = new ChannelsHandler(session);
        var handleRef = ChannelReference.FromHandle("creator");

        var videosPage = await channels.GetVideosPageAsync(
            handleRef, Models.Enums.ChannelVideoSort.Newest, CancellationToken.None);
        var channel = await channels.GetAsync(handleRef, CancellationToken.None);

        Assert.NotNull(videosPage);
        Assert.Equal("Creator Channel", channel.Title);
        Assert.Equal("UC1234567890123456789012", channel.Id.Value);
        Assert.Equal(1, handler.Count("GET /@creator"));
        Assert.Equal(1, handler.Count("browse"));
    }

    [Fact]
    public async Task PublicChannelVideoMethodsExposeRendererPlaybackProgressOnEachItem()
    {
        using var httpClient = new HttpClient(new ChannelVideosProgressHandler());
        using var client = new YouTubeClient(httpClient);

        var page = await client.Channels.GetVideosPageAsync("UC1234567890123456789012");
        var videos = new List<Models.Videos.VideoSummary>();
        await foreach (var video in client.Channels.GetVideosAsync("UC1234567890123456789012"))
            videos.Add(video);

        var pageVideo = Assert.Single(page.Items);
        Assert.Equal("dQw4w9WgXcQ", pageVideo.Id.Value);
        Assert.Equal(TimeSpan.FromSeconds(37), pageVideo.PlaybackProgress?.ResumePosition);

        Assert.Equal(TimeSpan.FromSeconds(37), Assert.Single(videos).PlaybackProgress?.ResumePosition);
    }

    private sealed class ChannelVideosProgressHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var content = request.Method == HttpMethod.Get
                ? """
                  <html>"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"</html>
                  """
                : """
                  {
                    "contents": {
                      "twoColumnBrowseResultsRenderer": {
                        "tabs": [{
                          "tabRenderer": {
                            "content": {
                              "richGridRenderer": {
                                "contents": [{
                                  "richItemRenderer": {
                                    "content": {
                                      "videoRenderer": {
                                        "videoId": "dQw4w9WgXcQ",
                                        "title": {"runs": [{"text": "Test video"}]},
                                        "ownerText": {"runs": [{"text": "Creator"}]},
                                        "thumbnailOverlays": [{
                                          "thumbnailOverlayResumePlaybackRenderer": {
                                            "percentDurationWatched": 31,
                                            "resumePlaybackPositionSeconds": 37
                                          }
                                        }]
                                      }
                                    }
                                  }
                                }]
                              }
                            }
                          }
                        }]
                      }
                    }
                  }
                  """;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    content,
                    Encoding.UTF8,
                    request.Method == HttpMethod.Get ? "text/html" : "application/json")
            });
        }
    }

    [Fact]
    public async Task SharedBootstrapCacheDeduplicatesAcrossSessionsSharingHttpClient()
    {
        var handler = new CountingEndpointHandler();
        using var httpClient = new HttpClient(handler);
        using var session1 = new InnerTubeSession(new YouTubeClientOptions(), httpClient);
        using var session2 = new InnerTubeSession(new YouTubeClientOptions(), httpClient);

        await Task.WhenAll(
            new SearchHandler(session1).GetPageAsync(new Models.Search.SearchRequest("one"), CancellationToken.None),
            new SearchHandler(session2).GetPageAsync(new Models.Search.SearchRequest("two"), CancellationToken.None));

        Assert.Equal(1, handler.Count("GET /"));

        session1.InvalidateBootstrap();
        await new SearchHandler(session2).GetPageAsync(new Models.Search.SearchRequest("three"), CancellationToken.None);
        Assert.Equal(2, handler.Count("GET /"));
    }

    [Fact]
    public async Task WarmupAndPersistentBootstrapCacheReusePlayerJsAcrossClients()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ytapi-perf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var cachePath = Path.Combine(tempDir, "bootstrap.json");
        try
        {
            const string playerJs = """
                var signatureTimestamp = 20500;
                var _yt_player = {};
                (function(g) {
                    var window = this;
                    g.P = function(u, b) {
                        this.params = {};
                        this.set = function(k, v) { this.params[k] = v; };
                        this.get = function(k) { return this.params[k]; };
                    };
                    fn = function(a, b, c) {
                        a = new g.P(a, !0);
                        a.set("alr", "yes");
                        c && a.set(b, "ok_" + c);
                        return a;
                    };
                })(_yt_player);
                """;

            var bootstrapFetches = 0;
            var playerJsFetches = 0;
            HttpMessageHandler CreateHandler() => new LambdaHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == "/")
                {
                    Interlocked.Increment(ref bootstrapFetches);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """<html>"INNERTUBE_API_KEY":"k1","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00","jsUrl":"/s/player/abc123/base.js"</html>""",
                            Encoding.UTF8, "text/html")
                    };
                }

                if (path == "/s/player/abc123/base.js")
                {
                    Interlocked.Increment(ref playerJsFetches);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(playerJs, Encoding.UTF8, "application/javascript")
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using (var http1 = new HttpClient(CreateHandler()))
            using (var client1 = new YouTubeClient(http1, new YouTubeClientOptions { BootstrapCacheFilePath = cachePath }))
            {
                await client1.WarmupAsync();
            }

            Assert.Equal(1, bootstrapFetches);
            Assert.Equal(1, playerJsFetches);

            // Second client with a separate HttpClient (cold in-memory caches) should load both
            // bootstrap (including PlayerJsUrl) and player JS directly from disk without HTTP fetches.
            using (var http2 = new HttpClient(CreateHandler()))
            using (var client2 = new YouTubeClient(http2, new YouTubeClientOptions { BootstrapCacheFilePath = cachePath }))
            {
                await client2.WarmupAsync();
            }

            Assert.Equal(1, bootstrapFetches);
            Assert.Equal(1, playerJsFetches);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task ChannelBrowsePopulatesIsSubscribedForAuthenticatedSessions()
    {
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        const string browseJson = """
            {
              "header": {
                "c4TabbedHeaderRenderer": {
                  "title": "Creator",
                  "subscribeButton": {
                    "subscribeButtonRenderer": { "subscribed": true }
                  }
                }
              },
              "metadata": {
                "channelMetadataRenderer": {
                  "externalId": "UC1234567890123456789012"
                }
              }
            }
            """;

        using var authHttp = new HttpClient(new HomeResponseHandler(browseJson));
        using var authClient = new YouTubeClient(authHttp, new YouTubeClientOptions { Authentication = authentication });
        var authChannel = await authClient.Channels.GetAsync("UC1234567890123456789012");
        Assert.True(authChannel.IsSubscribed);

        using var anonHttp = new HttpClient(new HomeResponseHandler(browseJson));
        using var anonClient = new YouTubeClient(anonHttp);
        var anonChannel = await anonClient.Channels.GetAsync("UC1234567890123456789012");
        Assert.Null(anonChannel.IsSubscribed);
    }

    private sealed class LambdaHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private sealed class CountingEndpointHandler(
        string? nextResponse = null, HttpStatusCode nextStatus = HttpStatusCode.OK) : HttpMessageHandler
    {
        private readonly Lock _sync = new();
        private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

        public int Count(string key)
        {
            lock (_sync)
            {
                return _counts.GetValueOrDefault(key);
            }
        }

        private void Increment(string key)
        {
            lock (_sync)
            {
                _counts[key] = _counts.GetValueOrDefault(key) + 1;
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            if (request.Method == HttpMethod.Get)
            {
                Increment($"GET {path}");
                if (path.StartsWith("/@", StringComparison.Ordinal))
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """<html><link rel="canonical" href="https://www.youtube.com/channel/UC1234567890123456789012"></html>""",
                            Encoding.UTF8, "text/html")
                    };

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """<html>"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"</html>""",
                        Encoding.UTF8, "text/html")
                };
            }

            // Read request content to verify pooled ReadOnlyMemoryContent is readable
            _ = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            const string prefix = "/youtubei/v1/";
            var endpoint = path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : path;
            Increment(endpoint);

            var json = endpoint switch
            {
                "account/account_menu" =>
                    """{"actions":[{"openPopupAction":{"popup":{"multiPageMenuRenderer":{"header":{"accountHeaderRenderer":{"accountName":{"simpleText":"Test User"},"channelHandle":{"simpleText":"@testuser"}}}}}}}]}""",
                "player" =>
                    """
                    {
                      "playabilityStatus": {"status": "OK"},
                      "videoDetails": {
                        "videoId": "dQw4w9WgXcQ",
                        "title": "Test Video",
                        "author": "Creator Channel",
                        "channelId": "UC1234567890123456789012",
                        "lengthSeconds": "120"
                      },
                      "playbackTracking": {
                        "videostatsPlaybackUrl": {"baseUrl": "https://s.youtube.com/api/stats/playback?ns=yt"},
                        "videostatsWatchtimeUrl": {"baseUrl": "https://s.youtube.com/api/stats/watchtime?ns=yt"},
                        "videostatsDelayplayUrl": {"baseUrl": "https://s.youtube.com/api/stats/delayplay?ns=yt"},
                        "atrUrl": {"baseUrl": "http://insecure.invalid/atr"}
                      }
                    }
                    """,
                "next" => nextResponse ??
                    """
                    {
                      "contents": {
                        "twoColumnWatchNextResults": {
                          "results": {
                            "results": {
                              "contents": [
                                {
                                  "videoPrimaryInfoRenderer": {
                                    "title": {"simpleText": "Test Video"},
                                    "videoActions": {
                                      "menuRenderer": {
                                        "topLevelButtons": [{
                                          "segmentedLikeDislikeButtonViewModel": {
                                            "likeButtonViewModel": {
                                              "likeButtonViewModel": {
                                                "toggleButtonViewModel": {
                                                  "toggleButtonViewModel": {
                                                    "isTogglingDisabled": false,
                                                    "defaultButtonViewModel": {
                                                      "buttonViewModel": {
                                                        "onTap": {
                                                          "innertubeCommand": {
                                                            "likeEndpoint": {
                                                              "status": "LIKE",
                                                              "target": {"videoId": "dQw4w9WgXcQ"},
                                                              "likeParams": "like-p"
                                                            }
                                                          }
                                                        }
                                                      }
                                                    },
                                                    "toggledButtonViewModel": {
                                                      "buttonViewModel": {
                                                        "onTap": {
                                                          "innertubeCommand": {
                                                            "likeEndpoint": {
                                                              "status": "INDIFFERENT",
                                                              "target": {"videoId": "dQw4w9WgXcQ"},
                                                              "removeLikeParams": "unlike-p"
                                                            }
                                                          }
                                                        }
                                                      }
                                                    }
                                                  }
                                                }
                                              }
                                            },
                                            "likeStatusEntity": {"likeStatus": "LIKE"}
                                          }
                                        }]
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
                    """,
                "like/removelike" or "like/like" or "like/dislike" => """{"commandProcessed":true}""",
                "browse" =>
                    """
                    {
                      "header": {
                        "pageHeaderRenderer": {
                          "pageTitle": "Creator Channel"
                        }
                      },
                      "metadata": {
                        "channelMetadataRenderer": {
                          "externalId": "UC1234567890123456789012"
                        }
                      }
                    }
                    """,
                _ => "{}"
            };

            return new HttpResponseMessage(endpoint == "next" ? nextStatus : HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? SearchBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                SearchBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<html></html>", System.Text.Encoding.UTF8, "text/html")
            };
        }
    }

}