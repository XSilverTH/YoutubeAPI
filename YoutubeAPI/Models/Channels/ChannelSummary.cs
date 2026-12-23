using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Models.Channels;

public interface IChannel
{
    ChannelId Id { get; }
    string Title { get; }
    string? Handle { get; }
    Uri Url { get; }
    IReadOnlyList<Thumbnail> Thumbnails { get; }
    bool IsVerified { get; }
    long? SubscriberCount { get; }
}

/// <summary>
///     Represents a concise summary of a YouTube channel.
/// </summary>
/// <param name="Id">The unique channel identifier.</param>
/// <param name="Title">The title/name of the channel.</param>
/// <param name="Handle">The channel handle (e.g. "@username"), or <c>null</c> if not set.</param>
/// <param name="Url">The canonical URL to the channel page.</param>
/// <param name="Thumbnails">The available channel avatars/thumbnails.</param>
/// <param name="IsVerified">Whether the channel has a verification badge.</param>
/// <param name="SubscriberCount">The approximate subscriber count, or <c>null</c> if hidden.</param>
public sealed record ChannelSummary(
    ChannelId Id,
    string Title,
    string? Handle,
    Uri Url,
    IReadOnlyList<Thumbnail> Thumbnails,
    bool IsVerified,
    long? SubscriberCount) : IChannel
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    public IAsyncEnumerable<VideoSummary> GetVideosAsync(
        ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetVideosAsync(ChannelReference.FromId(Id), sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetLiveStreamsPageAsync(ChannelReference.FromId(Id), sort, cancellationToken);

    public IAsyncEnumerable<VideoSummary> GetLiveStreamsAsync(
        ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetLiveStreamsAsync(ChannelReference.FromId(Id), sort, cancellationToken);

    public Task<Video?> GetActiveLiveStreamAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetActiveLiveStreamAsync(ChannelReference.FromId(Id), cancellationToken);

    public Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetActiveLiveStreamsAsync(ChannelReference.FromId(Id), cancellationToken);

    public IAsyncEnumerable<PlaylistSummary> GetPlaylistsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetPlaylistsAsync(ChannelReference.FromId(Id), cancellationToken);

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetPostsPageAsync(ChannelReference.FromId(Id), cancellationToken);

    public IAsyncEnumerable<Post> GetPostsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetPostsAsync(ChannelReference.FromId(Id), cancellationToken);

    public Task SubscribeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.SubscribeAsync(ChannelReference.FromId(Id), cancellationToken);

    public Task UnsubscribeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.UnsubscribeAsync(ChannelReference.FromId(Id), cancellationToken);
}