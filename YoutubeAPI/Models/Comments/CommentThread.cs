using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Models.Comments;

/// <summary>
///     Represents a top-level comment thread on a YouTube video, including initial replies and optional continuation.
/// </summary>
public sealed record CommentThread(
    Comment TopLevelComment,
    int? ReplyCount,
    IReadOnlyList<Comment> Replies,
    CommentRepliesContinuation? NextReplies)
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    public IAsyncEnumerable<Comment> GetRepliesAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.GetRepliesAsync(this, cancellationToken);
}