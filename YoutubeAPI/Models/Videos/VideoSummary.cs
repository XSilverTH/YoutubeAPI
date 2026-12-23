using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

/// <summary>Represents a concise summary of a YouTube video.</summary>
public sealed record VideoSummary(
    VideoId Id,
    string Title,
    ChannelSummary Channel,
    TimeSpan? Duration,
    Uri Url,
    IReadOnlyList<Thumbnail> Thumbnails,
    string? PublishedText,
    DateTimeOffset? PublishedAt,
    bool IsShort,
    VideoStatistics Statistics) : IVideo
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets all channels credited on this video (multiple entries for collaborative/multichannel uploads).</summary>
    public IReadOnlyList<ChannelSummary> Channels { get; init; } = [];

    public VideoPlaybackProgress? PlaybackProgress { get; init; }

    /// <summary>Gets the live broadcast state of this video when known from search, channel, or feed metadata.</summary>
    public LiveBroadcastState LiveState { get; init; } = LiveBroadcastState.None;

    /// <summary>Gets the concurrent viewer count when this summary represents an active live stream, or <c>null</c>.</summary>
    public long? ConcurrentViewers { get; init; }

    /// <summary>Gets the scheduled start time when this summary represents an upcoming live stream or premiere, or <c>null</c>.</summary>
    public DateTimeOffset? ScheduledStartTime { get; init; }

    public Task<Video> GetDetailsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetAsync(Id, cancellationToken);

    public Task<StreamManifest> GetStreamManifestAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetStreamManifestAsync(Id, cancellationToken);

    public Task<LiveStreamManifest> GetLiveStreamManifestAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Live.GetStreamManifestAsync(Id, cancellationToken);

    public IAsyncEnumerable<LiveChatEvent> StreamLiveChatAsync(LiveChatMode mode = LiveChatMode.TopChat, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Live.StreamChatAsync(Id, mode, cancellationToken);

    public Task AddToPlaylistAsync(PlaylistId playlistId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(playlistId, Id, cancellationToken);

    public Task AddToPlaylistAsync(string playlistId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(playlistId, Id, cancellationToken);

    public Task AddToWatchLaterAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddToWatchLaterAsync(Id, cancellationToken);

    public Task RemoveFromWatchLaterAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveFromWatchLaterAsync(Id, cancellationToken);

    public Task<IReadOnlyList<YoutubeAPI.Models.Playlists.PlaylistMembership>> GetPlaylistMembershipsAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetMembershipsAsync(Id, cancellationToken);
}
