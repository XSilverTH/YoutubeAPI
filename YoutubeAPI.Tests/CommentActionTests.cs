using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class CommentActionTests
{
    [Fact]
    public async Task CommentActionsAreBoundToClientAndTokensStayOutOfJson()
    {
        const string videoId = "dQw4w9WgXcQ";
        const string likeToken = "comment-like-secret";
        const string unlikeToken = "comment-unlike-secret";
        var handler = new RecordingHandler(
            Response.Bootstrap, Response.Threads, Response.Empty, Response.Empty);
        using var httpClient = new HttpClient(handler);
        var originalClient = new YouTubeClient(httpClient);
        var page = await originalClient.Videos.Comments.GetThreadsPageAsync(
            CommentThreadsContinuation.Import(new CommentThreadsContinuation("threads-token", videoId).Export()));
        var comment = Assert.Single(page.Items).TopLevelComment;

        Assert.True(comment.CanLike);
        var serialized = JsonSerializer.Serialize(comment, CommentActionJsonContext.Default.Comment);
        Assert.DoesNotContain(likeToken, serialized);
        Assert.DoesNotContain(unlikeToken, serialized);
        var detached = JsonSerializer.Deserialize(serialized, CommentActionJsonContext.Default.Comment)!;
        Assert.True(detached.CanLike);
        originalClient.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => comment.LikeAsync());

        using var secondClient = new YouTubeClient(httpClient);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            secondClient.Videos.Comments.LikeAsync(detached));
        await secondClient.Videos.Comments.LikeAsync(comment);
        await secondClient.Videos.Comments.UnlikeAsync(comment);
        using var likeRequest = JsonDocument.Parse(handler.Bodies[1]);
        using var unlikeRequest = JsonDocument.Parse(handler.Bodies[2]);
        Assert.Equal(likeToken, Assert.Single(likeRequest.RootElement.GetProperty("actions").EnumerateArray()).GetString());
        Assert.Equal(unlikeToken, Assert.Single(unlikeRequest.RootElement.GetProperty("actions").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task RepliesPageExtractsButtonContinuationAndNestedSubThreads()
    {
        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.RepliesWithButtonContinuationAndNestedThread,
            Response.RepliesWithButtonViewModelContinuation);
        using var httpClient = new HttpClient(handler);
        using var client = new YouTubeClient(httpClient);

        var firstPage = await client.Videos.Comments.GetRepliesPageAsync(
            new CommentRepliesContinuation("initial-replies-token", "root-comment"));

        Assert.Equal(2, firstPage.Items.Count);
        var flatReply = firstPage.Items[0];
        Assert.Equal("root-comment.reply-1", flatReply.Id.Value);
        Assert.Empty(flatReply.Replies);
        Assert.Null(flatReply.NextReplies);

        var parentReply = firstPage.Items[1];
        Assert.Equal("root-comment.reply-2", parentReply.Id.Value);
        Assert.Equal(3, parentReply.ReplyCount);
        var nestedReply = Assert.Single(parentReply.Replies);
        Assert.Equal("root-comment.reply-2.nested-1", nestedReply.Id.Value);
        Assert.NotNull(parentReply.NextReplies);
        Assert.Equal("nested-more-token", parentReply.NextReplies!.Token);
        Assert.Equal("browse", parentReply.NextReplies.Endpoint);

        Assert.NotNull(firstPage.Next);
        Assert.Equal("page-2-button-token", firstPage.Next!.Token);
        Assert.Equal("next", firstPage.Next.Endpoint);

        var secondPage = await client.Videos.Comments.GetRepliesPageAsync(firstPage.Next);
        Assert.NotNull(secondPage.Next);
        Assert.Equal("page-3-viewmodel-token", secondPage.Next!.Token);
        Assert.Equal("browse", secondPage.Next.Endpoint);
    }

    private sealed class RecordingHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            return _responses.Dequeue();
        }
    }

    private static class Response
    {
        public static HttpResponseMessage Bootstrap => Json("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>", "text/html");
        public static HttpResponseMessage Threads => Json("""
            {"onResponseReceivedEndpoints":[{"appendContinuationItemsAction":{"continuationItems":[{"commentThreadRenderer":{"comment":{"commentRenderer":{"commentId":"comment-id","contentText":{"simpleText":"Test comment"},"actionButtons":{"commentActionButtonsRenderer":{"likeButton":{"toggleButtonRenderer":{"defaultServiceEndpoint":{"performCommentActionEndpoint":{"action":"comment-like-secret"}},"toggledServiceEndpoint":{"performCommentActionEndpoint":{"action":"comment-unlike-secret"}}}}}}}}}}]}}]}
            """);
        public static HttpResponseMessage RepliesWithButtonContinuationAndNestedThread => Json("""
            {
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [
                    {
                      "commentRenderer": {
                        "commentId": "root-comment.reply-1",
                        "contentText": { "simpleText": "First reply" }
                      }
                    },
                    {
                      "commentThreadRenderer": {
                        "comment": {
                          "commentRenderer": {
                            "commentId": "root-comment.reply-2",
                            "contentText": { "simpleText": "Reply with sub-replies" }
                          }
                        },
                        "replies": {
                          "commentRepliesRenderer": {
                            "viewReplies": {
                              "buttonRenderer": {
                                "text": { "simpleText": "3 replies" }
                              }
                            },
                            "subThreads": [
                              {
                                "commentRenderer": {
                                  "commentId": "root-comment.reply-2.nested-1",
                                  "contentText": { "simpleText": "Nested reply" }
                                }
                              },
                              {
                                "continuationItemRenderer": {
                                  "button": {
                                    "buttonRenderer": {
                                      "command": {
                                        "commandMetadata": { "webCommandMetadata": { "apiUrl": "/youtubei/v1/browse" } },
                                        "continuationCommand": { "token": "nested-more-token" }
                                      }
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
                      "continuationItemRenderer": {
                        "button": {
                          "buttonRenderer": {
                            "text": { "runs": [{ "text": "Show more replies" }] },
                            "command": {
                              "commandMetadata": { "webCommandMetadata": { "apiUrl": "/youtubei/v1/next" } },
                              "continuationCommand": { "token": "page-2-button-token" }
                            }
                          }
                        }
                      }
                    }
                  ]
                }
              }]
            }
            """);
        public static HttpResponseMessage RepliesWithButtonViewModelContinuation => Json("""
            {
              "onResponseReceivedEndpoints": [{
                "appendContinuationItemsAction": {
                  "continuationItems": [
                    {
                      "continuationItemRenderer": {
                        "button": {
                          "buttonViewModel": {
                            "onTap": {
                              "innertubeCommand": {
                                "commandMetadata": { "webCommandMetadata": { "apiUrl": "/youtubei/v1/browse" } },
                                "continuationCommand": { "token": "page-3-viewmodel-token" }
                              }
                            }
                          }
                        }
                      }
                    }
                  ]
                }
              }]
            }
            """);
        public static HttpResponseMessage Empty => Json("{}");
        private static HttpResponseMessage Json(string body, string contentType = "application/json") => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Comment))]
internal sealed partial class CommentActionJsonContext : JsonSerializerContext;
