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
    Task<string> TranslateAsync(CommentId commentId, string text, string? targetLanguage = null, CancellationToken cancellationToken = default);
    Task PerformActionAsync(string action, CancellationToken cancellationToken = default);
    Task<Comment> CreateAsync(VideoId videoId, string text, CancellationToken cancellationToken = default);
    Task<Comment> CreateAsync(string videoId, string text, CancellationToken cancellationToken = default);
    Task<Comment> CreateReplyAsync(string replyAction, string text, CancellationToken cancellationToken = default);
    Task<Comment> UpdateCommentAsync(string updateAction, string text, CancellationToken cancellationToken = default);
    Task DeleteCommentAsync(string deleteAction, CancellationToken cancellationToken = default);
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


    /// <summary>
    ///     Translates a comment's text using YouTube's native comment translation endpoint.
    /// </summary>
    /// <param name="commentId">The unique comment identifier.</param>
    /// <param name="text">The original comment text to translate.</param>
    /// <param name="targetLanguage">
    ///     The target language code (e.g. "en", "es"). When <c>null</c> or empty, uses the client's configured
    ///     <see cref="YouTubeClientOptions.Language" />.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the translated comment text.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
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

    /// <summary>
    ///     Performs a comment action (such as liking or unliking a comment) using an InnerTube action token.
    /// </summary>
    /// <param name="action">The InnerTube <c>performCommentActionEndpoint.action</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task PerformActionAsync(string action, CancellationToken cancellationToken = default)
    {
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public Task<Comment> CreateAsync(
        VideoId videoId,
        string text,
        CancellationToken cancellationToken = default)
    {
        return _handler.CreateCommentAsync(videoId, text, cancellationToken);
    }

    public Task<Comment> CreateAsync(
        string videoId,
        string text,
        CancellationToken cancellationToken = default)
    {
        return CreateAsync(VideoId.Parse(videoId), text, cancellationToken);
    }

    /// <summary>
    ///     Posts a reply to an existing comment using its InnerTube <c>createReplyParams</c> token.
    /// </summary>
    /// <param name="replyAction">The InnerTube <c>createCommentReplyEndpoint.createReplyParams</c> token.</param>
    /// <param name="text">The reply text to post.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the created <see cref="Comment" />.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Comment> CreateReplyAsync(
        string replyAction,
        string text,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.CreateReplyAsync(replyAction, text, cancellationToken);
    }

    /// <summary>
    ///     Updates the text of an existing comment using its InnerTube <c>updateCommentParams</c> token.
    /// </summary>
    /// <param name="updateAction">The InnerTube <c>updateCommentEndpoint.updateCommentParams</c> token.</param>
    /// <param name="text">The updated comment text.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the updated <see cref="Comment" />.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Comment> UpdateCommentAsync(
        string updateAction,
        string text,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Comments handler is not configured.")
            : _handler.UpdateCommentAsync(updateAction, text, cancellationToken);
    }

    /// <summary>
    ///     Deletes a comment using its InnerTube delete action token.
    /// </summary>
    /// <param name="deleteAction">The InnerTube <c>performCommentActionEndpoint.action</c> token.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task DeleteCommentAsync(
        string deleteAction,
        CancellationToken cancellationToken = default)
    {
        return PerformActionAsync(deleteAction, cancellationToken);
    }
}