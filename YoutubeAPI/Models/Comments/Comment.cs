using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Comments;

/// <summary>
///     Represents a comment on a YouTube video.
/// </summary>
public sealed record Comment(
    CommentId Id,
    CommentAuthor Author,
    string Text,
    string PublishedText,
    DateTimeOffset? PublishedAt,
    long? LikeCount,
    bool IsPinned,
    bool IsHearted,
    bool IsEdited,
    bool IsLiked = false,
    bool CanReply = false,
    bool CanEdit = false,
    bool CanDelete = false,
    bool CanLike = false,
    bool CanTranslate = false)
{
    [JsonIgnore]
    internal ModelState<CommentActions> Actions { get; init; }

    /// <summary>
    ///     The animated image attachment, when the comment includes one.
    /// </summary>
    public Thumbnail? Gif { get; init; }

    /// <summary>
    ///     The number of nested replies to this comment, when reported by YouTube.
    /// </summary>
    public int? ReplyCount { get; init; }

    /// <summary>
    ///     Initial nested replies returned inline with this comment, if any.
    /// </summary>
    public IReadOnlyList<Comment> Replies { get; init; } = [];

    /// <summary>
    ///     Continuation token for loading nested replies to this comment, if any.
    /// </summary>
    public CommentRepliesContinuation? NextReplies { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal Comment(
        CommentId id,
        CommentAuthor author,
        string text,
        string publishedText,
        DateTimeOffset? publishedAt,
        long? likeCount,
        bool isPinned,
        bool isHearted,
        bool isEdited,
        bool isLiked,
        CommentActions actions,
        bool isTranslationAvailable = false)
        : this(id, author, text, publishedText, publishedAt, likeCount, isPinned, isHearted, isEdited, isLiked,
            !string.IsNullOrWhiteSpace(actions.Reply),
            !string.IsNullOrWhiteSpace(actions.Edit),
            !string.IsNullOrWhiteSpace(actions.Delete),
            !string.IsNullOrWhiteSpace(isLiked ? actions.Unlike : actions.Like),
            isTranslationAvailable || !string.IsNullOrWhiteSpace(actions.Translate))
    {
        Actions = new ModelState<CommentActions>(actions);
    }

    public Task<Comment> ReplyAsync(string text, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.ReplyAsync(this, text, cancellationToken);

    public Task<Comment> EditAsync(string text, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.EditAsync(this, text, cancellationToken);

    public Task DeleteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.DeleteAsync(this, cancellationToken);

    public Task LikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.LikeAsync(this, cancellationToken);

    public Task UnlikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.UnlikeAsync(this, cancellationToken);

    public Task<string> TranslateAsync(
        string? targetLanguage = null,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.TranslateAsync(this, targetLanguage, cancellationToken);
}

internal readonly record struct CommentActions(
    string? Like,
    string? Unlike,
    string? Edit,
    string? Delete,
    string? Reply,
    string? Translate = null);