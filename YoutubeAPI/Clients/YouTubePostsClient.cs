using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>
///     Provides operations for reading YouTube posts, browsing and posting post comments, and performing
///     authenticated viewer interactions (likes, dislikes, poll votes, and quiz answers).
/// </summary>
public interface IPostsClient
{
    Task<Post> GetAsync(PostId postId, CancellationToken cancellationToken = default);
    Task<Post> GetAsync(string postId, CancellationToken cancellationToken = default);

    Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostId postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default);

    Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        string postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default);

    Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostCommentThreadsContinuation continuation,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<CommentThread> GetCommentsAsync(
        PostId postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<CommentThread> GetCommentsAsync(
        string postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default);

    Task<Page<Comment, CommentRepliesContinuation>> GetCommentRepliesPageAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<Comment> GetCommentRepliesAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<Comment> GetCommentRepliesAsync(
        CommentThread thread,
        CancellationToken cancellationToken = default);

    Task<Comment> CreateCommentAsync(PostId postId, string text, CancellationToken cancellationToken = default);
    Task<Comment> CreateCommentAsync(string postId, string text, CancellationToken cancellationToken = default);

    Task LikeAsync(Post post, CancellationToken cancellationToken = default);
    Task LikeAsync(PostId postId, CancellationToken cancellationToken = default);
    Task LikeAsync(string postId, CancellationToken cancellationToken = default);

    Task UnlikeAsync(Post post, CancellationToken cancellationToken = default);
    Task UnlikeAsync(PostId postId, CancellationToken cancellationToken = default);
    Task UnlikeAsync(string postId, CancellationToken cancellationToken = default);

    Task DislikeAsync(Post post, CancellationToken cancellationToken = default);
    Task DislikeAsync(PostId postId, CancellationToken cancellationToken = default);
    Task DislikeAsync(string postId, CancellationToken cancellationToken = default);

    Task UndislikeAsync(Post post, CancellationToken cancellationToken = default);
    Task UndislikeAsync(PostId postId, CancellationToken cancellationToken = default);
    Task UndislikeAsync(string postId, CancellationToken cancellationToken = default);

    Task VoteAsync(PollChoice choice, CancellationToken cancellationToken = default);
    Task VoteAsync(PostId postId, int choiceIndex, CancellationToken cancellationToken = default);
    Task VoteAsync(string postId, int choiceIndex, CancellationToken cancellationToken = default);

    Task UnvoteAsync(PollChoice choice, CancellationToken cancellationToken = default);
    Task UnvoteAsync(PostId postId, CancellationToken cancellationToken = default);
    Task UnvoteAsync(string postId, CancellationToken cancellationToken = default);

    Task AnswerQuizAsync(QuizChoice choice, CancellationToken cancellationToken = default);
    Task AnswerQuizAsync(PostId postId, int choiceIndex, CancellationToken cancellationToken = default);
    Task AnswerQuizAsync(string postId, int choiceIndex, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for querying and interacting with YouTube posts.
/// </summary>
public sealed class YouTubePostsClient : IPostsClient
{
    private readonly IYouTubePostsHandler _handler;
    private readonly ICommentsClient _comments;
    private readonly InnerTubeSession _session;

    internal YouTubePostsClient(
        IYouTubePostsHandler handler,
        ICommentsClient comments,
        InnerTubeSession session)
    {
        _handler = handler;
        _comments = comments;
        _session = session;
    }

    public Task<Post> GetAsync(PostId postId, CancellationToken cancellationToken = default) =>
        _handler.GetAsync(postId, cancellationToken);

    public Task<Post> GetAsync(string postId, CancellationToken cancellationToken = default) =>
        GetAsync(PostId.Parse(postId), cancellationToken);

    public Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostId postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        _handler.GetCommentsPageAsync(postId, sort, cancellationToken);

    public Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        string postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        GetCommentsPageAsync(PostId.Parse(postId), sort, cancellationToken);

    public Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostCommentThreadsContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _handler.GetCommentsPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<CommentThread> GetCommentsAsync(
        PostId postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        PageItems.Stream<CommentThread, PostCommentThreadsContinuation>(
            token => _handler.GetCommentsPageAsync(postId, sort, token),
            (continuation, token) => _handler.GetCommentsPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<CommentThread> GetCommentsAsync(
        string postId,
        CommentSort sort = CommentSort.Top,
        CancellationToken cancellationToken = default) =>
        GetCommentsAsync(PostId.Parse(postId), sort, cancellationToken);

    public Task<Page<Comment, CommentRepliesContinuation>> GetCommentRepliesPageAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _comments.GetRepliesPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<Comment> GetCommentRepliesAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _comments.GetRepliesAsync(continuation, cancellationToken);

    public IAsyncEnumerable<Comment> GetCommentRepliesAsync(
        CommentThread thread,
        CancellationToken cancellationToken = default) =>
        _comments.GetRepliesAsync(thread, cancellationToken);

    public Task<Comment> CreateCommentAsync(PostId postId, string text, CancellationToken cancellationToken = default) =>
        _handler.CreateCommentAsync(postId, text, cancellationToken);

    public Task<Comment> CreateCommentAsync(string postId, string text, CancellationToken cancellationToken = default) =>
        CreateCommentAsync(PostId.Parse(postId), text, cancellationToken);

    public Task LikeAsync(Post post, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        _session.EnsureAuthenticated();
        var action = post.Actions.Value.Like
            ?? throw new InvalidOperationException("This post does not have a like action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task LikeAsync(PostId postId, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (post.IsLiked)
            return;

        await LikeAsync(post, cancellationToken).ConfigureAwait(false);
    }

    public Task LikeAsync(string postId, CancellationToken cancellationToken = default) =>
        LikeAsync(PostId.Parse(postId), cancellationToken);

    public Task UnlikeAsync(Post post, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        _session.EnsureAuthenticated();
        var action = post.Actions.Value.Unlike
            ?? throw new InvalidOperationException("This post does not have an unlike action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task UnlikeAsync(PostId postId, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (!post.IsLiked)
            return;

        await UnlikeAsync(post, cancellationToken).ConfigureAwait(false);
    }

    public Task UnlikeAsync(string postId, CancellationToken cancellationToken = default) =>
        UnlikeAsync(PostId.Parse(postId), cancellationToken);

    public Task DislikeAsync(Post post, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        _session.EnsureAuthenticated();
        var action = post.Actions.Value.Dislike
            ?? throw new InvalidOperationException("This post does not have a dislike action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task DislikeAsync(PostId postId, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (post.IsDisliked)
            return;

        await DislikeAsync(post, cancellationToken).ConfigureAwait(false);
    }

    public Task DislikeAsync(string postId, CancellationToken cancellationToken = default) =>
        DislikeAsync(PostId.Parse(postId), cancellationToken);

    public Task UndislikeAsync(Post post, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(post);
        _session.EnsureAuthenticated();
        var action = post.Actions.Value.Undislike
            ?? throw new InvalidOperationException("This post does not have an undislike action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task UndislikeAsync(PostId postId, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (!post.IsDisliked)
            return;

        await UndislikeAsync(post, cancellationToken).ConfigureAwait(false);
    }

    public Task UndislikeAsync(string postId, CancellationToken cancellationToken = default) =>
        UndislikeAsync(PostId.Parse(postId), cancellationToken);

    public Task VoteAsync(PollChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        _session.EnsureAuthenticated();
        var action = choice.Actions.Value.Select
            ?? throw new InvalidOperationException("This poll choice does not have a vote action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task VoteAsync(PostId postId, int choiceIndex, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (post.Attachment is not PollPostAttachment poll)
            throw new InvalidOperationException($"Post '{postId.Value}' does not contain a poll.");

        if ((uint)choiceIndex >= (uint)poll.Choices.Count)
            throw new ArgumentOutOfRangeException(nameof(choiceIndex),
                $"Choice index {choiceIndex} is out of range (0..{poll.Choices.Count - 1}).");

        await VoteAsync(poll.Choices[choiceIndex], cancellationToken).ConfigureAwait(false);
    }

    public Task VoteAsync(string postId, int choiceIndex, CancellationToken cancellationToken = default) =>
        VoteAsync(PostId.Parse(postId), choiceIndex, cancellationToken);

    public Task UnvoteAsync(PollChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        _session.EnsureAuthenticated();
        var action = choice.Actions.Value.Deselect
            ?? throw new InvalidOperationException("This poll choice does not have an unvote action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task UnvoteAsync(PostId postId, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (post.Attachment is not PollPostAttachment poll)
            throw new InvalidOperationException($"Post '{postId.Value}' does not contain a poll.");

        var selected = poll.SelectedChoice ?? poll.Choices.FirstOrDefault(static c => c.CanDeselect)
            ?? throw new InvalidOperationException("No selected poll choice is available to unvote.");

        await UnvoteAsync(selected, cancellationToken).ConfigureAwait(false);
    }

    public Task UnvoteAsync(string postId, CancellationToken cancellationToken = default) =>
        UnvoteAsync(PostId.Parse(postId), cancellationToken);

    public Task AnswerQuizAsync(QuizChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choice);
        _session.EnsureAuthenticated();
        var action = choice.Actions.Value.Select
            ?? throw new InvalidOperationException("This quiz choice does not have an answer action.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    public async Task AnswerQuizAsync(PostId postId, int choiceIndex, CancellationToken cancellationToken = default)
    {
        _session.EnsureAuthenticated();
        var post = await GetAsync(postId, cancellationToken).ConfigureAwait(false);
        if (post.Attachment is not QuizPostAttachment quiz)
            throw new InvalidOperationException($"Post '{postId.Value}' does not contain a quiz.");

        if ((uint)choiceIndex >= (uint)quiz.Choices.Count)
            throw new ArgumentOutOfRangeException(nameof(choiceIndex),
                $"Choice index {choiceIndex} is out of range (0..{quiz.Choices.Count - 1}).");

        await AnswerQuizAsync(quiz.Choices[choiceIndex], cancellationToken).ConfigureAwait(false);
    }

    public Task AnswerQuizAsync(string postId, int choiceIndex, CancellationToken cancellationToken = default) =>
        AnswerQuizAsync(PostId.Parse(postId), choiceIndex, cancellationToken);
}
