using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Models.Account;

/// <summary>
///     Represents the destination opened when a user clicks a YouTube notification.
///     Inspect its concrete type to navigate directly without parsing YouTube URLs.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(VideoNotificationTarget), "video")]
[JsonDerivedType(typeof(PostNotificationTarget), "post")]
[JsonDerivedType(typeof(ChannelNotificationTarget), "channel")]
[JsonDerivedType(typeof(PlaylistNotificationTarget), "playlist")]
[JsonDerivedType(typeof(UrlNotificationTarget), "url")]
public abstract record NotificationTarget
{
    private protected NotificationTarget()
    {
    }

    /// <summary>
    ///     Gets the canonical YouTube or web URL for this destination, when available.
    /// </summary>
    public Uri? Url { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }
}

/// <summary>
///     A notification pointing to a YouTube video (such as a new upload, livestream, premiere, or comment on a video).
/// </summary>
/// <param name="VideoId">The target video identifier.</param>
/// <param name="Start">Optional playback start offset, if supplied.</param>
/// <param name="LinkedCommentId">The highlighted comment identifier when this notification is about a comment or reply.</param>
public sealed record VideoNotificationTarget(
    VideoId VideoId,
    TimeSpan? Start = null,
    CommentId? LinkedCommentId = null) : NotificationTarget
{
    /// <summary>
    ///     Loads the target video using the client that fetched the notification.
    /// </summary>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetAsync(VideoId, cancellationToken);
}

/// <summary>
///     A notification pointing to a YouTube channel post (or a comment on a post).
/// </summary>
/// <param name="PostId">The target post identifier.</param>
/// <param name="LinkedCommentId">The highlighted comment identifier when this notification is about a post comment or reply.</param>
public sealed record PostNotificationTarget(
    PostId PostId,
    CommentId? LinkedCommentId = null) : NotificationTarget
{
    /// <summary>
    ///     Loads the target post using the client that fetched the notification.
    /// </summary>
    public Task<Post> GetPostAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Posts.GetAsync(PostId, cancellationToken);
}

/// <summary>
///     A notification pointing to a YouTube channel.
/// </summary>
/// <param name="ChannelId">The target channel identifier.</param>
public sealed record ChannelNotificationTarget(ChannelId ChannelId) : NotificationTarget
{
    /// <summary>
    ///     Loads the target channel using the client that fetched the notification.
    /// </summary>
    public Task<Channel> GetChannelAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetAsync(ChannelReference.FromId(ChannelId), cancellationToken);
}

/// <summary>
///     A notification pointing to a YouTube playlist.
/// </summary>
/// <param name="PlaylistId">The target playlist identifier.</param>
/// <param name="EntryVideoId">Optional video within the playlist that the notification opens at.</param>
public sealed record PlaylistNotificationTarget(
    PlaylistId PlaylistId,
    VideoId? EntryVideoId = null) : NotificationTarget
{
    /// <summary>
    ///     Loads the target playlist using the client that fetched the notification.
    /// </summary>
    public Task<Playlist> GetPlaylistAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetAsync(PlaylistId, cancellationToken);
}

/// <summary>
///     A notification pointing to a YouTube page or external URL that does not map to a specific video, post, channel, or playlist.
/// </summary>
public sealed record UrlNotificationTarget : NotificationTarget
{
    public UrlNotificationTarget(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        Url = url;
    }
}
