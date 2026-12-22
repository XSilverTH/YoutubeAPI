using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests;

public sealed class PostsClientTests
{
    private const string PostIdValue = "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh";
    private const string ChannelIdValue = "UCBR8-60-B28hp2BmDPdntcQ";

    [Fact]
    public async Task GetPostResolvesUrlAndCachesDetailParamsForSubsequentCalls()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ResolvePost("RESOLVED_DETAIL_PARAMS"),
            Response.PostDetail(PostIdValue, "First fetch", "RESOLVED_DETAIL_PARAMS"),
            Response.PostDetail(PostIdValue, "Second fetch", "RESOLVED_DETAIL_PARAMS"));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var first = await client.Posts.GetAsync($"https://www.youtube.com/post/{PostIdValue}");
        Assert.Equal(PostIdValue, first.Id.Value);
        Assert.Equal("First fetch", first.Text);

        var second = await first.GetDetailsAsync();
        Assert.Equal("Second fetch", second.Text);

        // Request 0: bootstrap, 1: resolve_url, 2: browse FEpost_detail, 3: browse FEpost_detail (no second resolve_url!)
        Assert.Equal(4, handler.Requests.Count);
        Assert.Contains("navigation/resolve_url", handler.Requests[1].Uri);
        Assert.Contains("browse", handler.Requests[2].Uri);
        Assert.Contains("browse", handler.Requests[3].Uri);

        using var resolveBody = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.Equal($"https://www.youtube.com/post/{PostIdValue}", resolveBody.RootElement.GetProperty("url").GetString());

        using var detailBody = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("FEpost_detail", detailBody.RootElement.GetProperty("browseId").GetString());
        Assert.Equal("RESOLVED_DETAIL_PARAMS", detailBody.RootElement.GetProperty("params").GetString());
    }

    [Fact]
    public async Task ChannelPostsPaginatesAndCachesDetailParamsForBoundPostOperations()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ChannelPostsPage(PostIdValue, "CACHED_FROM_CHANNEL", "CHAN_POSTS_CONT_1"),
            Response.ChannelPostsPage("UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO", "CACHED_FROM_CHANNEL_2", null),
            Response.PostDetail(PostIdValue, "Refreshed details", "CACHED_FROM_CHANNEL"));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var posts = new List<Post>();
        await foreach (var p in client.Channels.GetPostsAsync(ChannelIdValue))
            posts.Add(p);

        Assert.Equal(2, posts.Count);
        Assert.Equal(PostIdValue, posts[0].Id.Value);
        Assert.Equal("UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO", posts[1].Id.Value);

        // Calling GetDetailsAsync on a channel post uses cached params without navigation/resolve_url
        var refreshed = await posts[0].GetDetailsAsync();
        Assert.Equal("Refreshed details", refreshed.Text);

        Assert.Equal(4, handler.Requests.Count);
        Assert.DoesNotContain(handler.Requests, r => r.Uri.Contains("resolve_url", StringComparison.Ordinal));

        using var tabReq = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.Equal(ChannelIdValue, tabReq.RootElement.GetProperty("browseId").GetString());
        Assert.Equal("EgVwb3N0c_IGBAoCSgA%3D", tabReq.RootElement.GetProperty("params").GetString());

        using var contReq = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("CHAN_POSTS_CONT_1", contReq.RootElement.GetProperty("continuation").GetString());
    }

    [Fact]
    public async Task PostCommentsAndRepliesRouteToBrowseEndpointIncludingAfterContinuationRoundtrip()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ResolvePost("DETAIL_P"),
            Response.PostDetailWithCommentsToken(PostIdValue, "INITIAL_COMMENTS_TOKEN"),
            Response.PostCommentsPage("Top comment", "REPLY_TOKEN_1", "NEXT_THREADS_TOKEN", "NEWEST_SORT_TOKEN"),
            Response.PostCommentsRepliesPage("First reply", "REPLY_TOKEN_2"),
            Response.PostCommentsRepliesPage("Second reply", null));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var page = await client.Posts.GetCommentsPageAsync(PostIdValue, CommentSort.Top);
        var thread = Assert.Single(page.Items);
        Assert.Equal("Top comment", thread.TopLevelComment.Text);
        Assert.NotNull(page.Next);
        Assert.NotNull(thread.NextReplies);

        // Roundtrip replies continuation through Export -> Import and verify it STILL hits /browse!
        var importedReplies = CommentRepliesContinuation.Import(thread.NextReplies.Export());
        var replies = new List<YoutubeAPI.Models.Comments.Comment>();
        await foreach (var reply in client.Posts.GetCommentRepliesAsync(importedReplies))
            replies.Add(reply);

        Assert.Collection(replies,
            r => Assert.Equal("First reply", r.Text),
            r => Assert.Equal("Second reply", r.Text));

        // Verify ALL comment & reply fetches hit /youtubei/v1/browse (never /next)
        Assert.Equal(6, handler.Requests.Count);
        Assert.Contains("/browse", handler.Requests[2].Uri);
        Assert.Contains("/browse", handler.Requests[3].Uri);
        Assert.Contains("/browse", handler.Requests[4].Uri);
        Assert.Contains("/browse", handler.Requests[5].Uri);
        Assert.DoesNotContain(handler.Requests, r => r.Uri.Contains("/next", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuthenticatedInteractionsSendActionTokensAndNeverLeakTokensToJson()
    {
        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ResolvePost("DETAIL_AUTH"),
            Response.PostDetailWithPollAndActions(PostIdValue),
            Response.Succeeded, // like
            Response.Succeeded, // dislike
            Response.Succeeded, // poll vote
            Response.Succeeded, // poll unvote
            Response.PostDetailWithCommentsToken(PostIdValue, "CMT_INIT"),
            Response.PostCommentsPageWithCreate("CREATE_PARAMS_XYZ"),
            Response.CreatedComment("Hello post!"));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient, new YouTubeClientOptions { Authentication = auth });

        var post = await client.Posts.GetAsync(PostIdValue);
        Assert.True(post.CanLike);
        Assert.True(post.CanDislike);
        var poll = Assert.IsType<PollPostAttachment>(post.Attachment);
        Assert.True(poll.CanVote);

        // Ensure secret tokens stay out of serialized JSON
        var json = JsonSerializer.Serialize(post, PostTestJsonContext.Default.Post);
        Assert.DoesNotContain("SECRET_LIKE_TOKEN", json);
        Assert.DoesNotContain("SECRET_DISLIKE_TOKEN", json);
        Assert.DoesNotContain("SECRET_VOTE_0", json);
        Assert.DoesNotContain("SECRET_UNVOTE_0", json);
        Assert.DoesNotContain("DETAIL_AUTH", json);

        var detached = JsonSerializer.Deserialize(json, PostTestJsonContext.Default.Post)!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.Posts.LikeAsync(detached));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.Posts.VoteAsync(Assert.IsType<PollPostAttachment>(detached.Attachment).Choices[0]));

        // Execute bound actions
        await post.LikeAsync();
        await post.DislikeAsync();
        await poll.VoteAsync(0);
        await poll.Choices[0].UnvoteAsync();
        var created = await post.CommentAsync("Hello post!");
        Assert.Equal("Hello post!", created.Text);

        using var likeBody = JsonDocument.Parse(handler.Requests[3].Body);
        Assert.Equal("SECRET_LIKE_TOKEN", Assert.Single(likeBody.RootElement.GetProperty("actions").EnumerateArray()).GetString());

        using var dislikeBody = JsonDocument.Parse(handler.Requests[4].Body);
        Assert.Equal("SECRET_DISLIKE_TOKEN", Assert.Single(dislikeBody.RootElement.GetProperty("actions").EnumerateArray()).GetString());

        using var voteBody = JsonDocument.Parse(handler.Requests[5].Body);
        Assert.Equal("SECRET_VOTE_0", Assert.Single(voteBody.RootElement.GetProperty("actions").EnumerateArray()).GetString());

        using var unvoteBody = JsonDocument.Parse(handler.Requests[6].Body);
        Assert.Equal("SECRET_UNVOTE_0", Assert.Single(unvoteBody.RootElement.GetProperty("actions").EnumerateArray()).GetString());

        Assert.Contains("comment/create_comment", handler.Requests[9].Uri);
        using var createBody = JsonDocument.Parse(handler.Requests[9].Body);
        Assert.Equal("CREATE_PARAMS_XYZ", createBody.RootElement.GetProperty("createCommentParams").GetString());
        Assert.Equal("Hello post!", createBody.RootElement.GetProperty("commentText").GetString());
    }

    [Fact]
    public async Task UnauthenticatedMutationsThrowAuthenticationRequiredExceptionWithoutRequests()
    {
        var handler = new RecordingHandler();
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.LikeAsync(PostIdValue));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.UnlikeAsync(PostIdValue));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.DislikeAsync(PostIdValue));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.UndislikeAsync(PostIdValue));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.VoteAsync(PostIdValue, 0));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.UnvoteAsync(PostIdValue));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.AnswerQuizAsync(PostIdValue, 0));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Posts.CreateCommentAsync(PostIdValue, "hi"));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PostCommentsNewestSortUsesBrowseEndpointAndVideoRepliesStillUseNextEndpoint()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ResolvePost("DETAIL_SORT"),
            Response.PostDetailWithCommentsToken(PostIdValue, "CMT_INIT"),
            Response.PostCommentsPage("Top comment", "REPLY_BROWSE", "NEXT_TOP", "NEWEST_SORT_TOK"),
            Response.PostCommentsPage("Newest comment", "REPLY_BROWSE_2", null, "NEWEST_SORT_TOK"),
            Response.PostCommentsRepliesPage("Video reply", null));

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var newestPage = await client.Posts.GetCommentsPageAsync(PostIdValue, CommentSort.Newest);
        Assert.Equal("Newest comment", Assert.Single(newestPage.Items).TopLevelComment.Text);

        // Request 4 is the Newest sort continuation — must go to /browse with NEWEST_SORT_TOK
        Assert.Contains("/browse", handler.Requests[4].Uri);
        using (var sortBody = JsonDocument.Parse(handler.Requests[4].Body))
            Assert.Equal("NEWEST_SORT_TOK", sortBody.RootElement.GetProperty("continuation").GetString());

        // Legacy/video CommentRepliesContinuation (default endpoint) must still hit /next
        var videoReplyCont = CommentRepliesContinuation.Import(
            new CommentRepliesContinuation("VIDEO_REPLY_TOK", "UgxVideoComment").Export());
        var videoReplies = await client.Videos.Comments.GetRepliesPageAsync(videoReplyCont);
        Assert.Equal("Video reply", Assert.Single(videoReplies.Items).Text);
        Assert.Contains("/next", handler.Requests[5].Uri);
    }

    [Fact]
    public async Task ConveniencePostIdOverloadsSupportQuizAnswerAndIdempotentLike()
    {
        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.ResolvePost("DETAIL_QUIZ"),
            Response.PostDetailWithQuizAndLikedState(PostIdValue),
            Response.Succeeded, // answer quiz choice 1
            Response.PostDetailWithQuizAndLikedState(PostIdValue)); // LikeAsync(postId) sees IsLiked=true -> no-op!

        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient, new YouTubeClientOptions { Authentication = auth });

        await client.Posts.AnswerQuizAsync(PostIdValue, 1);
        await client.Posts.LikeAsync(PostIdValue); // already liked -> no perform_comment_action request

        Assert.Equal(5, handler.Requests.Count);
        using var quizBody = JsonDocument.Parse(handler.Requests[3].Body);
        Assert.Equal("SECRET_QUIZ_1", Assert.Single(quizBody.RootElement.GetProperty("actions").EnumerateArray()).GetString());
    }

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.ToString(), body));
            var response = _responses.Dequeue();
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Uri, string Body);

    private static class Response
    {
        public static HttpResponseMessage Bootstrap => Json(
            "<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>",
            "text/html");

        public static HttpResponseMessage Succeeded => Json("""{"actionResult":{"status":"STATUS_SUCCEEDED"}}""");

        public static HttpResponseMessage ResolvePost(string detailParams) => Json(
            $$$$"""{"endpoint":{"browseEndpoint":{"browseId":"FEpost_detail","params":"{{{{detailParams}}}}"}}}""");

        public static HttpResponseMessage PostDetail(string postId, string text, string detailParams) => Json(
            $$"""
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [{
                    "tabRenderer": {
                      "selected": true,
                      "content": {
                        "sectionListRenderer": {
                          "contents": [{
                            "itemSectionRenderer": {
                              "sectionIdentifier": "backstage-item-section",
                              "contents": [{
                                "backstagePostThreadRenderer": {
                                  "post": {
                                    "backstagePostRenderer": {
                                      "postId": "{{postId}}",
                                      "authorText": { "runs": [{ "text": "YouTube" }] },
                                      "authorEndpoint": { "browseEndpoint": { "browseId": "UCBR8-60-B28hp2BmDPdntcQ" } },
                                      "contentText": { "runs": [{ "text": "{{text}}" }] },
                                      "publishedTimeText": {
                                        "runs": [{
                                          "text": "1 hour ago",
                                          "navigationEndpoint": { "browseEndpoint": { "browseId": "FEpost_detail", "params": "{{detailParams}}" } }
                                        }]
                                      }
                                    }
                                  }
                                }
                              }]
                            }
                          }]
                        }
                      }
                    }
                  }]
                }
              }
            }
            """);

        public static HttpResponseMessage PostDetailWithCommentsToken(string postId, string commentsToken) => Json(
            $$"""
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
                                "sectionIdentifier": "backstage-item-section",
                                "contents": [{
                                  "backstagePostThreadRenderer": {
                                    "post": {
                                      "backstagePostRenderer": {
                                        "postId": "{{postId}}",
                                        "authorText": { "runs": [{ "text": "YouTube" }] },
                                        "contentText": { "runs": [{ "text": "Post body" }] },
                                        "publishedTimeText": { "runs": [{ "text": "1 hour ago" }] }
                                      }
                                    }
                                  }
                                }]
                              }
                            },
                            {
                              "itemSectionRenderer": {
                                "targetId": "comments-section",
                                "contents": [{
                                  "continuationItemRenderer": {
                                    "continuationEndpoint": {
                                      "commandMetadata": { "webCommandMetadata": { "apiUrl": "/youtubei/v1/browse" } },
                                      "continuationCommand": { "token": "{{commentsToken}}" }
                                    }
                                  }
                                }]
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
            """);

        public static HttpResponseMessage PostDetailWithPollAndActions(string postId) => Json(
            $$"""
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [{
                    "tabRenderer": {
                      "selected": true,
                      "content": {
                        "sectionListRenderer": {
                          "contents": [{
                            "itemSectionRenderer": {
                              "sectionIdentifier": "backstage-item-section",
                              "contents": [{
                                "backstagePostThreadRenderer": {
                                  "post": {
                                    "backstagePostRenderer": {
                                      "postId": "{{postId}}",
                                      "authorText": { "runs": [{ "text": "YouTube" }] },
                                      "authorEndpoint": { "browseEndpoint": { "browseId": "UCBR8-60-B28hp2BmDPdntcQ" } },
                                      "contentText": { "runs": [{ "text": "Vote now!" }] },
                                      "publishedTimeText": { "runs": [{ "text": "1 hour ago" }] },
                                      "actionButtons": {
                                        "commentActionButtonsRenderer": {
                                          "likeButton": {
                                            "toggleButtonRenderer": {
                                              "isToggled": false,
                                              "defaultServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_LIKE_TOKEN" } },
                                              "toggledServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_UNLIKE_TOKEN" } }
                                            }
                                          },
                                          "dislikeButton": {
                                            "toggleButtonRenderer": {
                                              "isToggled": false,
                                              "defaultServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_DISLIKE_TOKEN" } },
                                              "toggledServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_UNDISLIKE_TOKEN" } }
                                            }
                                          }
                                        }
                                      },
                                      "backstageAttachment": {
                                        "pollRenderer": {
                                          "type": "POLL_TYPE_TEXT",
                                          "totalVotes": { "simpleText": "5 votes" },
                                          "choices": [
                                            {
                                              "text": { "simpleText": "Yes" },
                                              "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_VOTE_0" } },
                                              "deselectServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_UNVOTE_0" } }
                                            },
                                            {
                                              "text": { "simpleText": "No" },
                                              "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_VOTE_1" } }
                                            }
                                          ]
                                        }
                                      }
                                    }
                                  }
                                }
                              }]
                            }
                          }]
                        }
                      }
                    }
                  }]
                }
              }
            }
            """);

        public static HttpResponseMessage ChannelPostsPage(string postId, string detailParams, string? continuation)
        {
            var contJson = continuation is null
                ? ""
                : $$$$$""" ,{"continuationItemRenderer":{"continuationEndpoint":{"continuationCommand":{"token":"{{{{{continuation}}}}}"}}}}""";

            return Json($$"""
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [{
                    "tabRenderer": {
                      "selected": true,
                      "content": {
                        "sectionListRenderer": {
                          "contents": [{
                            "itemSectionRenderer": {
                              "contents": [
                                {
                                  "backstagePostThreadRenderer": {
                                    "post": {
                                      "backstagePostRenderer": {
                                        "postId": "{{postId}}",
                                        "authorText": { "runs": [{ "text": "YouTube" }] },
                                        "authorEndpoint": { "browseEndpoint": { "browseId": "UCBR8-60-B28hp2BmDPdntcQ" } },
                                        "contentText": { "runs": [{ "text": "Channel post {{postId}}" }] },
                                        "publishedTimeText": {
                                          "runs": [{
                                            "text": "2 hours ago",
                                            "navigationEndpoint": { "browseEndpoint": { "browseId": "FEpost_detail", "params": "{{detailParams}}" } }
                                          }]
                                        }
                                      }
                                    }
                                  }
                                }{{contJson}}
                              ]
                            }
                          }]
                        }
                      }
                    }
                  }]
                }
              }
            }
            """);
        }

        public static HttpResponseMessage PostCommentsPage(
            string commentText,
            string replyToken,
            string? nextThreadsToken,
            string newestToken)
        {
            var nextThreadsJson = nextThreadsToken is null
                ? ""
                : $$$$$""",{"continuationItemRenderer":{"continuationEndpoint":{"commandMetadata":{"webCommandMetadata":{"apiUrl":"/youtubei/v1/browse"}},"continuationCommand":{"token":"{{{{{nextThreadsToken}}}}}"}}}}""";
            return Json($$"""
            {
              "onResponseReceivedEndpoints": [
                {
                  "reloadContinuationItemsCommand": {
                    "continuationItems": [
                      {
                        "commentsHeaderRenderer": {
                          "sortMenu": {
                            "sortFilterSubMenuRenderer": {
                              "subMenuItems": [
                                { "title": "Top comments", "selected": true, "serviceEndpoint": { "continuationCommand": { "token": "TOP_TOK" } } },
                                { "title": "Newest first", "selected": false, "serviceEndpoint": { "continuationCommand": { "token": "{{newestToken}}" } } }
                              ]
                            }
                          }
                        }
                      },
                      {
                        "commentThreadRenderer": {
                          "comment": {
                            "commentRenderer": {
                              "commentId": "UgxTopComment123",
                              "authorText": { "simpleText": "Commenter" },
                              "contentText": { "simpleText": "{{commentText}}" },
                              "publishedTimeText": { "runs": [{ "text": "10 minutes ago" }] }
                            }
                          },
                          "replies": {
                            "commentRepliesRenderer": {
                              "contents": [{
                                "continuationItemRenderer": {
                                  "continuationEndpoint": {
                                    "commandMetadata": { "webCommandMetadata": { "apiUrl": "/youtubei/v1/browse" } },
                                    "continuationCommand": { "token": "{{replyToken}}" }
                                  }
                                }
                              }]
                            }
                          }
                        }
                      }{{nextThreadsJson}}
                    ]
                  }
                }
              ]
            }
            """);
        }

        public static HttpResponseMessage PostDetailWithQuizAndLikedState(string postId) => Json(
            $$"""
            {
              "contents": {
                "twoColumnBrowseResultsRenderer": {
                  "tabs": [{
                    "tabRenderer": {
                      "selected": true,
                      "content": {
                        "sectionListRenderer": {
                          "contents": [{
                            "itemSectionRenderer": {
                              "sectionIdentifier": "backstage-item-section",
                              "contents": [{
                                "backstagePostThreadRenderer": {
                                  "post": {
                                    "backstagePostRenderer": {
                                      "postId": "{{postId}}",
                                      "authorText": { "runs": [{ "text": "YouTube" }] },
                                      "contentText": { "runs": [{ "text": "Quiz time" }] },
                                      "publishedTimeText": { "runs": [{ "text": "1 hour ago" }] },
                                      "voteStatus": "LIKE",
                                      "backstageAttachment": {
                                        "quizRenderer": {
                                          "totalVotes": { "simpleText": "10 answered" },
                                          "choices": [
                                            {
                                              "text": { "simpleText": "Wrong" },
                                              "isCorrect": false,
                                              "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_QUIZ_0" } }
                                            },
                                            {
                                              "text": { "simpleText": "Right" },
                                              "isCorrect": true,
                                              "explanation": { "simpleText": "Because!" },
                                              "selectServiceEndpoint": { "performCommentActionEndpoint": { "action": "SECRET_QUIZ_1" } }
                                            }
                                          ]
                                        }
                                      }
                                    }
                                  }
                                }
                              }]
                            }
                          }]
                        }
                      }
                    }
                  }]
                }
              }
            }
            """);

        public static HttpResponseMessage PostCommentsPageWithCreate(string createParams) => Json($$"""
            {
              "onResponseReceivedEndpoints": [{
                "reloadContinuationItemsCommand": {
                  "continuationItems": [{
                    "commentsHeaderRenderer": {
                      "createRenderer": {
                        "commentSimpleboxRenderer": {
                          "submitButton": {
                            "buttonRenderer": {
                              "serviceEndpoint": {
                                "createCommentEndpoint": { "createCommentParams": "{{createParams}}" }
                              }
                            }
                          }
                        }
                      }
                    }
                  }]
                }
              }]
            }
            """);

        public static HttpResponseMessage PostCommentsRepliesPage(string replyText, string? nextToken)
        {
            var contJson = nextToken is null
                ? ""
                : $$$$$""" ,{"continuationItemRenderer":{"continuationEndpoint":{"commandMetadata":{"webCommandMetadata":{"apiUrl":"/youtubei/v1/browse"}},"continuationCommand":{"token":"{{{{{nextToken}}}}}"}}}}""";

            return Json($$"""
            {
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [
                    {
                      "commentRenderer": {
                        "commentId": "UgxTopComment123.Reply1",
                        "authorText": { "simpleText": "Replier" },
                        "contentText": { "simpleText": "{{replyText}}" },
                        "publishedTimeText": { "runs": [{ "text": "1 minute ago" }] }
                      }
                    }{{contJson}}
                  ]
                }
              }]
            }
            """);
        }

        public static HttpResponseMessage CreatedComment(string text) => Json($$"""
            {
              "actionResult": { "status": "STATUS_SUCCEEDED" },
              "actions": [{
                "createCommentAction": {
                  "contents": {
                    "commentRenderer": {
                      "commentId": "UgxCreatedPostComment",
                      "authorText": { "simpleText": "Me" },
                      "contentText": { "simpleText": "{{text}}" },
                      "publishedTimeText": { "runs": [{ "text": "0 seconds ago" }] }
                    }
                  }
                }
              }]
            }
            """);

        private static HttpResponseMessage Json(string body, string contentType = "application/json") =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Post))]
internal sealed partial class PostTestJsonContext : JsonSerializerContext;
