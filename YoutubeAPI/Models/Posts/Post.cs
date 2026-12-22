using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Posts;

/// <summary>
///     Represents a YouTube channel post (text, image, gallery, poll, quiz, embedded video/playlist, or shared post).
/// </summary>
public sealed record Post(
    PostId Id,
    ChannelSummary Author,
    Uri Url,
    string Text,
    string PublishedText,
    DateTimeOffset? PublishedAt,
    long? LikeCount,
    long? CommentCount,
    bool IsEdited,
    bool IsMembersOnly,
    PostAttachment? Attachment,
    bool IsLiked = false,
    bool IsDisliked = false,
    bool CanLike = false,
    bool CanDislike = false)
{
    /// <summary>
    ///     Gets structured text runs (plain text, channel mentions, video links, hashtags, and external URLs)
    ///     extracted from the post body, when available.
    /// </summary>
    public IReadOnlyList<PostTextRun> TextRuns { get; init; } = [];

    /// <summary>
    ///     Gets the viewer's current vote status on this post.
    /// </summary>
    [JsonIgnore]
    public PostVoteStatus VoteStatus => IsLiked
        ? PostVoteStatus.Like
        : IsDisliked
            ? PostVoteStatus.Dislike
            : PostVoteStatus.Indifferent;

    [JsonIgnore]
    internal ModelState<PostActions> Actions { get; init; }

    [JsonIgnore]
    internal ModelState<string?> DetailParams { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal Post(
        PostId id,
        ChannelSummary author,
        Uri url,
        string text,
        string publishedText,
        DateTimeOffset? publishedAt,
        long? likeCount,
        long? commentCount,
        bool isEdited,
        bool isMembersOnly,
        PostAttachment? attachment,
        bool isLiked,
        bool isDisliked,
        PostActions actions,
        string? detailParams)
        : this(
            id,
            author,
            url,
            text,
            publishedText,
            publishedAt,
            likeCount,
            commentCount,
            isEdited,
            isMembersOnly,
            attachment,
            isLiked,
            isDisliked,
            !string.IsNullOrWhiteSpace(isLiked ? actions.Unlike : actions.Like),
            !string.IsNullOrWhiteSpace(isDisliked ? actions.Undislike : actions.Dislike))
    {
        Actions = new ModelState<PostActions>(actions);
        DetailParams = new ModelState<string?>(detailParams);
    }

    /// <summary>
    ///     Loads the latest full details for this post from YouTube.
    /// </summary>
    public Task<Post> GetDetailsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.GetAsync(Id, cancellationToken);

    /// <summary>
    ///     Retrieves the first page of top-level comment threads for this post.
    /// </summary>
    public Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.GetCommentsPageAsync(Id, sort, cancellationToken);

    /// <summary>
    ///     Streams top-level comment threads for this post across pages.
    /// </summary>
    public IAsyncEnumerable<CommentThread> GetCommentsAsync(
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.GetCommentsAsync(Id, sort, cancellationToken);

    /// <summary>
    ///     Posts a new top-level comment on this post. Requires authentication.
    /// </summary>
    public Task<Comment> CommentAsync(string text, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.CreateCommentAsync(Id, text, cancellationToken);

    /// <summary>
    ///     Likes this post. Requires authentication.
    /// </summary>
    public Task LikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.LikeAsync(this, cancellationToken);

    /// <summary>
    ///     Removes the viewer's like from this post. Requires authentication.
    /// </summary>
    public Task UnlikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.UnlikeAsync(this, cancellationToken);

    /// <summary>
    ///     Dislikes this post. Requires authentication.
    /// </summary>
    public Task DislikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.DislikeAsync(this, cancellationToken);

    /// <summary>
    ///     Removes the viewer's dislike from this post. Requires authentication.
    /// </summary>
    public Task UndislikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.UndislikeAsync(this, cancellationToken);
}

/// <summary>
///     Represents a single segment of rich text within a post body.
/// </summary>
public sealed record PostTextRun(
    string Text,
    Uri? Url = null,
    ChannelId? ChannelId = null,
    VideoId? VideoId = null,
    bool IsHashtag = false);

internal readonly record struct PostActions(
    string? Like,
    string? Unlike,
    string? Dislike,
    string? Undislike);
