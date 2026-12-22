using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Models.Posts;

/// <summary>
///     Abstract base record representing an attachment embedded inside a YouTube post.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ImagePostAttachment), "image")]
[JsonDerivedType(typeof(MultiImagePostAttachment), "multi_image")]
[JsonDerivedType(typeof(PollPostAttachment), "poll")]
[JsonDerivedType(typeof(QuizPostAttachment), "quiz")]
[JsonDerivedType(typeof(VideoPostAttachment), "video")]
[JsonDerivedType(typeof(PlaylistPostAttachment), "playlist")]
[JsonDerivedType(typeof(SharedPostAttachment), "shared_post")]
[JsonDerivedType(typeof(UnknownPostAttachment), "unknown")]
public abstract record PostAttachment
{
    private protected PostAttachment()
    {
    }
}

/// <summary>
///     A single image or animated GIF attached to a post, with available resolution variants.
/// </summary>
public sealed record ImagePostAttachment(IReadOnlyList<Thumbnail> Images) : PostAttachment;

/// <summary>
///     A gallery of multiple images attached to a post, where each entry holds the resolution variants for one image.
/// </summary>
public sealed record MultiImagePostAttachment(IReadOnlyList<IReadOnlyList<Thumbnail>> Images) : PostAttachment;

/// <summary>
///     Represents a single option in a YouTube post poll.
/// </summary>
public sealed record PollChoice(
    int Index,
    string Text,
    IReadOnlyList<Thumbnail> Images,
    bool IsSelected,
    double? VoteRatio,
    string? VotePercentage,
    bool CanSelect = false,
    bool CanDeselect = false)
{
    [JsonIgnore]
    internal ModelState<PollChoiceActions> Actions { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal PollChoice(
        int index,
        string text,
        IReadOnlyList<Thumbnail> images,
        bool isSelected,
        double? voteRatio,
        string? votePercentage,
        PollChoiceActions actions)
        : this(
            index,
            text,
            images,
            isSelected,
            voteRatio,
            votePercentage,
            !string.IsNullOrWhiteSpace(actions.Select),
            !string.IsNullOrWhiteSpace(actions.Deselect))
    {
        Actions = new ModelState<PollChoiceActions>(actions);
    }

    /// <summary>
    ///     Casts the viewer's vote for this poll choice. Requires authentication.
    /// </summary>
    public Task VoteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.VoteAsync(this, cancellationToken);

    /// <summary>
    ///     Retracts the viewer's vote from this poll choice. Requires authentication.
    /// </summary>
    public Task UnvoteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.UnvoteAsync(this, cancellationToken);
}

/// <summary>
///     A text or image poll attached to a post.
/// </summary>
public sealed record PollPostAttachment(
    bool IsImagePoll,
    long? TotalVotes,
    string? TotalVotesText,
    IReadOnlyList<PollChoice> Choices) : PostAttachment
{
    /// <summary>
    ///     Gets whether the current session can vote or retract a vote on this poll.
    /// </summary>
    public bool CanVote => Choices.Any(static c => c.CanSelect || c.CanDeselect);

    /// <summary>
    ///     Gets the currently selected poll choice, if any.
    /// </summary>
    [JsonIgnore]
    public PollChoice? SelectedChoice => Choices.FirstOrDefault(static c => c.IsSelected);

    /// <summary>
    ///     Votes for the poll option at the zero-based <paramref name="choiceIndex" />. Requires authentication.
    /// </summary>
    public Task VoteAsync(int choiceIndex, CancellationToken cancellationToken = default)
    {
        if ((uint)choiceIndex >= (uint)Choices.Count)
            throw new ArgumentOutOfRangeException(nameof(choiceIndex),
                $"Choice index {choiceIndex} is out of range (0..{Choices.Count - 1}).");

        return Choices[choiceIndex].VoteAsync(cancellationToken);
    }

    /// <summary>
    ///     Retracts the viewer's current vote from this poll. Requires authentication.
    /// </summary>
    public Task UnvoteAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedChoice ?? Choices.FirstOrDefault(static c => c.CanDeselect)
            ?? throw new InvalidOperationException("No selected poll choice is available to unvote.");

        return selected.UnvoteAsync(cancellationToken);
    }
}

/// <summary>
///     Represents a single option in a YouTube post trivia quiz.
/// </summary>
public sealed record QuizChoice(
    int Index,
    string Text,
    bool? IsCorrect,
    string? Explanation,
    bool IsSelected,
    double? VoteRatio,
    string? VotePercentage,
    bool CanSelect = false)
{
    [JsonIgnore]
    internal ModelState<PollChoiceActions> Actions { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal QuizChoice(
        int index,
        string text,
        bool? isCorrect,
        string? explanation,
        bool isSelected,
        double? voteRatio,
        string? votePercentage,
        PollChoiceActions actions)
        : this(
            index,
            text,
            isCorrect,
            explanation,
            isSelected,
            voteRatio,
            votePercentage,
            !string.IsNullOrWhiteSpace(actions.Select))
    {
        Actions = new ModelState<PollChoiceActions>(actions);
    }

    /// <summary>
    ///     Submits this choice as the viewer's answer to the quiz. Requires authentication.
    /// </summary>
    public Task AnswerAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.AnswerQuizAsync(this, cancellationToken);
}

/// <summary>
///     A trivia quiz attached to a post.
/// </summary>
public sealed record QuizPostAttachment(
    long? TotalVotes,
    string? TotalVotesText,
    IReadOnlyList<QuizChoice> Choices) : PostAttachment
{
    /// <summary>
    ///     Gets whether the current session can submit an answer to this quiz.
    /// </summary>
    public bool CanVote => Choices.Any(static c => c.CanSelect);

    /// <summary>
    ///     Gets the choice selected by the viewer, if any.
    /// </summary>
    [JsonIgnore]
    public QuizChoice? SelectedChoice => Choices.FirstOrDefault(static c => c.IsSelected);

    /// <summary>
    ///     Gets the correct quiz choice when disclosed by YouTube, or <c>null</c>.
    /// </summary>
    [JsonIgnore]
    public QuizChoice? CorrectChoice => Choices.FirstOrDefault(static c => c.IsCorrect == true);

    /// <summary>
    ///     Submits the quiz option at the zero-based <paramref name="choiceIndex" />. Requires authentication.
    /// </summary>
    public Task AnswerAsync(int choiceIndex, CancellationToken cancellationToken = default)
    {
        if ((uint)choiceIndex >= (uint)Choices.Count)
            throw new ArgumentOutOfRangeException(nameof(choiceIndex),
                $"Choice index {choiceIndex} is out of range (0..{Choices.Count - 1}).");

        return Choices[choiceIndex].AnswerAsync(cancellationToken);
    }
}

/// <summary>
///     An embedded YouTube video, Short, live stream, or premiere attached to a post.
/// </summary>
public sealed record VideoPostAttachment(VideoSummary Video) : PostAttachment;

/// <summary>
///     An embedded YouTube playlist attached to a post.
/// </summary>
public sealed record PlaylistPostAttachment(PlaylistSummary Playlist) : PostAttachment;

/// <summary>
///     A reposted or quote-shared original post.
/// </summary>
public sealed record SharedPostAttachment(Post OriginalPost) : PostAttachment;

/// <summary>
///     An attachment whose type is not yet recognized by this version of the library.
/// </summary>
public sealed record UnknownPostAttachment(string RendererName) : PostAttachment;

internal readonly record struct PollChoiceActions(string? Select, string? Deselect);
