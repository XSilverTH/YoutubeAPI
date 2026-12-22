using System.Text.Json;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Posts;

namespace YoutubeAPI.Tests;

public sealed class PostsParserTests
{
    private const string PostId1 = "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh";
    private const string PostId2 = "UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO";
    private const string ChannelId = "UCBR8-60-B28hp2BmDPdntcQ";

    [Fact]
    public void ParseBackstagePostHandlesRichTextBadgesProtocolRelativeAvatarsAndActions()
    {
        const string json = """
        {
          "postId": "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh",
          "authorText": {
            "runs": [{
              "text": "YouTube",
              "navigationEndpoint": {
                "browseEndpoint": {
                  "browseId": "UCBR8-60-B28hp2BmDPdntcQ",
                  "canonicalBaseUrl": "/@YouTube"
                }
              }
            }]
          },
          "authorThumbnail": {
            "thumbnails": [
              { "url": "//yt3.googleusercontent.com/avatar=s88", "width": 88, "height": 88 }
            ]
          },
          "authorEndpoint": {
            "browseEndpoint": {
              "browseId": "UCBR8-60-B28hp2BmDPdntcQ",
              "canonicalBaseUrl": "/@YouTube"
            }
          },
          "authorBadges": [
            { "metadataBadgeRenderer": { "style": "BADGE_STYLE_TYPE_VERIFIED" } }
          ],
          "contentText": {
            "runs": [
              { "text": "Hello " },
              {
                "text": "@Creators",
                "navigationEndpoint": {
                  "browseEndpoint": { "browseId": "UCkRfArvrzheW2E7b6SVT7vQ", "canonicalBaseUrl": "/@Creators" }
                }
              },
              { "text": " watch " },
              {
                "text": "this video",
                "navigationEndpoint": { "watchEndpoint": { "videoId": "dQw4w9WgXcQ" } }
              },
              { "text": " " },
              {
                "text": "#YouTube",
                "navigationEndpoint": { "browseEndpoint": { "browseId": "FEhashtag", "canonicalBaseUrl": "/hashtag/youtube" } }
              },
              { "text": " " },
              {
                "text": "blog",
                "navigationEndpoint": {
                  "urlEndpoint": { "url": "https://www.youtube.com/redirect?event=backstage&q=https%3A%2F%2Fblog.youtube%2Fnews" }
                }
              }
            ]
          },
          "publishedTimeText": {
            "runs": [{
              "text": "3 days ago (edited)",
              "navigationEndpoint": {
                "browseEndpoint": { "browseId": "FEpost_detail", "params": "DETAIL_PARAMS_123" }
              }
            }]
          },
          "voteCount": { "simpleText": "1.2K" },
          "voteStatus": "LIKE",
          "sponsorsOnlyBadge": { "sponsorsOnlyBadgeRenderer": { "label": { "simpleText": "Members only" } } },
          "actionButtons": {
            "commentActionButtonsRenderer": {
              "likeButton": {
                "toggleButtonRenderer": {
                  "isToggled": true,
                  "defaultServiceEndpoint": { "performCommentActionEndpoint": { "action": "ACT_LIKE" } },
                  "toggledServiceEndpoint": { "performCommentActionEndpoint": { "action": "ACT_UNLIKE" } }
                }
              },
              "dislikeButton": {
                "toggleButtonRenderer": {
                  "isToggled": false,
                  "defaultServiceEndpoint": { "performCommentActionEndpoint": { "action": "ACT_DISLIKE" } },
                  "toggledServiceEndpoint": { "performCommentActionEndpoint": { "action": "ACT_UNDISLIKE" } }
                }
              },
              "replyButton": {
                "buttonRenderer": {
                  "text": { "simpleText": "66" },
                  "navigationEndpoint": {
                    "browseEndpoint": { "browseId": "FEpost_detail", "params": "DETAIL_PARAMS_123" }
                  }
                }
              }
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var post = PostsHandler.ParseBackstagePost(doc.RootElement);

        Assert.NotNull(post);
        Assert.Equal(PostId1, post.Id.Value);
        Assert.Equal($"https://www.youtube.com/post/{PostId1}", post.Url.AbsoluteUri);
        Assert.Equal("YouTube", post.Author.Title);
        Assert.Equal(ChannelId, post.Author.Id.Value);
        Assert.Equal("@YouTube", post.Author.Handle);
        Assert.True(post.Author.IsVerified);
        Assert.Equal("https://yt3.googleusercontent.com/avatar=s88", Assert.Single(post.Author.Thumbnails).Url.AbsoluteUri);

        Assert.Equal("Hello @Creators watch this video #YouTube blog", post.Text);
        Assert.Equal(8, post.TextRuns.Count);
        Assert.Equal("UCkRfArvrzheW2E7b6SVT7vQ", post.TextRuns[1].ChannelId?.Value);
        Assert.Equal("dQw4w9WgXcQ", post.TextRuns[3].VideoId?.Value);
        Assert.True(post.TextRuns[5].IsHashtag);
        Assert.Equal("https://blog.youtube/news", post.TextRuns[7].Url?.AbsoluteUri);

        Assert.Equal("3 days ago (edited)", post.PublishedText);
        Assert.NotNull(post.PublishedAt);
        Assert.True(post.IsEdited);
        Assert.True(post.IsMembersOnly);
        Assert.Equal(1200, post.LikeCount);
        Assert.Equal(66, post.CommentCount);
        Assert.True(post.IsLiked);
        Assert.False(post.IsDisliked);
        Assert.Equal(PostVoteStatus.Like, post.VoteStatus);
        Assert.True(post.CanLike);
        Assert.True(post.CanDislike);
        Assert.Null(post.Attachment);
        Assert.Equal("DETAIL_PARAMS_123", post.DetailParams.Value);
    }

    [Fact]
    public void ParseAllAttachmentVariantsAndUnknownAttachment()
    {
        // 1. Single image
        using (var doc = JsonDocument.Parse("""
        { "backstageImageRenderer": { "image": { "thumbnails": [{ "url": "https://img.test/1.jpg", "width": 800, "height": 600 }] } } }
        """))
        {
            var img = Assert.IsType<ImagePostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal("https://img.test/1.jpg", Assert.Single(img.Images).Url.AbsoluteUri);
        }

        // 2. Multi-image gallery
        using (var doc = JsonDocument.Parse("""
        {
          "postMultiImageRenderer": {
            "images": [
              { "backstageImageRenderer": { "image": { "thumbnails": [{ "url": "https://img.test/a.jpg", "width": 400, "height": 400 }] } } },
              { "backstageImageRenderer": { "image": { "thumbnails": [{ "url": "https://img.test/b.jpg", "width": 500, "height": 500 }] } } }
            ]
          }
        }
        """))
        {
            var gallery = Assert.IsType<MultiImagePostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal(2, gallery.Images.Count);
            Assert.Equal("https://img.test/b.jpg", gallery.Images[1][0].Url.AbsoluteUri);
        }

        // 3. Text poll (authenticated)
        using (var doc = JsonDocument.Parse("""
        {
          "pollRenderer": {
            "type": "POLL_TYPE_TEXT",
            "totalVotes": { "simpleText": "80K votes" },
            "choices": [
              {
                "text": { "runs": [{ "text": "Option A" }] },
                "selected": true,
                "voteRatioIfSelected": 0.62,
                "votePercentageIfSelected": { "simpleText": "62%" },
                "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "VOTE_A" } },
                "deselectServiceEndpoint": { "performCommentActionEndpoint": { "action": "UNVOTE_A" } }
              },
              {
                "text": { "runs": [{ "text": "Option B" }] },
                "selected": false,
                "voteRatioIfNotSelected": 0.38,
                "votePercentageIfNotSelected": { "simpleText": "38%" },
                "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "VOTE_B" } }
              }
            ]
          }
        }
        """))
        {
            var poll = Assert.IsType<PollPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.False(poll.IsImagePoll);
            Assert.Equal(80_000, poll.TotalVotes);
            Assert.Equal("80K votes", poll.TotalVotesText);
            Assert.True(poll.CanVote);
            Assert.Equal(0, poll.SelectedChoice?.Index);
            Assert.Equal("62%", poll.Choices[0].VotePercentage);
            Assert.Equal(0.62, poll.Choices[0].VoteRatio);
            Assert.True(poll.Choices[0].CanDeselect);
            Assert.Equal("38%", poll.Choices[1].VotePercentage);
            Assert.Equal(0.38, poll.Choices[1].VoteRatio);
        }

        // 4. Image poll (unauthenticated)
        using (var doc = JsonDocument.Parse("""
        {
          "pollRenderer": {
            "type": "POLL_TYPE_IMAGE",
            "totalVotes": { "simpleText": "12 votes" },
            "choices": [
              {
                "text": { "simpleText": "Cat" },
                "image": { "thumbnails": [{ "url": "https://img.test/cat.jpg", "width": 200, "height": 200 }] },
                "signinEndpoint": {}
              }
            ]
          }
        }
        """))
        {
            var poll = Assert.IsType<PollPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.True(poll.IsImagePoll);
            Assert.False(poll.CanVote);
            Assert.Single(poll.Choices[0].Images);
            Assert.Null(poll.Choices[0].VoteRatio);
            Assert.Null(poll.Choices[0].VotePercentage);
        }

        // 5. Quiz (unauthenticated still exposes isCorrect and explanation)
        using (var doc = JsonDocument.Parse("""
        {
          "quizRenderer": {
            "totalVotes": { "simpleText": "107K answered" },
            "choices": [
              { "text": { "simpleText": "Mars" }, "isCorrect": false },
              {
                "text": { "simpleText": "Jupiter" },
                "isCorrect": true,
                "explanation": { "runs": [{ "text": "Jupiter is the largest planet." }] }
              }
            ]
          }
        }
        """))
        {
            var quiz = Assert.IsType<QuizPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal(107_000, quiz.TotalVotes);
            Assert.False(quiz.CanVote);
            Assert.Equal(1, quiz.CorrectChoice?.Index);
            Assert.Equal("Jupiter is the largest planet.", quiz.Choices[1].Explanation);
        }

        // 6. Embedded video
        using (var doc = JsonDocument.Parse("""
        { "videoRenderer": { "videoId": "dQw4w9WgXcQ", "title": { "simpleText": "Embedded Video" } } }
        """))
        {
            var vid = Assert.IsType<VideoPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal("dQw4w9WgXcQ", vid.Video.Id.Value);
            Assert.Equal("Embedded Video", vid.Video.Title);
        }

        // 7. Embedded playlist
        using (var doc = JsonDocument.Parse("""
        { "playlistRenderer": { "playlistId": "PL1234567890", "title": { "simpleText": "Embedded Playlist" } } }
        """))
        {
            var pl = Assert.IsType<PlaylistPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal("PL1234567890", pl.Playlist.Id.Value);
            Assert.Equal("Embedded Playlist", pl.Playlist.Title);
        }

        // 8. Unknown attachment renderer
        using (var doc = JsonDocument.Parse("""
        { "futureExperimentalAttachmentRenderer": { "foo": "bar" } }
        """))
        {
            var unknown = Assert.IsType<UnknownPostAttachment>(PostsHandler.ParseAttachment(doc.RootElement));
            Assert.Equal("futureExperimentalAttachmentRenderer", unknown.RendererName);
        }
    }

    [Fact]
    public void ParseSharedPostWrapsOriginalPostInSharedPostAttachment()
    {
        const string json = """
        {
          "sharedPostRenderer": {
            "postId": "UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO",
            "displayName": { "runs": [{ "text": "Sharer Channel" }] },
            "thumbnail": { "thumbnails": [{ "url": "//yt3.googleusercontent.com/sharer.jpg", "width": 48, "height": 48 }] },
            "endpoint": { "browseEndpoint": { "browseId": "UCBR8-60-B28hp2BmDPdntcQ", "canonicalBaseUrl": "/@Sharer" } },
            "content": { "runs": [{ "text": "Check this out!" }] },
            "publishedTimeText": { "runs": [{ "text": "shared 2 days ago" }] },
            "navigationEndpoint": { "browseEndpoint": { "browseId": "FEpost_detail", "params": "SHARE_PARAMS" } },
            "originalPost": {
              "backstagePostRenderer": {
                "postId": "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh",
                "authorText": { "runs": [{ "text": "Original Creator" }] },
                "authorEndpoint": { "browseEndpoint": { "browseId": "UCkRfArvrzheW2E7b6SVT7vQ" } },
                "contentText": { "runs": [{ "text": "Original post body" }] },
                "publishedTimeText": { "runs": [{ "text": "5 days ago" }] },
                "voteCount": { "simpleText": "500" }
              }
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var post = PostsHandler.TryParsePostContainer(doc.RootElement);

        Assert.NotNull(post);
        Assert.Equal(PostId2, post.Id.Value);
        Assert.Equal("Sharer Channel", post.Author.Title);
        Assert.Equal("@Sharer", post.Author.Handle);
        Assert.Equal("https://yt3.googleusercontent.com/sharer.jpg", Assert.Single(post.Author.Thumbnails).Url.AbsoluteUri);
        Assert.Equal("Check this out!", post.Text);
        Assert.Equal("SHARE_PARAMS", post.DetailParams.Value);

        var shared = Assert.IsType<SharedPostAttachment>(post.Attachment);
        Assert.Equal(PostId1, shared.OriginalPost.Id.Value);
        Assert.Equal("Original Creator", shared.OriginalPost.Author.Title);
        Assert.Equal("Original post body", shared.OriginalPost.Text);
        Assert.Equal(500, shared.OriginalPost.LikeCount);
    }

    [Fact]
    public void ChannelWithoutPostsTabReturnsEmptyPage()
    {
        const string json = """
        {
          "contents": {
            "twoColumnBrowseResultsRenderer": {
              "tabs": [
                {
                  "tabRenderer": {
                    "title": "Home",
                    "selected": true,
                    "content": { "sectionListRenderer": { "contents": [] } }
                  }
                }
              ]
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var page = PostsHandler.ParseChannelPostsResponse(doc.RootElement, ChannelId);

        Assert.Empty(page.Items);
        Assert.Null(page.Next);
    }

    [Fact]
    public void DisabledPostCommentsThrowsCommentsUnavailableException()
    {
        const string json = """
        {
          "contents": {
            "twoColumnBrowseResultsRenderer": {
              "tabs": [{
                "tabRenderer": {
                  "selected": true,
                  "content": {
                    "sectionListRenderer": {
                      "contents": [
                        {
                          "itemSectionRenderer": {
                            "targetId": "comments-section",
                            "contents": [
                              { "messageRenderer": { "text": { "simpleText": "Comments are turned off." } } }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
              }]
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        Assert.Throws<CommentsUnavailableException>(() => PostsHandler.CheckIfPostCommentsDisabled(doc.RootElement));
    }

    [Fact]
    public void FeedsHandlerCollectsPostShelvesWithoutClobberingOuterFeedContinuation()
    {
        const string json = """
        {
          "contents": {
            "twoColumnBrowseResultsRenderer": {
              "tabs": [{
                "tabRenderer": {
                  "selected": true,
                  "content": {
                    "richGridRenderer": {
                      "contents": [
                        {
                          "richItemRenderer": {
                            "content": {
                              "videoRenderer": { "videoId": "dQw4w9WgXcQ", "title": { "simpleText": "Feed Video" } }
                            }
                          }
                        },
                        {
                          "richSectionRenderer": {
                            "content": {
                              "richShelfRenderer": {
                                "contents": [
                                  {
                                    "richItemRenderer": {
                                      "content": {
                                        "postRenderer": {
                                          "postId": "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh",
                                          "authorText": { "runs": [{ "text": "Creator" }] },
                                          "contentText": { "runs": [{ "text": "Post in rich shelf" }] },
                                          "publishedTimeText": { "runs": [{ "text": "1 hour ago" }] },
                                          "navigationEndpoint": { "browseEndpoint": { "browseId": "FEpost_detail", "params": "FEED_PARAMS_1" } }
                                        }
                                      }
                                    }
                                  },
                                  {
                                    "continuationItemRenderer": {
                                      "continuationEndpoint": { "continuationCommand": { "token": "SHELF_INTERNAL_CONT" } }
                                    }
                                  }
                                ]
                              }
                            }
                          }
                        },
                        {
                          "itemSectionRenderer": {
                            "contents": [{
                              "shelfRenderer": {
                                "content": {
                                  "horizontalListRenderer": {
                                    "items": [{
                                      "postRenderer": {
                                        "postId": "UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO",
                                        "authorText": { "runs": [{ "text": "List Creator" }] },
                                        "contentText": { "runs": [{ "text": "Post in list shelf" }] },
                                        "publishedTimeText": { "runs": [{ "text": "2 hours ago" }] }
                                      }
                                    }]
                                  }
                                }
                              }
                            }]
                          }
                        },
                        {
                          "continuationItemRenderer": {
                            "continuationEndpoint": { "continuationCommand": { "token": "OUTER_FEED_CONT" } }
                          }
                        }
                      ]
                    }
                  }
                }
              }]
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var page = FeedsHandler.ParseHomeFeedResponse(doc.RootElement);

        Assert.Equal(3, page.Items.Count);
        Assert.IsType<VideoFeedItem>(page.Items[0]);
        var post1 = Assert.IsType<PostFeedItem>(page.Items[1]).Post;
        var post2 = Assert.IsType<PostFeedItem>(page.Items[2]).Post;
        Assert.Equal(PostId1, post1.Id.Value);
        Assert.Equal("Post in rich shelf", post1.Text);
        Assert.Equal(PostId2, post2.Id.Value);
        Assert.Equal("Post in list shelf", post2.Text);
        Assert.Equal("OUTER_FEED_CONT", page.Next?.Token);
    }
}
