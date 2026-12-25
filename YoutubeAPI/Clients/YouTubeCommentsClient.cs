using System.Runtime.CompilerServices;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

public interface ICommentsClient
{
    Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(VideoId videoId, CommentSort sort = CommentSort.Top, CancellationToken cancellationToken = default);
    Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(string videoId, CommentSort sort = CommentSort.Top, CancellationToken cancellationToken = default);
    Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(CommentThreadsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<CommentThread> GetThreadsAsync(VideoId videoId, CommentSort sort = CommentSort.Top, CancellationToken cancellationToken = default);
    IAsyncEnumerable<CommentThread> GetThreadsAsync(string videoId, CommentSort sort = CommentSort.Top, CancellationToken cancellationToken = default);
    Task<Page<Comment, CommentRepliesContinuation>> GetRepliesPageAsync(CommentRepliesContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<Comment> GetRepliesAsync(CommentRepliesContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<Comment> GetRepliesAsync(CommentThread thread, CancellationToken cancellationToken = default);
    Task<string> TranslateAsync(CommentId commentId, string text, string? targetLanguage = null, CancellationToken cancellationToken = default);
    Task<string> TranslateAsync(string commentId, string text, string? targetLanguage = null, CancellationToken cancellationToken = default);
    Task<string> TranslateAsync(Comment comment, string? targetLanguage = null, CancellationToken cancellationToken = default);
    Task<Comment> CreateAsync(VideoId videoId, string text, CancellationToken cancellationToken = default);
    Task<Comment> CreateAsync(string videoId, string text, CancellationToken cancellationToken = default);
    Task<Comment> ReplyAsync(Comment parent, string text, CancellationToken cancellationToken = default);
    Task<Comment> EditAsync(Comment comment, string text, CancellationToken cancellationToken = default);
    Task DeleteAsync(Comment comment, CancellationToken cancellationToken = default);
    Task LikeAsync(Comment comment, CancellationToken cancellationToken = default);
    Task UnlikeAsync(Comment comment, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for querying video comment threads and nested replies.
/// </summary>
public sealed class YouTubeCommentsClient : ICommentsClient
{
    private readonly IYouTubeCommentsHandler _handler;

    internal YouTubeCommentsClient(IYouTubeCommentsHandler handler)
    {
        _handler = handler;
    }

    /// <summary>
    ///     Retrieves the first page of top-level comment threads for a YouTube video.
    /// </summary>
    /// <param name="videoId">The unique video identifier.</param>
    /// <param name="sort">The sort order for the comment threads (defaults to <see cref="CommentSort.Top" />).</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding a page of comment threads with an optional continuation token.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(
        VideoId videoId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.GetThreadsPageAsync(videoId, sort, cancellationToken);
    }
    public Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(
        string videoId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default)
    {
        return GetThreadsPageAsync(VideoId.Parse(videoId), sort, cancellationToken);
    }

    public IAsyncEnumerable<CommentThread> GetThreadsAsync(
        VideoId videoId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default)
    {
        return PageItems.Stream<CommentThread, CommentThreadsContinuation>(
            token => GetThreadsPageAsync(videoId, sort, token),
            (continuation, token) => GetThreadsPageAsync(continuation, token),
            cancellationToken);
    }

    public IAsyncEnumerable<CommentThread> GetThreadsAsync(
        string videoId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default)
    {
        return GetThreadsAsync(VideoId.Parse(videoId), sort, cancellationToken);
    }


    /// <summary>
    ///     Retrieves the next page of top-level comment threads for a YouTube video using a continuation token.
    /// </summary>
    /// <param name="continuation">The continuation token from a previous comment threads page.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the next page of comment threads with an optional continuation token.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(
        CommentThreadsContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.GetThreadsPageAsync(continuation, cancellationToken);
    }

    /// <summary>
    ///     Retrieves a page of replies for a specific comment thread using a continuation token.
    /// </summary>
    /// <param name="continuation">
    ///     The continuation token returned in <see cref="CommentThread.NextReplies" /> or from a prior
    ///     replies page.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding a page of reply comments with an optional continuation token.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Page<Comment, CommentRepliesContinuation>> GetRepliesPageAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.GetRepliesPageAsync(continuation, cancellationToken);
    }
    public IAsyncEnumerable<Comment> GetRepliesAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        return PageItems.Stream<Comment, CommentRepliesContinuation>(
            token => GetRepliesPageAsync(continuation, token),
            GetRepliesPageAsync,
            cancellationToken);
    }


    public async IAsyncEnumerable<Comment> GetRepliesAsync(
        CommentThread thread,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(thread);
        foreach (var reply in thread.Replies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return reply;
        }

        if (thread.NextReplies is not null)
        {
            await foreach (var reply in GetRepliesAsync(thread.NextReplies, cancellationToken)
                               .WithCancellation(cancellationToken))
            {
                yield return reply;
            }
        }
    }
    public Task<string> TranslateAsync(
        CommentId commentId,
        string text,
        string? targetLanguage = null,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.TranslateAsync(commentId, text, targetLanguage, cancellationToken);
    }

    public Task<string> TranslateAsync(string commentId, string text, string? targetLanguage = null,
        CancellationToken cancellationToken = default)
    {
        return TranslateAsync(CommentId.Parse(commentId), text, targetLanguage, cancellationToken);
    }

    public Task<string> TranslateAsync(
        Comment comment,
        string? targetLanguage = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.TranslateAsync(comment, targetLanguage, cancellationToken);
    }

    public Task<Comment> CreateAsync(VideoId videoId, string text, CancellationToken cancellationToken = default)
    {
        return _handler.CreateCommentAsync(videoId, text, cancellationToken);
    }

    public Task<Comment> CreateAsync(string videoId, string text, CancellationToken cancellationToken = default)
    {
        return CreateAsync(VideoId.Parse(videoId), text, cancellationToken);
    }

    public Task<Comment> ReplyAsync(Comment parent, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parent);
        var action = parent.Actions.Value.Reply
            ?? throw new InvalidOperationException("This comment does not have a reply action.");
        return _handler.CreateReplyAsync(action, text, cancellationToken);
    }

    public Task<Comment> EditAsync(Comment comment, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var action = comment.Actions.Value.Edit
            ?? throw new InvalidOperationException("This comment does not have an edit action.");
        return _handler.UpdateCommentAsync(action, text, cancellationToken);
    }

    public Task DeleteAsync(Comment comment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var action = comment.Actions.Value.Delete
            ?? throw new InvalidOperationException("This comment does not have a delete action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public Task LikeAsync(Comment comment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var action = comment.Actions.Value.Like
            ?? throw new InvalidOperationException("This comment does not have a like action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public Task UnlikeAsync(Comment comment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comment);
        var action = comment.Actions.Value.Unlike
            ?? throw new InvalidOperationException("This comment does not have an unlike action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }
}