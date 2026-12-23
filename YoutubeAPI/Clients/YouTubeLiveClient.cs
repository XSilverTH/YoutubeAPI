using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>
///     Provides consumer-side operations for YouTube live streams and premieres:
///     live status &amp; waiting, real-time metadata updates, parsed HLS/DASH live stream manifests,
///     live chat streaming, live chat replay, and sending live chat messages.
/// </summary>
public interface ILiveClient
{
    /// <summary>Gets a fresh, uncached snapshot of a live broadcast's current state and schedule.</summary>
    Task<LiveStatusSnapshot> GetStatusAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets a fresh, uncached snapshot of a live broadcast's current state and schedule.</summary>
    Task<LiveStatusSnapshot> GetStatusAsync(string videoId, CancellationToken cancellationToken = default);

    /// <summary>Polls an upcoming live stream or premiere until it goes live, returning the live status snapshot.</summary>
    Task<LiveStatusSnapshot> WaitUntilLiveAsync(VideoId videoId, WaitUntilLiveOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Polls an upcoming live stream or premiere until it goes live, returning the live status snapshot.</summary>
    Task<LiveStatusSnapshot> WaitUntilLiveAsync(string videoId, WaitUntilLiveOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single real-time metadata snapshot (concurrent viewers, likes, title, live state).</summary>
    Task<LiveMetadataUpdate> GetMetadataUpdateAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Retrieves a single real-time metadata snapshot (concurrent viewers, likes, title, live state).</summary>
    Task<LiveMetadataUpdate> GetMetadataUpdateAsync(string videoId, CancellationToken cancellationToken = default);

    /// <summary>Streams real-time metadata updates (concurrent viewers, likes, title, description) while a broadcast is live.</summary>
    IAsyncEnumerable<LiveMetadataUpdate> WatchMetadataUpdatesAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Streams real-time metadata updates (concurrent viewers, likes, title, description) while a broadcast is live.</summary>
    IAsyncEnumerable<LiveMetadataUpdate> WatchMetadataUpdatesAsync(string videoId, CancellationToken cancellationToken = default);

    /// <summary>Resolves and parses the HLS/DASH live stream manifest into selectable video and audio variants.</summary>
    Task<LiveStreamManifest> GetStreamManifestAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Resolves and parses the HLS/DASH live stream manifest into selectable video and audio variants.</summary>
    Task<LiveStreamManifest> GetStreamManifestAsync(string videoId, CancellationToken cancellationToken = default);

    /// <summary>Fetches and parses an HLS media playlist into its sequence metadata and segment list.</summary>
    Task<LiveMediaPlaylist> GetMediaPlaylistAsync(Uri playlistUrl, string? userAgent = null, CancellationToken cancellationToken = default);

    /// <summary>Connects a live chat or live chat replay session for reading events and sending messages.</summary>
    Task<LiveChatSession> ConnectChatAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Connects a live chat or live chat replay session for reading events and sending messages.</summary>
    Task<LiveChatSession> ConnectChatAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);

    /// <summary>Streams live chat events in real time for an active or upcoming broadcast.</summary>
    IAsyncEnumerable<LiveChatEvent> StreamChatAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat events in real time for an active or upcoming broadcast.</summary>
    IAsyncEnumerable<LiveChatEvent> StreamChatAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat events in real time for an active or upcoming broadcast using the requested chat mode.</summary>
    IAsyncEnumerable<LiveChatEvent> StreamChatAsync(VideoId videoId, LiveChatMode mode, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat events in real time for an active or upcoming broadcast using the requested chat mode.</summary>
    IAsyncEnumerable<LiveChatEvent> StreamChatAsync(string videoId, LiveChatMode mode, CancellationToken cancellationToken = default);

    /// <summary>Streams live chat replay events for a completed live broadcast, optionally seeking to a playback offset.</summary>
    IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat replay events for a completed live broadcast, optionally seeking to a playback offset.</summary>
    IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat replay events for a completed live broadcast starting at <paramref name="startOffset" />.</summary>
    IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(VideoId videoId, TimeSpan? startOffset, LiveChatMode mode = LiveChatMode.TopChat, CancellationToken cancellationToken = default);
    /// <summary>Streams live chat replay events for a completed live broadcast starting at <paramref name="startOffset" />.</summary>
    IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(string videoId, TimeSpan? startOffset, LiveChatMode mode = LiveChatMode.TopChat, CancellationToken cancellationToken = default);

    /// <summary>Sends a text message to an active live broadcast's chat (requires authentication).</summary>
    Task<LiveChatTextMessage?> SendChatMessageAsync(VideoId videoId, string message, CancellationToken cancellationToken = default);
    /// <summary>Sends a text message to an active live broadcast's chat (requires authentication).</summary>
    Task<LiveChatTextMessage?> SendChatMessageAsync(string videoId, string message, CancellationToken cancellationToken = default);
}

/// <summary>
///     Default implementation of <see cref="ILiveClient" /> backed by YouTube InnerTube.
/// </summary>
public sealed class YouTubeLiveClient : ILiveClient
{
    private readonly LiveHandler _handler;

    internal YouTubeLiveClient(LiveHandler handler)
    {
        _handler = handler;
    }

    public Task<LiveStatusSnapshot> GetStatusAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetStatusAsync(videoId, cancellationToken);

    public Task<LiveStatusSnapshot> GetStatusAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetStatusAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<LiveStatusSnapshot> WaitUntilLiveAsync(VideoId videoId, WaitUntilLiveOptions? options = null, CancellationToken cancellationToken = default) =>
        _handler.WaitUntilLiveAsync(videoId, options, cancellationToken);

    public Task<LiveStatusSnapshot> WaitUntilLiveAsync(string videoId, WaitUntilLiveOptions? options = null, CancellationToken cancellationToken = default) =>
        WaitUntilLiveAsync(VideoId.Parse(videoId), options, cancellationToken);

    public Task<LiveMetadataUpdate> GetMetadataUpdateAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetMetadataUpdateAsync(videoId, cancellationToken);

    public Task<LiveMetadataUpdate> GetMetadataUpdateAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetMetadataUpdateAsync(VideoId.Parse(videoId), cancellationToken);

    public IAsyncEnumerable<LiveMetadataUpdate> WatchMetadataUpdatesAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.WatchMetadataUpdatesAsync(videoId, cancellationToken);

    public IAsyncEnumerable<LiveMetadataUpdate> WatchMetadataUpdatesAsync(string videoId, CancellationToken cancellationToken = default) =>
        WatchMetadataUpdatesAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<LiveStreamManifest> GetStreamManifestAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetStreamManifestAsync(videoId, cancellationToken);

    public Task<LiveStreamManifest> GetStreamManifestAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetStreamManifestAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<LiveMediaPlaylist> GetMediaPlaylistAsync(Uri playlistUrl, string? userAgent = null, CancellationToken cancellationToken = default) =>
        _handler.GetMediaPlaylistAsync(playlistUrl, userAgent, cancellationToken);

    public Task<LiveChatSession> ConnectChatAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        _handler.ConnectChatAsync(videoId, options, cancellationToken);

    public Task<LiveChatSession> ConnectChatAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        ConnectChatAsync(VideoId.Parse(videoId), options, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamChatAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        _handler.StreamChatAsync(videoId, options, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamChatAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        StreamChatAsync(VideoId.Parse(videoId), options, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamChatAsync(VideoId videoId, LiveChatMode mode, CancellationToken cancellationToken = default) =>
        StreamChatAsync(videoId, new LiveChatOptions { Mode = mode }, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamChatAsync(string videoId, LiveChatMode mode, CancellationToken cancellationToken = default) =>
        StreamChatAsync(VideoId.Parse(videoId), mode, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(VideoId videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        _handler.GetChatReplayAsync(videoId, options, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(string videoId, LiveChatOptions? options = null, CancellationToken cancellationToken = default) =>
        GetChatReplayAsync(VideoId.Parse(videoId), options, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(VideoId videoId, TimeSpan? startOffset, LiveChatMode mode = LiveChatMode.TopChat, CancellationToken cancellationToken = default) =>
        GetChatReplayAsync(videoId, new LiveChatOptions { StartOffset = startOffset, Mode = mode }, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> GetChatReplayAsync(string videoId, TimeSpan? startOffset, LiveChatMode mode = LiveChatMode.TopChat, CancellationToken cancellationToken = default) =>
        GetChatReplayAsync(VideoId.Parse(videoId), startOffset, mode, cancellationToken);

    public Task<LiveChatTextMessage?> SendChatMessageAsync(VideoId videoId, string message, CancellationToken cancellationToken = default) =>
        _handler.SendChatMessageAsync(videoId, message, cancellationToken);

    public Task<LiveChatTextMessage?> SendChatMessageAsync(string videoId, string message, CancellationToken cancellationToken = default) =>
        SendChatMessageAsync(VideoId.Parse(videoId), message, cancellationToken);
}
