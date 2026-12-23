using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Notifications;

public sealed class NotificationsTests
{
    private const string SampleChannelId = "UCBR8-60-B28hp2BmDPdntcQ";
    private const string SampleVideoId = "dQw4w9WgXcQ";
    private const string SamplePostId = "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh";
    private const string SamplePlaylistId = "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4";
    private const string SampleCommentId = "UgxKRE2N6abc1234567890";

    [Fact]
    public async Task UnauthenticatedCallsThrowAuthenticationRequiredException()
    {
        var handler = new StubNotificationHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.Notifications.GetUnreadCountAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.Notifications.GetPageAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.Notifications.HideAsync("notif-1"));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.Notifications.MarkAsReadAsync("notif-1"));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Account.Notifications.MuteChannelAsync("notif-1"));
    }

    [Fact]
    public async Task GetUnreadCountAsyncParsesActionCount()
    {
        var handler = new StubNotificationHandler
        {
            UnseenCountResponse = """
            {
              "responseContext": {},
              "actions": [
                {
                  "updateNotificationsUnseenCountAction": {
                    "unseenCount": 7
                  }
                }
              ]
            }
            """
        };

        using var client = CreateAuthenticatedClient(handler);
        var count = await client.Account.Notifications.GetUnreadCountAsync();

        Assert.Equal(7, count);
        Assert.Contains(handler.Requests, r => r.Endpoint == "notification/get_unseen_count");
    }

    [Fact]
    public async Task GetUnreadCountAsyncSupportsRootCountAndZeroFallback()
    {
        var handler = new StubNotificationHandler
        {
            UnseenCountResponse = """{ "responseContext": {}, "unseenCount": 3 }"""
        };

        using var client = CreateAuthenticatedClient(handler);
        Assert.Equal(3, await client.Account.Notifications.GetUnreadCountAsync());

        handler.UnseenCountResponse = """{ "responseContext": {} }""";
        Assert.Equal(0, await client.Account.Notifications.GetUnreadCountAsync());
    }

    [Fact]
    public async Task GetUnreadCountAsyncThrowsAuthenticationExpiredWhenLoggedOut()
    {
        var handler = new StubNotificationHandler
        {
            UnseenCountResponse = """
            {
              "responseContext": {
                "mainAppWebResponseContext": { "loggedOut": true }
              }
            }
            """
        };

        using var client = CreateAuthenticatedClient(handler);
        await Assert.ThrowsAsync<AuthenticationExpiredException>(() => client.Account.Notifications.GetUnreadCountAsync());
    }

    [Fact]
    public async Task GetPageAsyncParsesSectionsTargetsThumbnailsAndCapabilities()
    {
        var handler = new StubNotificationHandler();
        using var client = CreateAuthenticatedClient(handler);

        var page = await client.Account.Notifications.GetPageAsync();

        Assert.Equal(5, page.Items.Count);
        Assert.NotNull(page.Next);
        Assert.Equal("next-page-token-1", page.Next.Token);
        Assert.Equal(SampleChannelId, page.Next.ProfileId);

        // 1. Video upload notification with start time, linked comment, read=false, all 3 actions
        var videoNotif = page.Items[0];
        Assert.Equal("notif-video-1", videoNotif.Id.Value);
        Assert.Equal("Creator uploaded: Deep Dive", videoNotif.Message);
        Assert.Equal("2 hours ago", videoNotif.SentText);
        Assert.NotNull(videoNotif.SentAt);
        Assert.False(videoNotif.IsRead);
        Assert.Equal("Important", videoNotif.SectionTitle);
        Assert.NotNull(videoNotif.ChannelAvatar);
        Assert.Single(videoNotif.Thumbnails);
        Assert.True(videoNotif.CanMarkAsRead);
        Assert.True(videoNotif.CanHide);
        Assert.True(videoNotif.CanMuteChannel);
        var videoTarget = Assert.IsType<VideoNotificationTarget>(videoNotif.Target);
        Assert.Equal(SampleVideoId, videoTarget.VideoId.Value);
        Assert.Equal(TimeSpan.FromSeconds(42), videoTarget.Start);
        Assert.Equal(SampleCommentId, videoTarget.LinkedCommentId?.Value);
        Assert.Equal(videoTarget.Url, videoNotif.Url);

        // 2. Post comment notification
        var postNotif = page.Items[1];
        Assert.Equal("notif-post-2", postNotif.Id.Value);
        Assert.True(postNotif.IsRead);
        Assert.Equal("Important", postNotif.SectionTitle);
        var postTarget = Assert.IsType<PostNotificationTarget>(postNotif.Target);
        Assert.Equal(SamplePostId, postTarget.PostId.Value);
        Assert.Equal(SampleCommentId, postTarget.LinkedCommentId?.Value);

        // 3. Channel notification in second section
        var channelNotif = page.Items[2];
        Assert.Equal("More notifications", channelNotif.SectionTitle);
        var channelTarget = Assert.IsType<ChannelNotificationTarget>(channelNotif.Target);
        Assert.Equal(SampleChannelId, channelTarget.ChannelId.Value);

        // 4. Playlist notification
        var playlistNotif = page.Items[3];
        var playlistTarget = Assert.IsType<PlaylistNotificationTarget>(playlistNotif.Target);
        Assert.Equal(SamplePlaylistId, playlistTarget.PlaylistId.Value);

        // 5. Generic URL notification
        var urlNotif = page.Items[4];
        var urlTarget = Assert.IsType<UrlNotificationTarget>(urlNotif.Target);
        Assert.Equal(new Uri("https://www.youtube.com/account_notifications"), urlTarget.Url);
    }

    [Fact]
    public async Task GetAsyncStreamsAcrossPagesUsingCtokenContinuation()
    {
        var handler = new StubNotificationHandler();
        using var client = CreateAuthenticatedClient(handler);

        var all = new List<Notification>();
        await foreach (var item in client.Account.Notifications.GetAsync())
            all.Add(item);

        Assert.Equal(6, all.Count);
        Assert.Equal("notif-page2-1", all[5].Id.Value);

        var menuRequests = handler.Requests.Where(r => r.Endpoint == "notification/get_notification_menu").ToList();
        Assert.Equal(2, menuRequests.Count);
        Assert.Contains("NOTIFICATIONS_MENU_REQUEST_TYPE_INBOX", menuRequests[0].Body, StringComparison.Ordinal);
        Assert.Contains("\"ctoken\":\"next-page-token-1\"", menuRequests[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContinuationExportImportRoundtripsAndRejectsWrongRouteOrProfile()
    {
        var handler = new StubNotificationHandler();
        using var client = CreateAuthenticatedClient(handler);

        var page1 = await client.Account.Notifications.GetPageAsync();
        Assert.NotNull(page1.Next);

        var exported = page1.Next.Export();
        var imported = NotificationsContinuation.Import(exported);
        Assert.Equal(page1.Next.Token, imported.Token);
        Assert.Equal(page1.Next.ProfileId, imported.ProfileId);

        // Wrong route
        Assert.Throws<FormatException>(() => HistoryContinuation.Import(exported));

        // Different profile
        var otherProfileHandler = new StubNotificationHandler
        {
            ProfileChannelId = "UC0000000000000000000001"
        };
        using var otherClient = CreateAuthenticatedClient(otherProfileHandler);
        await Assert.ThrowsAsync<PermissionDeniedException>(() =>
            otherClient.Account.Notifications.GetPageAsync(imported));
    }

    [Fact]
    public async Task BoundNotificationActionsExecuteExpectedInnerTubeRequests()
    {
        var handler = new StubNotificationHandler();
        using var client = CreateAuthenticatedClient(handler);

        var page = await client.Account.Notifications.GetPageAsync();
        var notif = page.Items[0];

        await notif.MarkAsReadAsync();
        await notif.HideAsync();
        await notif.MuteChannelAsync();

        var interactions = handler.Requests
            .Where(r => r.Endpoint == "notification/record_interactions")
            .Select(r => r.Body)
            .ToList();
        Assert.Equal(2, interactions.Count);
        Assert.Contains("click-interaction-token", interactions[0], StringComparison.Ordinal);
        Assert.Contains("hide-interaction-token", interactions[1], StringComparison.Ordinal);

        var prefRequests = handler.Requests
            .Where(r => r.Endpoint == "notification/modify_channel_preference")
            .Select(r => r.Body)
            .ToList();
        Assert.Single(prefRequests);
        Assert.Contains("mute-channel-params", prefRequests[0], StringComparison.Ordinal);
        Assert.Contains(SampleChannelId, prefRequests[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task IdBasedActionsFindNotificationAcrossPagesAndThrowWhenMissing()
    {
        var handler = new StubNotificationHandler();
        using var client = CreateAuthenticatedClient(handler);

        // Found on page 2, uses feedbackEndpoint for hide
        await client.Account.Notifications.HideAsync("notif-page2-1");
        var feedbackReq = Assert.Single(handler.Requests, r => r.Endpoint == "feedback");
        Assert.Contains("hide-feedback-token-page2", feedbackReq.Body, StringComparison.Ordinal);

        // Missing ID throws ResourceNotFoundException
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            client.Account.Notifications.HideAsync("does-not-exist"));
    }

    [Fact]
    public void NotificationIdValueTypeValidatesAndCompares()
    {
        var id = NotificationId.Parse("  abc-123  ");
        Assert.Equal("abc-123", id.Value);
        Assert.Equal("abc-123", (string)id);
        Assert.True(NotificationId.TryParse("xyz", out var other));
        Assert.True(id < other);
        Assert.False(NotificationId.TryParse("   ", out _));
        Assert.Throws<FormatException>(() => NotificationId.Parse(" "));
        Assert.Throws<ArgumentException>(() => new NotificationId(""));
    }

    private static YouTubeClient CreateAuthenticatedClient(HttpMessageHandler handler)
    {
        var auth = YouTubeCookieAuthentication.FromCookies([
            new Cookie("SAPISID", "test-sapisid", "/", ".youtube.com"),
            new Cookie("SID", "test-sid", "/", ".youtube.com")
        ]);
        var http = new HttpClient(handler);
        return new YouTubeClient(http, new YouTubeClientOptions { Authentication = auth });
    }

    private sealed class StubNotificationHandler : HttpMessageHandler
    {
        public string ProfileChannelId { get; set; } = SampleChannelId;
        public string UnseenCountResponse { get; set; } = """{ "responseContext": {}, "unseenCount": 0 }""";
        public List<(string Endpoint, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """<html><script>ytcfg.set({"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00"});</script></html>""",
                        Encoding.UTF8, "text/html")
                };
            }

            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            var endpoint = path.StartsWith("/youtubei/v1/", StringComparison.OrdinalIgnoreCase)
                ? path["/youtubei/v1/".Length..]
                : path.TrimStart('/');
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;

            Requests.Add((endpoint, body));

            var responseJson = endpoint switch
            {
                "account/account_menu" => BuildAccountMenuJson(ProfileChannelId),
                "notification/get_unseen_count" => UnseenCountResponse,
                "notification/get_notification_menu" when body.Contains("next-page-token-1", StringComparison.Ordinal) => BuildPage2Json(),
                "notification/get_notification_menu" => BuildPage1Json(),
                "notification/record_interactions" => """{ "responseContext": {}, "actions": [] }""",
                "notification/modify_channel_preference" => """{ "responseContext": {}, "actions": [] }""",
                "feedback" => """{ "responseContext": {}, "feedbackResponses": [ { "isProcessed": true } ] }""",
                _ => """{ "responseContext": {} }"""
            };

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            };
        }

        private static string BuildAccountMenuJson(string channelId) => $$"""
        {
          "responseContext": {},
          "actions": [
            {
              "openPopupAction": {
                "popup": {
                  "multiPageMenuRenderer": {
                    "header": {
                      "activeAccountHeaderRenderer": {
                        "accountName": { "simpleText": "Test User" },
                        "channelHandle": { "simpleText": "@testuser" },
                        "serviceEndpoint": {
                          "browseEndpoint": { "browseId": "{{channelId}}" }
                        }
                      }
                    }
                  }
                }
              }
            }
          ]
        }
        """;

        private static string BuildPage1Json() => $$"""
        {
          "responseContext": {},
          "actions": [
            {
              "openPopupAction": {
                "popup": {
                  "multiPageMenuRenderer": {
                    "sections": [
                      {
                        "multiPageMenuNotificationSectionRenderer": {
                          "notificationSectionTitle": { "simpleText": "Important" },
                          "items": [
                            {
                              "notificationRenderer": {
                                "notificationId": "notif-video-1",
                                "shortMessage": { "simpleText": "Creator uploaded: Deep Dive" },
                                "sentTimeText": { "simpleText": "2 hours ago" },
                                "read": false,
                                "thumbnail": {
                                  "thumbnails": [
                                    { "url": "https://yt3.ggpht.com/avatar.jpg", "width": 48, "height": 48 }
                                  ]
                                },
                                "videoThumbnail": {
                                  "thumbnails": [
                                    { "url": "https://i.ytimg.com/vi/{{SampleVideoId}}/hqdefault.jpg", "width": 480, "height": 360 }
                                  ]
                                },
                                "navigationEndpoint": {
                                  "commandMetadata": {
                                    "webCommandMetadata": {
                                      "url": "/watch?v={{SampleVideoId}}&lc={{SampleCommentId}}"
                                    }
                                  },
                                  "watchEndpoint": {
                                    "videoId": "{{SampleVideoId}}",
                                    "startTimeSeconds": 42
                                  }
                                },
                                "recordClickEndpoint": {
                                  "clickTrackingParams": "click-tp",
                                  "recordNotificationInteractionsEndpoint": {
                                    "serializedInteractionsRequest": "click-interaction-token"
                                  }
                                },
                                "contextualMenu": {
                                  "menuRenderer": {
                                    "items": [
                                      {
                                        "menuServiceItemRenderer": {
                                          "text": { "runs": [ { "text": "Hide this notification" } ] },
                                          "icon": { "iconType": "EYE_OFF" },
                                          "serviceEndpoint": {
                                            "recordNotificationInteractionsEndpoint": {
                                              "serializedInteractionsRequest": "hide-interaction-token"
                                            }
                                          }
                                        }
                                      },
                                      {
                                        "menuServiceItemRenderer": {
                                          "text": { "runs": [ { "text": "Turn off all from Creator" } ] },
                                          "icon": { "iconType": "NOTIFICATIONS_OFF" },
                                          "serviceEndpoint": {
                                            "modifyChannelNotificationPreferenceEndpoint": {
                                              "params": "mute-channel-params",
                                              "channelId": "{{SampleChannelId}}"
                                            }
                                          }
                                        }
                                      }
                                    ]
                                  }
                                }
                              }
                            },
                            {
                              "notificationRenderer": {
                                "notificationId": "notif-post-2",
                                "shortMessage": { "simpleText": "Creator replied on a post" },
                                "sentTimeText": { "simpleText": "5 hours ago" },
                                "read": true,
                                "navigationEndpoint": {
                                  "commandMetadata": {
                                    "webCommandMetadata": {
                                      "url": "/post/{{SamplePostId}}?lc={{SampleCommentId}}"
                                    }
                                  },
                                  "browseEndpoint": {
                                    "browseId": "FEpost_detail",
                                    "canonicalBaseUrl": "/post/{{SamplePostId}}"
                                  }
                                }
                              }
                            }
                          ]
                        }
                      },
                      {
                        "multiPageMenuNotificationSectionRenderer": {
                          "notificationSectionTitle": { "simpleText": "More notifications" },
                          "items": [
                            {
                              "notificationRenderer": {
                                "notificationId": "notif-channel-3",
                                "shortMessage": { "simpleText": "Check out Creator" },
                                "sentTimeText": { "simpleText": "1 day ago" },
                                "read": true,
                                "navigationEndpoint": {
                                  "browseEndpoint": {
                                    "browseId": "{{SampleChannelId}}"
                                  }
                                }
                              }
                            },
                            {
                              "notificationRenderer": {
                                "notificationId": "notif-playlist-4",
                                "shortMessage": { "simpleText": "Playlist updated" },
                                "sentTimeText": { "simpleText": "2 days ago" },
                                "read": true,
                                "navigationEndpoint": {
                                  "browseEndpoint": {
                                    "browseId": "VL{{SamplePlaylistId}}"
                                  }
                                }
                              }
                            },
                            {
                              "notificationRenderer": {
                                "notificationId": "notif-url-5",
                                "shortMessage": { "simpleText": "Manage notification settings" },
                                "sentTimeText": { "simpleText": "3 days ago" },
                                "read": true,
                                "navigationEndpoint": {
                                  "commandMetadata": {
                                    "webCommandMetadata": {
                                      "url": "/account_notifications"
                                    }
                                  }
                                }
                              }
                            }
                          ],
                          "continuations": [
                            {
                              "nextContinuationData": {
                                "continuation": "next-page-token-1",
                                "clickTrackingParams": "next-tp-1"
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
          ]
        }
        """;

        private static string BuildPage2Json() => """
        {
          "responseContext": {},
          "actions": [
            {
              "appendContinuationItemsAction": {
                "continuationItems": [
                  {
                    "notificationRenderer": {
                      "notificationId": "notif-page2-1",
                      "shortMessage": { "simpleText": "Older upload" },
                      "sentTimeText": { "simpleText": "1 week ago" },
                      "read": true,
                      "contextualMenu": {
                        "menuRenderer": {
                          "items": [
                            {
                              "menuServiceItemRenderer": {
                                "text": { "simpleText": "Hide this notification" },
                                "icon": { "iconType": "EYE_OFF" },
                                "serviceEndpoint": {
                                  "feedbackEndpoint": {
                                    "feedbackToken": "hide-feedback-token-page2"
                                  }
                                }
                              }
                            }
                          ]
                        }
                      }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;
    }
}
