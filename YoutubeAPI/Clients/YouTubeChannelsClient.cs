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