using YoutubeAPI.Clients;
using YoutubeAPI.Downloads;
using YoutubeAPI.Infrastructure;

namespace YoutubeAPI;

/// <summary>
///     The primary client entry point for interacting with YouTube data and account services.
/// </summary>
public interface IYouTubeClient : IDisposable
{
    IVideosClient Videos { get; }
    IChannelsClient Channels { get; }
    IPlaylistsClient Playlists { get; }
    IPostsClient Posts { get; }
    ILiveClient Live { get; }
    ISearchClient Search { get; }
    IAccountClient Account { get; }
    IDownloadsClient Downloads { get; }

    /// <summary>
    ///     Pre-warms InnerTube bootstrap metadata, network connections, player script, and cipher evaluation
    ///     in the background so subsequent media resolution requests start with minimal latency.
    /// </summary>
    Task WarmupAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>
///     The primary client entry point for interacting with YouTube data and account services.
/// </summary>
public sealed class YouTubeClient : IYouTubeClient
{
    private readonly InnerTubeSession _session;
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="YouTubeClient" /> class with optional configuration.
    /// </summary>
    /// <param name="options">Optional client configuration settings.</param>
    public YouTubeClient(YouTubeClientOptions? options = null)
        : this(new InnerTubeSession(options))
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="YouTubeClient" /> class using the supplied HTTP transport.
    /// </summary>
    /// <param name="httpClient">The HTTP client used to send requests.</param>
    /// <param name="options">Optional client configuration settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="httpClient" /> is <see langword="null" />.</exception>
    public YouTubeClient(HttpClient httpClient, YouTubeClientOptions? options = null)
        : this(new InnerTubeSession(options, httpClient ?? throw new ArgumentNullException(nameof(httpClient))))
    {
    }

    private YouTubeClient(InnerTubeSession session)
    {
        _session = session;
        _session.Owner = this;

        var videosHandler = new VideosHandler(_session);
        var searchHandler = new SearchHandler(_session);
        var suggestionsHandler = new SuggestionsHandler(_session);
        var postsHandler = new PostsHandler(_session);
        var channelsHandler = new ChannelsHandler(_session, postsHandler, videosHandler);
        var playlistsHandler = new PlaylistsHandler(_session);
        var commentsHandler = new CommentsHandler(_session);
        var feedsHandler = new FeedsHandler(_session);
        var accountHandler = new AccountHandler(_session);
        var notificationsHandler = new NotificationsHandler(_session);
        var ratingsHandler = new RatingsHandler(_session);
        var liveChatHandler = new LiveChatHandler(_session);
        var liveHandler = new LiveHandler(_session, liveChatHandler);

        var commentsClient = new YouTubeCommentsClient(commentsHandler);
        var notificationsClient = new YouTubeNotificationsClient(notificationsHandler, _session);
        Videos = new YouTubeVideosClient(videosHandler, ratingsHandler, commentsClient, _session);
        Search = new YouTubeSearchClient(searchHandler, suggestionsHandler);
        Channels = new YouTubeChannelsClient(channelsHandler, accountHandler);
        Playlists = new YouTubePlaylistsClient(playlistsHandler);
        Posts = new YouTubePostsClient(postsHandler, commentsClient, _session);
        Live = new YouTubeLiveClient(liveHandler);
        Hype = new YouTubeHypeClient(_session);
        Account = new YouTubeAccountClient(accountHandler, feedsHandler, notificationsClient);
        Downloads = new YouTubeDownloadsClient(this, _session);
    }

    /// <summary>
    ///     Gets the video metadata and transcript operations client.
    /// </summary>
    public IVideosClient Videos { get; }

    /// <summary>
    ///     Gets the search operations client.
    /// </summary>
    public ISearchClient Search { get; }

    /// <summary>
    ///     Gets the channel metadata and tabs operations client.
    /// </summary>
    public IChannelsClient Channels { get; }

    /// <summary>
    ///     Gets the playlist operations client.
    /// </summary>
    public IPlaylistsClient Playlists { get; }

    /// <summary>
    ///     Gets the channel posts operations client.
    /// </summary>
    public IPostsClient Posts { get; }

    /// <summary>
    ///     Gets the live streaming, live chat, live chat replay, and real-time updates client.
    /// </summary>
    public ILiveClient Live { get; }

    /// <summary>Gets the Hype leaderboard and free Hype operations client.</summary>
    public IHypeClient Hype { get; }

    /// <summary>
    ///     Gets the account management operations client.
    /// </summary>
    public IAccountClient Account { get; }

    /// <summary>Gets the video and playlist download operations client.</summary>
    public IDownloadsClient Downloads { get; }

    /// <summary>
    ///     Pre-warms InnerTube bootstrap metadata, network connections, player script, and cipher evaluation
    ///     so subsequent video playback or download resolution starts with minimal latency.
    /// </summary>
    public Task WarmupAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _session.WarmupAsync(cancellationToken);
    }


    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }


    /// <summary>
    ///     Releases all managed and unmanaged resources held by this <see cref="YouTubeClient" />.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _session.Dispose();
    }
}