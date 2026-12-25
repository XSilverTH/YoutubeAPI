using System.Text.Json;
using Xunit;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Enums;

namespace YoutubeAPI.Tests;

public class ParserTests
{
    [Theory]
    [InlineData("3:45", 0, 3, 45)]
    [InlineData("1:02:30", 1, 2, 30)]
    [InlineData("15", 0, 0, 15)]
    public void ParseDurationValidInputsReturnsExpectedTimeSpan(string input, int hours, int minutes, int seconds)
    {
        var duration = InnerTubeElement.ParseDuration(input);
        Assert.NotNull(duration);
        Assert.Equal(new TimeSpan(hours, minutes, seconds), duration.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid")]
    public void ParseDurationInvalidInputsReturnsNull(string? input)
    {
        Assert.Null(InnerTubeElement.ParseDuration(input));
    }

    [Theory]
    [InlineData("408M views", 408_000_000)]
    [InlineData("1.2M views", 1_200_000)]
    [InlineData("500K subscribers", 500_000)]
    [InlineData("1,234,567 views", 1_234_567)]
    [InlineData("985 replies", 985)]
    public void ParseCountValidInputsReturnsExpectedLong(string input, long expected)
    {
        var count = InnerTubeElement.ParseCount(input);
        Assert.NotNull(count);
        Assert.Equal(expected, count.Value);
    }

    [Fact]
    public void FindSortContinuationTokenReadsServiceEndpointContinuationCommand()
    {
        using var doc = JsonDocument.Parse("""
            {
              "onResponseReceivedEndpoints": [{
                "reloadContinuationItemsCommand": {
                  "continuationItems": [{
                    "commentsHeaderRenderer": {
                      "sortMenu": {
                        "sortFilterSubMenuRenderer": {
                          "subMenuItems": [
                            {
                              "title": "Top",
                              "selected": true,
                              "serviceEndpoint": {
                                "continuationCommand": { "token": "top-token" }
                              }
                            },
                            {
                              "title": "Newest",
                              "selected": false,
                              "serviceEndpoint": {
                                "continuationCommand": { "token": "newest-token" }
                              }
                            }
                          ]
                        }
                      }
                    }
                  }]
                }
              }]
            }
            """);

        var token = CommentsHandler.FindSortContinuationToken(doc.RootElement, "Newest");

        Assert.Equal("newest-token", token);
    }

    [Fact]
    public void FindSortContinuationTokenFallsBackToUnselectedLocalizedSort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "onResponseReceivedEndpoints": [{
                "reloadContinuationItemsCommand": {
                  "continuationItems": [{
                    "commentsHeaderRenderer": {
                      "sortMenu": {
                        "sortFilterSubMenuRenderer": {
                          "subMenuItems": [
                            {
                              "title": "Principales",
                              "selected": true,
                              "serviceEndpoint": {
                                "continuationCommand": { "token": "top-token" }
                              }
                            },
                            {
                              "title": "Más recientes",
                              "selected": false,
                              "serviceEndpoint": {
                                "continuationCommand": { "token": "newest-token" }
                              }
                            }
                          ]
                        }
                      }
                    }
                  }]
                }
              }]
            }
            """);

        var token = CommentsHandler.FindSortContinuationToken(doc.RootElement, "Newest");

        Assert.Equal("newest-token", token);
    }

    [Fact]
    public void GetTextHandlesRunsAndSimpleTextAndContent()
    {
        using var runsDoc = JsonDocument.Parse("{\"runs\": [{\"text\": \"Hello \"}, {\"text\": \"World\"}]}");
        Assert.Equal("Hello World", runsDoc.RootElement.GetText());

        using var simpleDoc = JsonDocument.Parse("{\"simpleText\": \"Direct Title\"}");
        Assert.Equal("Direct Title", simpleDoc.RootElement.GetText());

        using var contentDoc = JsonDocument.Parse("{\"content\": \"Modern Content\"}");
        Assert.Equal("Modern Content", contentDoc.RootElement.GetText());
    }

    [Fact]
    public void GetThumbnailsHandlesVariousThumbnailProperties()
    {
        using var thumbDoc =
            JsonDocument.Parse(
                "{\"thumbnails\": [{\"url\": \"//yt3.ggpht.com/photo.jpg\", \"width\": 100, \"height\": 100}]}");
        var list = thumbDoc.RootElement.GetThumbnails();
        Assert.Single(list);
        Assert.Equal("https://yt3.ggpht.com/photo.jpg", list[0].Url.ToString());
        Assert.Equal(100, list[0].Width);
        Assert.Equal(100, list[0].Height);
    }
    [Fact]
    public void ParseChannelHeaderExtractsModernPageHeaderAvatar()
    {
        using var doc = JsonDocument.Parse("""
            {
              "header": {
                "pageHeaderRenderer": {
                  "content": {
                    "pageHeaderViewModel": {
                      "title": {
                        "dynamicTextViewModel": {
                          "text": {"content": "Modern Channel"}
                        }
                      },
                      "image": {
                        "decoratedAvatarViewModel": {
                          "avatar": {
                            "avatarViewModel": {
                              "image": {
                                "sources": [{
                                  "url": "https://yt3.ggpht.com/modern-avatar=s160-c-k-c0x00ffffff-no-rj",
                                  "width": 160,
                                  "height": 160
                                }]
                              }
                            }
                          }
                        }
                      }
                    }
                  }
                }
              },
              "metadata": {
                "channelMetadataRenderer": {
                  "externalId": "UC1234567890123456789012"
                }
              }
            }
            """);

        var summary = ChannelsHandler.ParseChannelHeader(
            doc.RootElement,
            new YoutubeAPI.Models.ValueTypes.ChannelReference("@modern"));

        Assert.NotNull(summary);
        Assert.Equal("Modern Channel", summary.Title);
        var avatar = Assert.Single(summary.Thumbnails);
        Assert.Equal("https://yt3.ggpht.com/modern-avatar=s160-c-k-c0x00ffffff-no-rj", avatar.Url.ToString());
        Assert.Equal(160, avatar.Width);
        Assert.Equal(160, avatar.Height);
    }

    [Fact]
    public void BuildTranslateActionTokenEncodesExpectedActionAndPayload()
    {
        var token = CommentsHandler.BuildTranslateActionToken(
            "UgwW1S95-KHLW2bUI-14AaABAg",
            "Hello world",
            "es");

        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.DoesNotContain('+', token);
        Assert.DoesNotContain('/', token);
        Assert.DoesNotContain('=', token);

        var bytes = System.Buffers.Text.Base64Url.DecodeFromChars(token);
        Assert.Equal(0x08, bytes[0]); // field 1 varint
        Assert.Equal(22, bytes[1]);   // ACTION_TRANSLATE = 22
        var decoded = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.Contains("UgwW1S95-KHLW2bUI-14AaABAg", decoded, StringComparison.Ordinal);
        Assert.Contains("Hello world", decoded, StringComparison.Ordinal);
        Assert.Contains("es", decoded, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseTranslatedCommentTextExtractsTranslatedContentFromMutation()
    {
        using var doc = JsonDocument.Parse("""
            {
              "actionResults": [{ "status": "STATUS_SUCCEEDED" }],
              "frameworkUpdates": {
                "entityBatchUpdate": {
                  "mutations": [
                    {
                      "entityKey": "EhpVZ3dXMVM5NS1LSExXMmJVSS0xNEFhQUJBZyAoKAE%3D",
                      "type": "ENTITY_MUTATION_TYPE_UPDATE",
                      "payload": {
                        "commentEntityPayload": {
                          "translatedContent": {
                            "content": "Hola mundo"
                          }
                        }
                      }
                    }
                  ]
                }
              }
            }
            """);

        var translated = CommentsHandler.ParseTranslatedCommentText(doc.RootElement);
        Assert.Equal("Hola mundo", translated);
    }

    [Fact]
    public void ParseCommentThreadsExtractsServerSideTranslationAvailabilityAndActionToken()
    {
        using var doc = JsonDocument.Parse("""
            {
              "onResponseReceivedEndpoints": [
                {
                  "reloadContinuationItemsCommand": {
                    "continuationItems": [
                      {
                        "commentThreadRenderer": {
                          "commentViewModel": {
                            "commentViewModel": {
                              "commentId": "UgxForeignComment1",
                              "commentKey": "comment-key-1"
                            }
                          }
                        }
                      },
                      {
                        "commentThreadRenderer": {
                          "commentViewModel": {
                            "commentViewModel": {
                              "commentId": "UgxNativeComment2",
                              "commentKey": "comment-key-2"
                            }
                          }
                        }
                      }
                    ]
                  }
                }
              ],
              "frameworkUpdates": {
                "entityBatchUpdate": {
                  "mutations": [
                    {
                      "entityKey": "comment-key-1",
                      "payload": {
                        "commentEntityPayload": {
                          "properties": {
                            "commentId": "UgxForeignComment1",
                            "content": { "content": "また良い曲作りましたな" },
                            "publishedTime": "1 day ago",
                            "translateButtonEntityKey": "btn-key-1"
                          },
                          "author": { "displayName": "@foreign" },
                          "isTranslationAvailable": true,
                          "translateData": {
                            "translateComment": {
                              "innertubeCommand": {
                                "performCommentActionEndpoint": {
                                  "action": "server-translate-token-123"
                                }
                              }
                            },
                            "text": "Translate to English"
                          }
                        }
                      }
                    },
                    {
                      "entityKey": "comment-key-2",
                      "payload": {
                        "commentEntityPayload": {
                          "properties": {
                            "commentId": "UgxNativeComment2",
                            "content": { "content": "Great video!" },
                            "publishedTime": "1 day ago",
                            "translateButtonEntityKey": "btn-key-2"
                          },
                          "author": { "displayName": "@native" }
                        }
                      }
                    }
                  ]
                }
              }
            }
            """);

        var page = CommentsHandler.ParseCommentThreadsResponse(doc.RootElement, "ZRtdQ81jPUQ", CommentSort.Top);
        Assert.Equal(2, page.Items.Count);

        var foreign = page.Items[0].TopLevelComment;
        Assert.True(foreign.CanTranslate);
        Assert.Equal("server-translate-token-123", foreign.Actions.Value.Translate);

        var native = page.Items[1].TopLevelComment;
        Assert.False(native.CanTranslate);
        Assert.Null(native.Actions.Value.Translate);
    }

    [Fact]
    public void ExtractCreateReplyParamsFindsNestedReplyToken()
    {
        using var doc = JsonDocument.Parse("""
            {
              "replyCommand": {
                "innertubeCommand": {
                  "createCommentReplyDialogEndpoint": {
                    "dialog": {
                      "commentReplyDialogRenderer": {
                        "replyButton": {
                          "buttonRenderer": {
                            "serviceEndpoint": {
                              "createCommentReplyEndpoint": {
                                "createReplyParams": "reply-token-123"
                              }
                            }
                          }
                        }
                      }
                    }
                  }
                }
              }
            }
            """);

        var token = CommentsHandler.ExtractCreateReplyParams(doc.RootElement);
        Assert.Equal("reply-token-123", token);
    }

    [Fact]
    public void ParseSurfaceEntityGifForTopLevelCommentsAndReplies()
    {
        const string entities = """
            "frameworkUpdates": {
              "entityBatchUpdate": {
                "mutations": [
                  {
                    "entityKey": "comment-key",
                    "payload": {
                      "commentEntityPayload": {
                        "properties": {
                          "commentId": "UgxTestComment1",
                          "content": {"content": ""},
                          "publishedTime": "1 day ago"
                        },
                        "author": {"displayName": "Test author"}
                      }
                    }
                  },
                  {
                    "entityKey": "surface-key",
                    "payload": {
                      "commentSurfaceEntityPayload": {
                        "key": "surface-key",
                        "imageAttachmentViewModel": {
                          "commentImageAttachmentViewModel": {
                            "width": 498,
                            "height": 432,
                            "image": {
                              "sources": [{
                                "url": "https://images.example.invalid/animated.webp?sqp=example&rs=signed",
                                "width": 498,
                                "height": 432
                              }],
                              "imageFormatHint": "IMAGE_FORMAT_ANIMATED_WEBP"
                            }
                          }
                        }
                      }
                    }
                  }
                ]
              }
            }
            """;
        var threadResponse = $$"""
            {
              {{entities}},
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [{
                    "commentThreadRenderer": {
                      "commentViewModel": {
                        "commentViewModel": {
                          "commentId": "UgxTestComment1",
                          "commentKey": "comment-key",
                          "commentSurfaceKey": "surface-key"
                        }
                      }
                    }
                  }]
                }
              }]
            }
            """;

        using var threadsDoc = JsonDocument.Parse(threadResponse);
        var threadPage = CommentsHandler.ParseCommentThreadsResponse(
            threadsDoc.RootElement, "video-id", CommentSort.Top);

        var topLevel = Assert.Single(threadPage.Items).TopLevelComment;
        Assert.Equal("", topLevel.Text);
        var topLevelGif = Assert.IsType<Thumbnail>(topLevel.Gif);
        Assert.Equal("https://images.example.invalid/animated.webp?sqp=example&rs=signed", topLevelGif.Url.ToString());
        Assert.Equal(498, topLevelGif.Width);
        Assert.Equal(432, topLevelGif.Height);

        var repliesResponse = $$"""
            {
              {{entities}},
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [{
                    "commentViewModel": {
                      "commentId": "UgxTestComment1",
                      "commentKey": "comment-key",
                      "commentSurfaceKey": "surface-key"
                    }
                  }]
                }
              }]
            }
            """;
        using var repliesDoc = JsonDocument.Parse(repliesResponse);
        var repliesPage = CommentsHandler.ParseCommentRepliesResponse(repliesDoc.RootElement, "parent-id");

        var reply = Assert.Single(repliesPage.Items);
        Assert.Equal("", reply.Text);
        Assert.Equal(topLevelGif, reply.Gif);
    }

    [Theory]
    [InlineData("""{"commentImageAttachmentViewModel":{"image":{"imageFormatHint":"IMAGE_FORMAT_ANIMATED_WEBP","sources":"invalid"}}}""")]
    [InlineData("""{"commentImageAttachmentViewModel":{"image":{"imageFormatHint":"IMAGE_FORMAT_ANIMATED_WEBP","sources":[{"url":"http://images.example.invalid/gif.webp"}]}}}""")]
    [InlineData("""{"commentImageAttachmentViewModel":{"image":{"imageFormatHint":"IMAGE_FORMAT_WEBP","sources":[{"url":"https://images.example.invalid/image.webp"}]}}}""")]
    [InlineData("{}")]
    public void ParseSurfaceEntityHandlesMissingOrMalformedGifAttachments(string attachment)
    {
        var response = $$"""
            {
              "frameworkUpdates": {
                "entityBatchUpdate": {
                  "mutations": [{
                    "entityKey": "comment-key",
                    "payload": {
                      "commentEntityPayload": {
                        "key": "comment-key",
                        "properties": {
                          "commentId": "UgxTestComment2",
                          "content": {"content": "Still readable"}
                        },
                        "author": {"displayName": "Test author"}
                      }
                    }
                  }, {
                    "entityKey": "surface-key",
                    "payload": {
                      "commentSurfaceEntityPayload": {
                        "key": "surface-key",
                        "imageAttachmentViewModel": {{attachment}}
                      }
                    }
                  }]
                }
              },
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [{
                    "commentThreadRenderer": {
                      "commentViewModel": {
                        "commentViewModel": {
                          "commentId": "UgxTestComment2",
                          "commentKey": "comment-key",
                          "commentSurfaceKey": "surface-key"
                        }
                      }
                    }
                  }]
                }
              }]
            }
            """;

        using var doc = JsonDocument.Parse(response);
        var page = CommentsHandler.ParseCommentThreadsResponse(
            doc.RootElement, "video-id", CommentSort.Top);

        var comment = Assert.Single(page.Items).TopLevelComment;
        Assert.Equal("Still readable", comment.Text);
        Assert.Null(comment.Gif);
    }

    [Fact]
    public void ParseCreatedCommentExtractsReplyFromCreateCommentReplyAction()
    {
        using var doc = JsonDocument.Parse("""
            {
              "actionResult": { "status": "STATUS_SUCCEEDED" },
              "actions": [
                {
                  "createCommentReplyAction": {
                    "contents": {
                      "commentRenderer": {
                        "commentId": "UgwReply123",
                        "authorText": { "simpleText": "TestUser" },
                        "contentText": { "runs": [{ "text": "Nice reply!" }] },
                        "publishedTimeText": { "runs": [{ "text": "0 seconds ago" }] }
                      }
                    }
                  }
                }
              ]
            }
            """);

        var comment = CommentsHandler.ParseCreatedComment(doc.RootElement, "Nice reply!");
        Assert.Equal("UgwReply123", comment.Id.Value);
        Assert.Equal("TestUser", comment.Author.Name);
        Assert.Equal("Nice reply!", comment.Text);
    }


    [Fact]
    public void ParseSearchResponseExtractsSiblingContinuationOnFirstPage()
    {
        using var doc = JsonDocument.Parse("""
            {
              "contents": {
                "twoColumnSearchResultsRenderer": {
                  "primaryContents": {
                    "sectionListRenderer": {
                      "contents": [
                        {
                          "itemSectionRenderer": {
                            "contents": []
                          }
                        },
                        {
                          "continuationItemRenderer": {
                            "continuationEndpoint": {
                              "continuationCommand": {
                                "token": "next-page-token"
                              }
                            },
                            "trackingParams": "tracking-token"
                          }
                        }
                      ]
                    }
                  }
                }
              }
            }
            """);

        var page = SearchHandler.ParseSearchResponse(
            doc.RootElement,
            "test query",
            YoutubeAPI.Models.Enums.SearchKind.Video);

        Assert.Empty(page.Items);
        Assert.NotNull(page.Next);
        Assert.Equal("next-page-token", page.Next.Token);
        Assert.Equal("test query", page.Next.Query);
        Assert.Equal(YoutubeAPI.Models.Enums.SearchKind.Video, page.Next.Kind);
        Assert.Equal("tracking-token", page.Next.TrackingParams);
    }

    [Fact]
    public void ParseVideoSummaryUsesNextBylineWhenOwnerTextHasNoText()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Video"},
              "ownerText": {"runs": []},
              "longBylineText": {"runs": [{
                "text": "Channel Name",
                "navigationEndpoint": {"browseEndpoint": {"browseId": "UC1234567890123456789012"}}
              }]}
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);

        Assert.NotNull(summary);
        Assert.Equal("Channel Name", summary.Channel.Title);
        Assert.Equal("UC1234567890123456789012", summary.Channel.Id.Value);
    }

    [Fact]
    public void ParseVideoSummaryUsesGridVideoBylineFields()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Video"},
              "shortBylineText": {"runs": [{
                "text": "Grid Channel",
                "navigationEndpoint": {"browseEndpoint": {"browseId": "UC1234567890123456789012"}}
              }]}
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);

        Assert.NotNull(summary);
        Assert.Equal("Grid Channel", summary.Channel.Title);
        Assert.Equal("UC1234567890123456789012", summary.Channel.Id.Value);
    }

    [Fact]
    public void ParseVideoSummaryResolvesCollaborationDialogAndThumbnailChannelId()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "A4KxN7AdXF8",
              "title": {"runs": [{"text": "Coming Out as a Virgin"}]},
              "longBylineText": {
                "runs": [{
                  "text": "Hart and Plan3",
                  "navigationEndpoint": {
                    "showDialogCommand": {
                      "panelLoadingStrategy": {
                        "inlineContent": {
                          "dialogViewModel": {
                            "customContent": {
                              "listViewModel": {
                                "listItems": [{
                                  "listItemViewModel": {
                                    "rendererContext": {
                                      "commandContext": {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "browseEndpoint": {"browseId": "UCHmgfTBO-XJ6bFKpAOBpXPQ"}
                                          }
                                        }
                                      }
                                    }
                                  }
                                }]
                              }
                            }
                          }
                        }
                      }
                    }
                  }
                }]
              },
              "channelThumbnailSupportedRenderers": {
                "channelThumbnailWithLinkRenderer": {
                  "navigationEndpoint": {
                    "browseEndpoint": {
                      "browseId": "UCHmgfTBO-XJ6bFKpAOBpXPQ",
                      "canonicalBaseUrl": "/@HartYT_"
                    }
                  }
                }
              }
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);

        Assert.NotNull(summary);
        Assert.Equal("Hart and Plan3", summary.Channel.Title);
        Assert.Equal("UCHmgfTBO-XJ6bFKpAOBpXPQ", summary.Channel.Id.Value);
        Assert.Equal("https://www.youtube.com/channel/UCHmgfTBO-XJ6bFKpAOBpXPQ", summary.Channel.Url.ToString());
    }

    [Fact]
    public void ParseVideoSummaryExtractsAllCollaboratorChannelsWithMetadata()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "A4KxN7AdXF8",
              "title": {"runs": [{"text": "Collab Video"}]},
              "longBylineText": {
                "runs": [{
                  "text": "Hart and Plan3",
                  "navigationEndpoint": {
                    "showDialogCommand": {
                      "panelLoadingStrategy": {
                        "inlineContent": {
                          "dialogViewModel": {
                            "customContent": {
                              "listViewModel": {
                                "listItems": [
                                  {
                                    "listItemViewModel": {
                                      "title": {"content": "Hart"},
                                      "subtitle": {"content": "@HartYT_ · 482K subscribers"},
                                      "leadingAccessory": {
                                        "avatarViewModel": {
                                          "image": {
                                            "sources": [{"url": "https://yt3.ggpht.com/hart=s88", "width": 88, "height": 88}]
                                          }
                                        }
                                      },
                                      "rendererContext": {
                                        "commandContext": {
                                          "onTap": {
                                            "innertubeCommand": {
                                              "browseEndpoint": {
                                                "browseId": "UCHmgfTBO-XJ6bFKpAOBpXPQ",
                                                "canonicalBaseUrl": "/@HartYT_"
                                              }
                                            }
                                          }
                                        }
                                      }
                                    }
                                  },
                                  {
                                    "listItemViewModel": {
                                      "title": {"content": "Plan3"},
                                      "subtitle": {"content": "195K subscribers"},
                                      "leadingAccessory": {
                                        "avatarViewModel": {
                                          "image": {
                                            "sources": [{"url": "https://yt3.ggpht.com/plan3=s88", "width": 88, "height": 88}]
                                          }
                                        }
                                      },
                                      "rendererContext": {
                                        "commandContext": {
                                          "onTap": {
                                            "innertubeCommand": {
                                              "browseEndpoint": {
                                                "browseId": "UC1234567890123456789012",
                                                "canonicalBaseUrl": "/@Plan3Makes"
                                              }
                                            }
                                          }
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
                }]
              }
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);

        Assert.NotNull(summary);
        Assert.Equal(2, summary.Channels.Count);
        Assert.Equal("Hart", summary.Channels[0].Title);
        Assert.Equal("UCHmgfTBO-XJ6bFKpAOBpXPQ", summary.Channels[0].Id.Value);
        Assert.Equal("@HartYT_", summary.Channels[0].Handle);
        Assert.Equal(482_000, summary.Channels[0].SubscriberCount);
        Assert.Single(summary.Channels[0].Thumbnails);
        Assert.Equal("Plan3", summary.Channels[1].Title);
        Assert.Equal("UC1234567890123456789012", summary.Channels[1].Id.Value);
        Assert.Equal("@Plan3Makes", summary.Channels[1].Handle);
        Assert.Equal(195_000, summary.Channels[1].SubscriberCount);
    }

    [Fact]
    public void GetTextExtractsAttributedTitleWhenTitleIsAbsent()
    {
        using var doc = JsonDocument.Parse("""
            {
              "attributedTitle": {
                "content": "Hart and Plan3"
              }
            }
            """);

        Assert.Equal("Hart and Plan3", doc.RootElement.GetText());
        Assert.Equal("Hart and Plan3", doc.RootElement.GetText("attributedTitle"));
    }

    [Fact]
    public void ParseVideoSummaryExtractsDurationFromThumbnailOverlayWhenLengthTextIsMissing()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Feed Video"},
              "thumbnailOverlays": [{
                "thumbnailOverlayTimeStatusRenderer": {
                  "text": {"simpleText": "12:34"}
                }
              }]
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);

        Assert.NotNull(summary);
        Assert.Equal(new TimeSpan(0, 12, 34), summary.Duration);
    }

    [Fact]
    public void ParseLockupViewModelExtractsDurationFromThumbnailBadge()
    {
        using var doc = JsonDocument.Parse("""
            {
              "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
              "contentId": "dQw4w9WgXcQ",
              "contentImage": {
                "thumbnailViewModel": {
                  "overlays": [{
                    "thumbnailBottomOverlayViewModel": {
                      "badges": [{
                        "thumbnailBadgeViewModel": {
                          "text": {"content": "1:05:42"}
                        }
                      }]
                    }
                  }]
                }
              },
              "metadata": {
                "lockupMetadataViewModel": {
                  "title": {"content": "Lockup Video"}
                }
              }
            }
            """);

        var result = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(
            SearchHandler.ParseLockupViewModel(doc.RootElement));

        Assert.Equal(new TimeSpan(1, 5, 42), result.Video.Duration);
    }

    [Fact]
    public void ParseLockupViewModelExtractsChannelMetadata()
    {
        using var doc = JsonDocument.Parse("""
            {
              "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
              "contentId": "dQw4w9WgXcQ",
              "metadata": {
                "lockupMetadataViewModel": {
                  "title": {"content": "Video"},
                  "metadata": {
                    "contentMetadataViewModel": {
                      "metadataRows": [{
                        "metadataParts": [{
                          "text": {"content": "Lockup Channel"},
                          "endpoint": {"browseEndpoint": {"browseId": "UC1234567890123456789012"}}
                        }]
                      }, {
                        "metadataParts": [{"text": {"content": "3 days ago"}}]
                      }]
                    }
                  }
                }
              }
            }
            """);

        var result = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(
            SearchHandler.ParseLockupViewModel(doc.RootElement));

        Assert.Equal("Lockup Channel", result.Video.Channel.Title);
        Assert.Equal("UC1234567890123456789012", result.Video.Channel.Id.Value);
        Assert.Equal("3 days ago", result.Video.PublishedText);
        Assert.NotNull(result.Video.PublishedAt);
    }

    [Theory]
    [InlineData("1.2M views", 1_200_000L)]
    [InlineData("45K views", 45_000L)]
    [InlineData("1 view", 1L)]
    [InlineData("No views", 0L)]
    public void ParseLockupViewModelExtractsViewCount(string viewText, long expectedViews)
    {
        var json = $$$"""
            {
              "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
              "contentId": "dQw4w9WgXcQ",
              "metadata": {
                "lockupMetadataViewModel": {
                  "title": {"content": "Video"},
                  "metadata": {
                    "contentMetadataViewModel": {
                      "metadataRows": [{
                        "metadataParts": [{
                          "text": {"content": "Channel 5"},
                          "endpoint": {"browseEndpoint": {"browseId": "UC1234567890123456789012"}}
                        }]
                      }, {
                        "metadataParts": [
                          {"text": {"content": "{{{viewText}}}"}},
                          {"text": {"content": "3 days ago"}}
                        ]
                      }]
                    }
                  }
                }
              }
            }
            """;
        using var doc = JsonDocument.Parse(json);

        var result = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(
            SearchHandler.ParseLockupViewModel(doc.RootElement));

        Assert.Equal(expectedViews, result.Video.Statistics.ViewCount);
        Assert.Equal("3 days ago", result.Video.PublishedText);
    }


    [Fact]
    public void ParsePlaybackProgressReadsClassicRendererAndSeparateResumePosition()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "isWatched": false,
              "thumbnailOverlays": [{
                "thumbnailOverlayResumePlaybackRenderer": {
                  "percentDurationWatched": 42
                }
              }],
              "playbackContext": {
                "contentPlaybackContext": {
                  "resumePlaybackPositionMs": "123000"
                }
              }
            }
            """);

        var progress = InnerTubeElement.ParsePlaybackProgress(doc.RootElement);

        Assert.NotNull(progress);
        Assert.True(progress.HasProgress);
        Assert.Equal(0.42, progress.WatchedFraction);
        Assert.Equal(42, progress.WatchedPercentage);
        Assert.True(progress.HasResumePosition);
        Assert.Equal(TimeSpan.FromSeconds(123), progress.ResumePosition);
        Assert.False(progress.IsCompleted);
    }


    [Fact]
    public void ParsePlaybackProgressReadsCurrentVideoEndpointResumeTime()
    {
        using var doc = JsonDocument.Parse(
            """{"currentVideoEndpoint":{"watchEndpoint":{"startTimeSeconds":87.5}}}""");

        var progress = InnerTubeElement.ParsePlaybackProgress(doc.RootElement);

        Assert.NotNull(progress);
        Assert.False(progress.HasProgress);
        Assert.True(progress.HasResumePosition);
        Assert.Equal(TimeSpan.FromSeconds(87.5), progress.ResumePosition);
    }

    [Fact]
    public void ParsePlaybackProgressReadsNavigationResumeTimeAndWatchedLabel()
    {
        using var doc = JsonDocument.Parse("""
            {
              "navigationEndpoint": {
                "watchEndpoint": {
                  "startTimeSeconds": 64
                }
              },
              "thumbnailOverlays": [{
                "thumbnailOverlayPlaybackStatusRenderer": {
                  "texts": [{"simpleText": "WATCHED"}]
                }
              }]
            }
            """);

        var progress = InnerTubeElement.ParsePlaybackProgress(doc.RootElement);

        Assert.NotNull(progress);
        Assert.True(progress.HasResumePosition);
        Assert.Equal(TimeSpan.FromSeconds(64), progress.ResumePosition);
        Assert.True(progress.IsCompleted);
    }
    [Fact]
    public void ParsePlaybackProgressReadsModernViewModel()
    {
        using var doc = JsonDocument.Parse("""
            {
              "lockupViewModel": {
                "contentImage": {
                  "thumbnailViewModel": {
                    "overlays": [{
                      "thumbnailBottomOverlayViewModel": {
                        "progressBar": {
                          "thumbnailOverlayProgressBarViewModel": {
                            "startPercent": 67
                          }
                        }
                      }
                    }]
                  }
                }
              }
            }
            """);

        var progress = InnerTubeElement.ParsePlaybackProgress(doc.RootElement);

        Assert.NotNull(progress);
        Assert.True(progress.HasProgress);
        Assert.Equal(0.67, progress.WatchedFraction);
        Assert.False(progress.HasResumePosition);
    }

    [Fact]
    public void ParsePlaybackProgressDistinguishesCompletedVideoWithoutResumePosition()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "isWatched": true,
              "thumbnailOverlays": [{
                "thumbnailOverlayResumePlaybackRenderer": {
                  "percentDurationWatched": 100
                }
              }]
            }
            """);

        var progress = InnerTubeElement.ParsePlaybackProgress(doc.RootElement);

        Assert.NotNull(progress);
        Assert.True(progress.HasProgress);
        Assert.Equal(1, progress.WatchedFraction);
        Assert.True(progress.IsCompleted);
        Assert.False(progress.HasResumePosition);
        Assert.Null(progress.ResumePosition);
    }

    [Fact]
    public void ParsePlaybackProgressReturnsNullWhenResponseHasNoUserState()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "videoDetails": { "title": "Public video" },
              "thumbnailOverlays": [{
                "thumbnailOverlayTimeStatusRenderer": {
                  "text": { "simpleText": "3:45" }
                }
              }]
            }
            """);

        Assert.Null(InnerTubeElement.ParsePlaybackProgress(doc.RootElement));
    }

    [Fact]
    public void ParsePlaybackProgressIgnoresMalformedAndUnexpectedValues()
    {
        using var doc = JsonDocument.Parse("""
            {
              "isWatched": "yes",
              "thumbnailOverlays": [{
                "thumbnailOverlayResumePlaybackRenderer": {
                  "percentDurationWatched": "not-a-number"
                }
              }],
              "playbackContext": {
                "contentPlaybackContext": {
                  "resumePlaybackPositionMs": -1
                }
              }
            }
            """);

        Assert.Null(InnerTubeElement.ParsePlaybackProgress(doc.RootElement));
    }

    [Fact]
    public void ParsePlaybackProgressUsesTheSameRulesForClassicAndModernFeedShapes()
    {
        using var classic = JsonDocument.Parse(
            """{"thumbnailOverlays":[{"thumbnailOverlayResumePlaybackRenderer":{"percentDurationWatched":25}}]}""");
        using var modern = JsonDocument.Parse(
            """{"contentImage":{"thumbnailViewModel":{"overlays":[{"thumbnailBottomOverlayViewModel":{"progressBar":{"thumbnailOverlayProgressBarViewModel":{"startPercent":25}}}}]}}}""");

        var classicProgress = InnerTubeElement.ParsePlaybackProgress(classic.RootElement);
        var modernProgress = InnerTubeElement.ParsePlaybackProgress(modern.RootElement);

        Assert.NotNull(classicProgress);
        Assert.NotNull(modernProgress);
        Assert.Equal(classicProgress.WatchedFraction, modernProgress.WatchedFraction);
    }

    [Fact]
    public void ParseVideoSummaryWithReelWatchEndpointDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Short Video"},
              "navigationEndpoint": {
                "reelWatchEndpoint": {
                  "videoId": "dQw4w9WgXcQ"
                }
              }
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.True(summary.IsShort);
    }

    [Fact]
    public void ParseVideoSummaryWithShortsNavigationUrlDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Short Video"},
              "navigationEndpoint": {
                "commandMetadata": {
                  "webCommandMetadata": {
                    "url": "/shorts/dQw4w9WgXcQ"
                  }
                }
              }
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.True(summary.IsShort);
    }

    [Fact]
    public void ParseVideoSummaryWithThumbnailOverlayStyleShortsDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Short Video"},
              "thumbnailOverlays": [
                {
                  "thumbnailOverlayTimeStatusRenderer": {
                    "style": "SHORTS",
                    "text": {"simpleText": "SHORTS"}
                  }
                }
              ]
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.True(summary.IsShort);
    }

    [Fact]
    public void ParseVideoSummaryWithBadgesShortsDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Short Video"},
              "badges": [
                {
                  "metadataBadgeRenderer": {
                    "label": "SHORTS"
                  }
                }
              ]
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.True(summary.IsShort);
    }

    [Fact]
    public void ParseVideoSummaryWithDurationUnder60sAndShortIndicatorDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Funny Cat #shorts"},
              "lengthText": {"simpleText": "0:30"}
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.True(summary.IsShort);
    }

    [Fact]
    public void ParseVideoSummaryStandardVideoIsNotShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "videoId": "dQw4w9WgXcQ",
              "title": {"simpleText": "Regular Video"},
              "lengthText": {"simpleText": "10:30"}
            }
            """);

        var summary = SearchHandler.ParseVideoSummary(doc.RootElement);
        Assert.NotNull(summary);
        Assert.False(summary.IsShort);
    }

    [Fact]
    public void ParseLockupViewModelWithShortsContentTypeDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "contentType": "LOCKUP_CONTENT_TYPE_SHORTS",
              "contentId": "dQw4w9WgXcQ",
              "metadata": {
                "lockupMetadataViewModel": {
                  "title": {"content": "Short Title"}
                }
              }
            }
            """);

        var result = SearchHandler.ParseLockupViewModel(doc.RootElement);
        var videoResult = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(result);
        Assert.True(videoResult.Video.IsShort);
    }

    [Fact]
    public void ParseLockupViewModelWithDurationUnder60sAndReelIndicatorDetectsShort()
    {
        using var doc = JsonDocument.Parse("""
            {
              "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
              "contentId": "dQw4w9WgXcQ",
              "metadata": {
                "lockupMetadataViewModel": {
                  "title": {"content": "Clip #shorts"}
                }
              },
              "contentImage": {
                "thumbnailViewModel": {
                  "overlays": [
                    {
                      "thumbnailOverlayTimeStatusRenderer": {
                        "text": {"simpleText": "0:45"}
                      }
                    }
                  ]
                }
              }
            }
            """);

        var result = SearchHandler.ParseLockupViewModel(doc.RootElement);
        var videoResult = Assert.IsType<YoutubeAPI.Models.Search.VideoSearchResult>(result);
        Assert.True(videoResult.Video.IsShort);
    }

    [Fact]
    public void FindBrowseIdTargetsKnownPathsAndSkipsUnrelatedSubtrees()
    {
        using var doc = JsonDocument.Parse("""
            {
              "menu": {
                "channelId": "UC9999999999999999999999"
              },
              "ownerText": {
                "runs": [{
                  "text": "Expected",
                  "navigationEndpoint": {
                    "browseEndpoint": {
                      "browseId": "UC1234567890123456789012"
                    }
                  }
                }]
              }
            }
            """);

        Assert.Equal("UC1234567890123456789012", doc.RootElement.FindBrowseId());

        using var decoyOnlyDoc = JsonDocument.Parse("""
            {
              "menu": {
                "channelId": "UC9999999999999999999999"
              },
              "descriptionSnippet": {
                "browseEndpoint": { "browseId": "UC9999999999999999999999" }
              }
            }
            """);

        Assert.Null(decoyOnlyDoc.RootElement.FindBrowseId());
    }

    [Fact]
    public void ParseStructuredDescriptionAttributesExtractsMusicAndGameHeroCards()
    {
        using var doc = JsonDocument.Parse("""
            {
              "engagementPanels": [
                {
                  "engagementPanelSectionListRenderer": {
                    "panelIdentifier": "engagement-panel-structured-description",
                    "content": {
                      "structuredDescriptionContentRenderer": {
                        "items": [
                          {
                            "itemSectionRenderer": {
                              "sectionIdentifier": "hero-card",
                              "contents": [
                                {
                                  "cardViewModel": {
                                    "accessibilityId": "music_album_hero_card",
                                    "background": {
                                      "heroCardBackgroundViewModel": {
                                        "image": {
                                          "sources": [
                                            {
                                              "url": "https://yt3.googleusercontent.com/album-art",
                                              "width": 0,
                                              "height": 0
                                            }
                                          ]
                                        }
                                      }
                                    },
                                    "bodyContent": {
                                      "heroCardBodyViewModel": {
                                        "topContent": {
                                          "thumbnailBadgeViewModel": {
                                            "icon": {
                                              "sources": [
                                                { "clientResource": { "imageName": "YTICON_FILL_AUDIO_S24" } }
                                              ]
                                            },
                                            "text": "アルバム"
                                          }
                                        },
                                        "bodyContent": {
                                          "linearLayoutViewModel": {
                                            "items": [
                                              {
                                                "contentMetadataViewModel": {
                                                  "metadataRows": [
                                                    { "metadataParts": [{ "text": { "content": "好きな隙間" } }] },
                                                    { "metadataParts": [{ "text": { "content": "AnythingBecomeMoe and Una Otomachi" } }] }
                                                  ]
                                                }
                                              }
                                            ]
                                          }
                                        }
                                      }
                                    },
                                    "rendererContext": {
                                      "commandContext": {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "commandMetadata": {
                                              "webCommandMetadata": {
                                                "url": "/playlist?list=OLAK5uy_kU3amgkvp3rgEuSS-C0lCPrJzRvps91Ig&playnext=1&index=1"
                                              }
                                            },
                                            "watchPlaylistEndpoint": {
                                              "playlistId": "OLAK5uy_kU3amgkvp3rgEuSS-C0lCPrJzRvps91Ig"
                                            }
                                          }
                                        }
                                      }
                                    }
                                  }
                                },
                                {
                                  "cardViewModel": {
                                    "accessibilityId": "gaming_hero_card",
                                    "background": {
                                      "heroCardBackgroundViewModel": {
                                        "image": {
                                          "sources": [
                                            { "url": "https://yt3.ggpht.com/game-small", "width": 175, "height": 245 },
                                            { "url": "https://yt3.ggpht.com/game-large", "width": 350, "height": 490 }
                                          ]
                                        }
                                      }
                                    },
                                    "bodyContent": {
                                      "heroCardBodyViewModel": {
                                        "topContent": {
                                          "thumbnailBadgeViewModel": {
                                            "icon": {
                                              "sources": [
                                                { "clientResource": { "imageName": "YTICON_OUTLINE_GAME_CONTROLLER_S24" } }
                                              ]
                                            },
                                            "text": "Game"
                                          }
                                        },
                                        "bodyContent": {
                                          "linearLayoutViewModel": {
                                            "items": [
                                              {
                                                "contentMetadataViewModel": {
                                                  "metadataRows": [
                                                    { "metadataParts": [{ "text": { "content": "Minecraft" } }] },
                                                    { "metadataParts": [{ "text": { "content": "2009" } }] }
                                                  ]
                                                }
                                              }
                                            ]
                                          }
                                        }
                                      }
                                    },
                                    "rendererContext": {
                                      "commandContext": {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "browseEndpoint": {
                                              "browseId": "UCQvWX73GQygcwXOTSf_VDVg"
                                            }
                                          }
                                        }
                                      }
                                    }
                                  }
                                },
                                {
                                  "cardViewModel": {
                                    "accessibilityId": "podcast_hero_card",
                                    "bodyContent": {
                                      "heroCardBodyViewModel": {
                                        "topContent": {
                                          "thumbnailBadgeViewModel": {
                                            "icon": {
                                              "sources": [
                                                { "clientResource": { "imageName": "PODCAST" } }
                                              ]
                                            },
                                            "text": "Podcast"
                                          }
                                        },
                                        "bodyContent": {
                                          "linearLayoutViewModel": {
                                            "items": [
                                              {
                                                "contentMetadataViewModel": {
                                                  "metadataRows": [
                                                    { "metadataParts": [{ "text": { "content": "Some Podcast" } }] }
                                                  ]
                                                }
                                              }
                                            ]
                                          }
                                        }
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
                }
              ]
            }
            """);

        var (games, music) = VideosHandler.ParseStructuredDescriptionAttributes(doc.RootElement);

        var track = Assert.Single(music);
        Assert.Equal("好きな隙間", track.Title);
        Assert.Equal("AnythingBecomeMoe and Una Otomachi", track.Subtitle);
        Assert.Null(track.SecondarySubtitle);
        Assert.Equal(new Uri("https://yt3.googleusercontent.com/album-art"), track.ImageUrl);
        Assert.Equal(
            new Uri("https://www.youtube.com/playlist?list=OLAK5uy_kU3amgkvp3rgEuSS-C0lCPrJzRvps91Ig&playnext=1&index=1"),
            track.TargetUrl);
        Assert.False(track.IsPortrait);

        var game = Assert.Single(games);
        Assert.Equal("Minecraft", game.Title);
        Assert.Equal("2009", game.Subtitle);
        Assert.Null(game.SecondarySubtitle);
        Assert.Equal(new Uri("https://yt3.ggpht.com/game-large"), game.ImageUrl);
        Assert.Equal(new Uri("https://www.youtube.com/channel/UCQvWX73GQygcwXOTSf_VDVg"), game.TargetUrl);
        Assert.True(game.IsPortrait);
    }

    [Fact]
    public void ParseStructuredDescriptionAttributesFallsBackToWatchPlaylistEndpoint()
    {
        using var doc = JsonDocument.Parse("""
            {
              "engagementPanels": [
                {
                  "engagementPanelSectionListRenderer": {
                    "panelIdentifier": "engagement-panel-structured-description",
                    "content": {
                      "structuredDescriptionContentRenderer": {
                        "items": [
                          {
                            "itemSectionRenderer": {
                              "contents": [
                                {
                                  "cardViewModel": {
                                    "accessibilityId": "music_album_hero_card",
                                    "bodyContent": {
                                      "heroCardBodyViewModel": {
                                        "bodyContent": {
                                          "linearLayoutViewModel": {
                                            "items": [
                                              {
                                                "contentMetadataViewModel": {
                                                  "metadataRows": [
                                                    { "metadataParts": [{ "text": { "content": "Whenever You Need Somebody" } }] },
                                                    { "metadataParts": [{ "text": { "content": "Rick Astley" } }] }
                                                  ]
                                                }
                                              }
                                            ]
                                          }
                                        }
                                      }
                                    },
                                    "rendererContext": {
                                      "commandContext": {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "watchPlaylistEndpoint": {
                                              "playlistId": "OLAK5uy_nXAVoaa-qQkMOj5heXM-nlb3QbyPYjlvQ"
                                            }
                                          }
                                        }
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
                }
              ]
            }
            """);

        var (games, music) = VideosHandler.ParseStructuredDescriptionAttributes(doc.RootElement);

        Assert.Empty(games);
        var track = Assert.Single(music);
        Assert.Equal("Whenever You Need Somebody", track.Title);
        Assert.Equal("Rick Astley", track.Subtitle);
        Assert.Equal(new Uri("https://www.youtube.com/playlist?list=OLAK5uy_nXAVoaa-qQkMOj5heXM-nlb3QbyPYjlvQ"), track.TargetUrl);
    }
}
