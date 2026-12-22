namespace YoutubeAPI.Models.Enums;

/// <summary>
///     Represents the authenticated viewer's vote status on a YouTube post.
/// </summary>
public enum PostVoteStatus
{
    /// <summary>The viewer has neither liked nor disliked the post.</summary>
    Indifferent,

    /// <summary>The viewer has liked the post.</summary>
    Like,

    /// <summary>The viewer has disliked the post.</summary>
    Dislike
}
