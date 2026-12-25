using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Clients;

public interface IChannelsClient
{
    Task<Channel> GetAsync(ChannelReference channel, CancellationToken cancellationToken = default);
    Task<Channel> GetAsync(string channel, CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelVideosContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<VideoSummary> GetVideosAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    IAsyncEnumerable<VideoSummary> GetVideosAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelLiveStreamsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<VideoSummary> GetLiveStreamsAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    IAsyncEnumerable<VideoSummary> GetLiveStreamsAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default);
    /// <summary>Gets the channel's currently active live stream, or <c>null</c> if the channel is not currently live.</summary>
    Task<Video?> GetActiveLiveStreamAsync(ChannelReference channel, CancellationToken cancellationToken = default);
    /// <summary>Gets the channel's currently active live stream, or <c>null</c> if the channel is not currently live.</summary>
    Task<Video?> GetActiveLiveStreamAsync(string channel, CancellationToken cancellationToken = default);
    /// <summary>Gets all currently active live streams on the channel (for channels hosting multiple concurrent broadcasts).</summary>
    Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(ChannelReference channel, CancellationToken cancellationToken = default);
    /// <summary>Gets all currently active live streams on the channel (for channels hosting multiple concurrent broadcasts).</summary>
    Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(string channel, CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        string channel, CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelPlaylistsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistSummary> GetPlaylistsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistSummary> GetPlaylistsAsync(
        string channel, CancellationToken cancellationToken = default);
    /// <summary>Gets a page of channels featured on the channel's Home tab.</summary>
    Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        string channel, CancellationToken cancellationToken = default);
    Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        FeaturedChannelsContinuation continuation, CancellationToken cancellationToken = default);
    /// <summary>Enumerates featured channels, fetching additional pages when available.</summary>
    IAsyncEnumerable<ChannelSummary> GetFeaturedChannelsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    IAsyncEnumerable<ChannelSummary> GetFeaturedChannelsAsync(
        string channel, CancellationToken cancellationToken = default);
    Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        string channel, CancellationToken cancellationToken = default);
    Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelPostsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<Post> GetPostsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default);
    IAsyncEnumerable<Post> GetPostsAsync(
        string channel, CancellationToken cancellationToken = default);
    Task SubscribeAsync(ChannelReference channel, CancellationToken cancellationToken = default);
    Task SubscribeAsync(string channel, CancellationToken cancellationToken = default);
    Task UnsubscribeAsync(ChannelReference channel, CancellationToken cancellationToken = default);
    Task UnsubscribeAsync(string channel, CancellationToken cancellationToken = default);
}

/// <summary>Provides operations for querying and managing YouTube channels.</summary>
public sealed class YouTubeChannelsClient : IChannelsClient
{
    private readonly IYouTubeChannelsHandler _handler;
    private readonly IYouTubeAccountHandler _account;

    internal YouTubeChannelsClient(IYouTubeChannelsHandler handler, IYouTubeAccountHandler account)
    {
        _handler = handler;
        _account = account;
    }

    public Task<Channel> GetAsync(ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetAsync(channel, cancellationToken);

    public Task<Channel> GetAsync(string channel, CancellationToken cancellationToken = default) =>
        GetAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        _handler.GetVideosPageAsync(channel, sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        GetVideosPageAsync(new ChannelReference(channel), sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(
        ChannelVideosContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetVideosPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<VideoSummary> GetVideosAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        PageItems.Stream<VideoSummary, ChannelVideosContinuation>(
            token => _handler.GetVideosPageAsync(channel, sort, token),
            (continuation, token) => _handler.GetVideosPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<VideoSummary> GetVideosAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        GetVideosAsync(new ChannelReference(channel), sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        _handler.GetLiveStreamsPageAsync(channel, sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        GetLiveStreamsPageAsync(new ChannelReference(channel), sort, cancellationToken);

    public Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelLiveStreamsContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetLiveStreamsPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<VideoSummary> GetLiveStreamsAsync(
        ChannelReference channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        PageItems.Stream<VideoSummary, ChannelLiveStreamsContinuation>(
            token => _handler.GetLiveStreamsPageAsync(channel, sort, token),
            (continuation, token) => _handler.GetLiveStreamsPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<VideoSummary> GetLiveStreamsAsync(
        string channel, ChannelVideoSort sort = ChannelVideoSort.Newest,
        CancellationToken cancellationToken = default) =>
        GetLiveStreamsAsync(new ChannelReference(channel), sort, cancellationToken);

    public Task<Video?> GetActiveLiveStreamAsync(ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetActiveLiveStreamAsync(channel, cancellationToken);

    public Task<Video?> GetActiveLiveStreamAsync(string channel, CancellationToken cancellationToken = default) =>
        GetActiveLiveStreamAsync(new ChannelReference(channel), cancellationToken);

    public Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetActiveLiveStreamsAsync(channel, cancellationToken);

    public Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(string channel, CancellationToken cancellationToken = default) =>
        GetActiveLiveStreamsAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetPlaylistsPageAsync(channel, cancellationToken);

    public Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetPlaylistsPageAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelPlaylistsContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetPlaylistsPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<PlaylistSummary> GetPlaylistsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        PageItems.Stream<PlaylistSummary, ChannelPlaylistsContinuation>(
            token => _handler.GetPlaylistsPageAsync(channel, token),
            (continuation, token) => _handler.GetPlaylistsPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<PlaylistSummary> GetPlaylistsAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetPlaylistsAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetFeaturedChannelsPageAsync(channel, cancellationToken);

    public Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetFeaturedChannelsPageAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        FeaturedChannelsContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetFeaturedChannelsPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<ChannelSummary> GetFeaturedChannelsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        PageItems.Stream<ChannelSummary, FeaturedChannelsContinuation>(
            token => _handler.GetFeaturedChannelsPageAsync(channel, token),
            (continuation, token) => _handler.GetFeaturedChannelsPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<ChannelSummary> GetFeaturedChannelsAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetFeaturedChannelsAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        _handler.GetPostsPageAsync(channel, cancellationToken);

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetPostsPageAsync(new ChannelReference(channel), cancellationToken);

    public Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(
        ChannelPostsContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetPostsPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<Post> GetPostsAsync(
        ChannelReference channel, CancellationToken cancellationToken = default) =>
        PageItems.Stream<Post, ChannelPostsContinuation>(
            token => _handler.GetPostsPageAsync(channel, token),
            (continuation, token) => _handler.GetPostsPageAsync(continuation, token),
            cancellationToken);

    public IAsyncEnumerable<Post> GetPostsAsync(
        string channel, CancellationToken cancellationToken = default) =>
        GetPostsAsync(new ChannelReference(channel), cancellationToken);

    public Task SubscribeAsync(ChannelReference channel, CancellationToken cancellationToken = default) =>
        _account.SubscribeAsync(channel, cancellationToken);

    public Task SubscribeAsync(string channel, CancellationToken cancellationToken = default) =>
        SubscribeAsync(new ChannelReference(channel), cancellationToken);

    public Task UnsubscribeAsync(ChannelReference channel, CancellationToken cancellationToken = default) =>
        _account.UnsubscribeAsync(channel, cancellationToken);

    public Task UnsubscribeAsync(string channel, CancellationToken cancellationToken = default) =>
        UnsubscribeAsync(new ChannelReference(channel), cancellationToken);
}