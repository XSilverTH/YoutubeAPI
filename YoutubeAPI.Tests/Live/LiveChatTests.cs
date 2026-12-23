using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Live;

namespace YoutubeAPI.Tests.Live;

public sealed class LiveChatTests
{
    private const string SampleVideoId = "jfKfPfyJRdk";

    [Fact]
    public void LiveChatParserParsesAllPolymorphicEventTypes()
    {
        var payload = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "continuations": [
                    { "invalidationContinuationData": { "continuation": "NEXT_CHAT_TOK", "timeoutMs": 3000 } }
                  ],
                  "actions": [
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatTextMessageRenderer": {
                            "id": "msg_1",
                            "timestampUsec": "1735000000000000",
                            "authorName": { "simpleText": "ModUser" },
                            "authorExternalChannelId": "UC1111111111111111111111",
                            "authorPhoto": { "thumbnails": [{ "url": "https://yt4.ggpht.com/a.jpg", "width": 32, "height": 32 }] },
                            "authorBadges": [
                              { "liveChatAuthorBadgeRenderer": { "tooltip": "Moderator", "icon": { "iconType": "MODERATOR" } } },
                              { "liveChatAuthorBadgeRenderer": { "tooltip": "Member (1 year)", "customThumbnail": { "thumbnails": [{ "url": "https://yt4.ggpht.com/m.png", "width": 16, "height": 16 }] } } }
                            ],
                            "message": {
                              "runs": [
                                { "text": "Hello " },
                                { "emoji": { "emojiId": "custom_1", "shortcuts": [":wave:"], "isCustomEmoji": true, "image": { "thumbnails": [{ "url": "https://yt3.ggpht.com/e.png" }], "accessibility": { "accessibilityData": { "label": "wave" } } } } }
                              ]
                            }
                          }
                        }
                      }
                    },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatPaidMessageRenderer": {
                            "id": "sc_1",
                            "timestampUsec": "1735000001000000",
                            "authorName": { "simpleText": "Supporter" },
                            "purchaseAmountText": { "simpleText": "$25.00" },
                            "headerBackgroundColor": 4294945280,
                            "bodyBackgroundColor": 4294953984,
                            "message": { "runs": [{ "text": "Great stream!" }] }
                          }
                        }
                      }
                    },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatPaidStickerRenderer": {
                            "id": "st_1",
                            "authorName": { "simpleText": "StickerFan" },
                            "purchaseAmountText": { "simpleText": "€5.00" },
                            "sticker": { "thumbnails": [{ "url": "https://lh3.googleusercontent.com/s.png", "width": 72, "height": 72 }], "accessibility": { "accessibilityData": { "label": "Dancing pear" } } }
                          }
                        }
                      }
                    },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatMembershipItemRenderer": {
                            "id": "mem_1",
                            "authorName": { "simpleText": "LongtimeMember" },
                            "headerPrimaryText": { "runs": [{ "text": "Member for 12 months" }] },
                            "headerSubtext": { "simpleText": "Gold Tier" },
                            "message": { "runs": [{ "text": "One whole year!" }] }
                          }
                        }
                      }
                    },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatSponsorshipsGiftPurchaseAnnouncementRenderer": {
                            "id": "gift_1",
                            "authorExternalChannelId": "UC2222222222222222222222",
                            "header": {
                              "liveChatSponsorshipsHeaderRenderer": {
                                "authorName": { "simpleText": "GenerousViewer" },
                                "primaryText": { "runs": [{ "text": "Gifted 5 Lofi Girl memberships" }] }
                              }
                            }
                          }
                        }
                      }
                    },
                    {
                      "addBannerToLiveChatCommand": {
                        "bannerRenderer": {
                          "liveChatBannerRenderer": {
                            "actionId": "banner_1",
                            "header": { "liveChatBannerHeaderRenderer": { "text": { "runs": [{ "text": "Pinned by Lofi Girl" }] } } },
                            "contents": {
                              "liveChatTextMessageRenderer": {
                                "id": "pin_msg_1",
                                "authorName": { "simpleText": "Lofi Girl" },
                                "message": { "runs": [{ "text": "Welcome everyone!" }] }
                              }
                            }
                          }
                        }
                      }
                    },
                    { "removeBannerForLiveChatCommand": { "targetActionId": "banner_1" } },
                    { "markChatItemAsDeletedAction": { "targetItemId": "msg_1", "deletedStateMessage": { "runs": [{ "text": "[message deleted]" }] } } },
                    { "markChatItemsByAuthorAsDeletedAction": { "externalChannelId": "UC3333333333333333333333" } },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatModeChangeMessageRenderer": {
                            "id": "mode_1",
                            "text": { "runs": [{ "text": "Slow mode is on" }] },
                            "subtext": { "simpleText": "Send a message every 30 seconds" }
                          }
                        }
                      }
                    },
                    {
                      "showLiveChatActionPanelAction": {
                        "panelToShow": {
                          "liveChatActionPanelRenderer": {
                            "id": "poll_panel_1",
                            "contents": {
                              "pollRenderer": {
                                "liveChatPollId": "poll_1",
                                "header": { "pollHeaderRenderer": { "pollQuestion": { "runs": [{ "text": "Next genre?" }] }, "metadataText": { "simpleText": "100 votes" } } },
                                "choices": [
                                  { "text": { "simpleText": "Synthwave" }, "voteRatio": 0.65, "votePercentage": { "simpleText": "65%" }, "selected": true },
                                  { "text": { "simpleText": "Jazz" }, "voteRatio": 0.35, "votePercentage": { "simpleText": "35%" } }
                                ]
                              }
                            }
                          }
                        }
                      }
                    },
                    { "closeLiveChatActionPanelAction": { "targetPanelId": "poll_panel_1" } },
                    {
                      "addChatItemAction": {
                        "item": {
                          "liveChatViewerEngagementMessageRenderer": {
                            "id": "notice_1",
                            "message": { "runs": [{ "text": "Welcome to live chat!" }] }
                          }
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        using var doc = JsonDocument.Parse(payload);
        var result = LiveChatParser.ParsePollResponse(doc.RootElement, isReplayRequest: false);

        Assert.Equal("NEXT_CHAT_TOK", result.NextContinuation);
        Assert.Equal(TimeSpan.FromSeconds(3), result.Timeout);
        Assert.Equal(13, result.Events.Count);

        var text = Assert.IsType<LiveChatTextMessage>(result.Events[0]);
        Assert.Equal("msg_1", text.Id);
        Assert.Equal("ModUser", text.Author.Name);
        Assert.True(text.Author.IsModerator);
        Assert.True(text.Author.IsMember);
        Assert.Equal("Hello :wave:", text.Message);
        Assert.Equal(2, text.Runs.Count);
        Assert.True(text.Runs[1].Emoji!.IsCustomEmoji);

        var superChat = Assert.IsType<LiveChatSuperChat>(result.Events[1]);
        Assert.Equal("$25.00", superChat.AmountText);
        Assert.Equal(25.00m, superChat.Amount);
        Assert.Equal("$", superChat.Currency);
        Assert.Equal("#FFFFAA00", superChat.Colors.HeaderBackground);

        var sticker = Assert.IsType<LiveChatSuperSticker>(result.Events[2]);
        Assert.Equal("€5.00", sticker.AmountText);
        Assert.Equal(5.00m, sticker.Amount);
        Assert.Equal("Dancing pear", sticker.StickerAccessibilityLabel);

        var membership = Assert.IsType<LiveChatMembership>(result.Events[3]);
        Assert.True(membership.IsMilestone);
        Assert.Equal("Member for 12 months", membership.HeaderText);
        Assert.Equal("Gold Tier", membership.Subtext);
        Assert.Equal("One whole year!", membership.Message);

        var gift = Assert.IsType<LiveChatGiftMembership>(result.Events[4]);
        Assert.True(gift.IsPurchaseAnnouncement);
        Assert.Equal(5, gift.GiftCount);

        var pinned = Assert.IsType<LiveChatPinnedMessage>(result.Events[5]);
        Assert.Equal("banner_1", pinned.BannerId);
        Assert.Equal("Welcome everyone!", Assert.IsType<LiveChatTextMessage>(pinned.Content).Message);

        Assert.Equal("banner_1", Assert.IsType<LiveChatBannerRemoved>(result.Events[6]).TargetBannerId);
        Assert.Equal("msg_1", Assert.IsType<LiveChatMessageDeleted>(result.Events[7]).TargetMessageId);
        Assert.Equal("UC3333333333333333333333", Assert.IsType<LiveChatAuthorMessagesDeleted>(result.Events[8]).TargetChannelId?.Value);
        Assert.Equal("Slow mode is on", Assert.IsType<LiveChatModeChanged>(result.Events[9]).Text);

        var poll = Assert.IsType<LiveChatPollUpdate>(result.Events[10]);
        Assert.Equal("Next genre?", poll.Question);
        Assert.Equal(2, poll.Choices.Count);
        Assert.True(poll.Choices[0].IsSelected);

        Assert.Equal("poll_panel_1", Assert.IsType<LiveChatPollClosed>(result.Events[11]).TargetPanelId);
        Assert.Equal("Welcome to live chat!", Assert.IsType<LiveChatSystemNotice>(result.Events[12]).Text);
    }

    [Fact]
    public async Task StreamChatSwitchesToLiveChatModeAndDeduplicatesMessages()
    {
        var requests = new List<(string Path, string Body)>();
        var nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "conversationBar": {
                    "liveChatRenderer": {
                      "continuations": [{ "reloadContinuationData": { "continuation": "TOP_CONT" } }]
                    }
                  }
                }
              }
            }
            """;

        var topResp = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "header": {
                    "liveChatHeaderRenderer": {
                      "viewSelector": {
                        "sortFilterSubMenuRenderer": {
                          "subMenuItems": [
                            { "title": "Top chat", "continuation": { "reloadContinuationData": { "continuation": "TOP_CONT" } } },
                            { "title": "Live chat", "continuation": { "reloadContinuationData": { "continuation": "ALL_CONT" } } }
                          ]
                        }
                      }
                    }
                  },
                  "continuations": [{ "timedContinuationData": { "continuation": "TOP_NEXT", "timeoutMs": 1 } }],
                  "actions": []
                }
              }
            }
            """;

        var allResp1 = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "continuations": [{ "timedContinuationData": { "continuation": "ALL_NEXT", "timeoutMs": 1 } }],
                  "actions": [
                    { "addChatItemAction": { "item": { "liveChatTextMessageRenderer": { "id": "m1", "authorName": { "simpleText": "A" }, "message": { "runs": [{ "text": "First" }] } } } } }
                  ]
                }
              }
            }
            """;

        var allResp2 = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "continuations": [],
                  "actions": [
                    { "addChatItemAction": { "item": { "liveChatTextMessageRenderer": { "id": "m1", "authorName": { "simpleText": "A" }, "message": { "runs": [{ "text": "First" }] } } } } },
                    { "addChatItemAction": { "item": { "liveChatTextMessageRenderer": { "id": "m2", "authorName": { "simpleText": "B" }, "message": { "runs": [{ "text": "Second" }] } } } } }
                  ]
                }
              }
            }
            """;

        using var http = new HttpClient(new StubHandler(req =>
        {
            var body = req.Content is not null ? req.Content.ReadAsStringAsync().GetAwaiter().GetResult() : string.Empty;
            requests.Add((req.RequestUri!.AbsolutePath, body));
            if (req.RequestUri.AbsolutePath.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/live_chat/get_live_chat", StringComparison.Ordinal))
            {
                if (body.Contains("TOP_CONT", StringComparison.Ordinal)) return Json(topResp);
                if (body.Contains("ALL_CONT", StringComparison.Ordinal)) return Json(allResp1);
                if (body.Contains("ALL_NEXT", StringComparison.Ordinal)) return Json(allResp2);
            }
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var received = new List<LiveChatEvent>();
        await foreach (var evt in client.Live.StreamChatAsync(SampleVideoId, new LiveChatOptions
        {
            Mode = LiveChatMode.LiveChat,
            MinPollInterval = TimeSpan.Zero,
            MaxPollInterval = TimeSpan.Zero
        }))
        {
            received.Add(evt);
        }

        Assert.Equal(2, received.Count);
        Assert.Equal("First", Assert.IsType<LiveChatTextMessage>(received[0]).Message);
        Assert.Equal("Second", Assert.IsType<LiveChatTextMessage>(received[1]).Message);
        Assert.Contains(requests, r => r.Body.Contains("ALL_CONT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetChatReplayAsyncSendsPlayerOffsetAndParsesVideoOffsets()
    {
        string? replayRequestBody = null;
        var nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "conversationBar": {
                    "liveChatRenderer": {
                      "isReplay": true,
                      "continuations": [{ "reloadContinuationData": { "continuation": "REPLAY_INIT" } }]
                    }
                  }
                }
              }
            }
            """;

        var replayResp = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "continuations": [],
                  "actions": [
                    {
                      "replayChatItemAction": {
                        "videoOffsetTimeMsec": "90500",
                        "actions": [
                          {
                            "addChatItemAction": {
                              "item": {
                                "liveChatTextMessageRenderer": {
                                  "id": "r1",
                                  "authorName": { "simpleText": "ReplayUser" },
                                  "message": { "runs": [{ "text": "At 1:30.5!" }] }
                                }
                              }
                            }
                          }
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
            var body = req.Content is not null ? req.Content.ReadAsStringAsync().GetAwaiter().GetResult() : string.Empty;
            if (req.RequestUri!.AbsolutePath.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/live_chat/get_live_chat_replay", StringComparison.Ordinal))
            {
                replayRequestBody = body;
                return Json(replayResp);
            }
            return BootstrapHtml();
        }));
        using var client = new YouTubeClient(http);

        var events = new List<LiveChatEvent>();
        await foreach (var evt in client.Live.GetChatReplayAsync(SampleVideoId, TimeSpan.FromMinutes(1)))
            events.Add(evt);

        Assert.NotNull(replayRequestBody);
        using (var doc = JsonDocument.Parse(replayRequestBody!))
        {
            Assert.Equal("60000", doc.RootElement.GetProperty("currentPlayerState").GetProperty("playerOffsetMs").GetString());
        }

        var msg = Assert.IsType<LiveChatTextMessage>(Assert.Single(events));
        Assert.Equal(TimeSpan.FromMilliseconds(90500), msg.VideoOffset);
        Assert.Equal("At 1:30.5!", msg.Message);
    }

    [Fact]
    public async Task SendChatMessageRequiresAuthAndPostsRichMessageWhenAuthenticated()
    {
        using var anonHttp = new HttpClient(new StubHandler(_ => BootstrapHtml()));
        using var anonClient = new YouTubeClient(anonHttp);
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
            anonClient.Live.SendChatMessageAsync(SampleVideoId, "Hi!"));

        string? sendBody = null;
        var nextJson = """
            {
              "contents": {
                "twoColumnWatchNextResults": {
                  "conversationBar": {
                    "liveChatRenderer": {
                      "continuations": [{ "reloadContinuationData": { "continuation": "CHAT_INIT" } }]
                    }
                  }
                }
              }
            }
            """;

        var pollJson = """
            {
              "continuationContents": {
                "liveChatContinuation": {
                  "actionPanel": {
                    "liveChatMessageInputRenderer": {
                      "sendButton": {
                        "buttonRenderer": {
                          "serviceEndpoint": {
                            "sendLiveChatMessageEndpoint": { "params": "SEND_PARAMS_XYZ" }
                          }
                        }
                      }
                    }
                  },
                  "continuations": [],
                  "actions": []
                }
              }
            }
            """;

        var sendResp = """
            {
              "actions": [
                {
                  "addChatItemAction": {
                    "item": {
                      "liveChatTextMessageRenderer": {
                        "id": "sent_1",
                        "authorName": { "simpleText": "Me" },
                        "message": { "runs": [{ "text": "Hello chat!" }] }
                      }
                    }
                  }
                }
              ]
            }
            """;

        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2000000000\tSAPISID\ttest_sapisid\n.youtube.com\tTRUE\t/\tTRUE\t2000000000\tSID\ttest_sid\n");
        using var authHttp = new HttpClient(new StubHandler(req =>
        {
            var body = req.Content is not null ? req.Content.ReadAsStringAsync().GetAwaiter().GetResult() : string.Empty;
            if (req.RequestUri!.AbsolutePath.EndsWith("/next", StringComparison.Ordinal)) return Json(nextJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/live_chat/get_live_chat", StringComparison.Ordinal)) return Json(pollJson);
            if (req.RequestUri.AbsolutePath.EndsWith("/live_chat/send_message", StringComparison.Ordinal))
            {
                sendBody = body;
                return Json(sendResp);
            }
            return BootstrapHtml();
        }));
        using var authClient = new YouTubeClient(authHttp, new YouTubeClientOptions { Authentication = auth });

        using var session = await authClient.Live.ConnectChatAsync(SampleVideoId);
        Assert.True(session.CanSendMessages);

        var sent = await session.SendMessageAsync("Hello chat!");
        Assert.NotNull(sent);
        Assert.Equal("sent_1", sent!.Id);
        Assert.Equal("Hello chat!", sent.Message);

        Assert.NotNull(sendBody);
        using var doc = JsonDocument.Parse(sendBody!);
        Assert.Equal("SEND_PARAMS_XYZ", doc.RootElement.GetProperty("params").GetString());
        Assert.Equal("Hello chat!", doc.RootElement.GetProperty("richMessage").GetProperty("textSegments")[0].GetProperty("text").GetString());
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
}
