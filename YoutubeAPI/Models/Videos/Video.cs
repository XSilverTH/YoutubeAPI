using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

public interface IVideo
{
    VideoId Id { get; }
    string Title { get; }
    YoutubeAPI.Models.Channels.ChannelSummary Channel { get; }
    IReadOnlyList<YoutubeAPI.Models.Channels.ChannelSummary> Channels { get; }
    TimeSpan? Duration { get; }
    Uri Url { get; }
    IReadOnlyList<YoutubeAPI.Models.Common.Thumbnail> Thumbnails { get; }
    string? PublishedText { get; }
    DateTimeOffset? PublishedAt { get; }
    bool IsShort { get; }
    VideoStatistics Statistics { get; }
    VideoPlaybackProgress? PlaybackProgress { get; }
}

/// <summary>Represents full metadata for a YouTube video.</summary>
public sealed record Video(
    VideoId Id,
    string Title,
    YoutubeAPI.Models.Channels.ChannelSummary Channel,
    TimeSpan? Duration,
    Uri Url,
    IReadOnlyList<YoutubeAPI.Models.Common.Thumbnail> Thumbnails,
    string? PublishedText,
    DateTimeOffset? PublishedAt,
    bool IsShort,
    VideoStatistics Statistics,
    string Description,
    IReadOnlyList<string> Keywords,
    DateOnly? UploadDate,
    LiveBroadcastState LiveState) : IVideo
{
    /// <summary>The Hype rank displayed for this video, when present in the watch response.</summary>
    public YoutubeAPI.Models.Hype.HypeBadge? HypeBadge { get; init; }
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets all channels credited on this video (multiple entries for collaborative/multichannel uploads).</summary>
    public IReadOnlyList<YoutubeAPI.Models.Channels.ChannelSummary> Channels { get; init; } = [];

    /// <summary>Gets the authenticated viewer's playback state, or <c>null</c>.</summary>
    public VideoPlaybackProgress? PlaybackProgress { get; init; }

    /// <summary>Gets structured metadata (category, hashtags, games, music) extracted from YouTube, or <c>null</c>.</summary>
    public VideoStructuredMetadata? StructuredMetadata { get; init; }

    /// <summary>Gets chapters extracted from YouTube's player bar or macro-markers panel.</summary>
    public IReadOnlyList<VideoChapter> Chapters { get; init; } = [];

    /// <summary>Gets information cards and the end screen reported by the loaded YouTube responses.</summary>
    public VideoInteractivity Interactivity { get; init; } = VideoInteractivity.Empty;

    /// <summary>Gets YouTube's Most replayed heatmap, if included with this video's metadata.</summary>
    /// <remarks>Reading this property never sends a request. Use <see cref="GetReplayHeatmapAsync"/> to surface watch-data request failures.</remarks>
    public VideoReplayHeatmap? ReplayHeatmap { get; init; }

    [JsonIgnore]
    internal ModelState<bool> HasReplayHeatmapResult { get; init; }

    [JsonIgnore]
    internal ModelState<PlaybackTrackingInfo?> Tracking { get; init; }

    /// <summary>Gets YouTube's Most replayed heatmap, or <c>null</c> if unavailable.</summary>
    /// <remarks>Reuses the metadata result when available. Otherwise requests watch data through the attached client.</remarks>
    public Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ReplayHeatmap is not null || HasReplayHeatmapResult.Value
            ? Task.FromResult(ReplayHeatmap)
            : Owner.RequireClient().Videos.GetReplayHeatmapAsync(Id, cancellationToken);
    }

    public PlaybackTracker CreatePlaybackTracker() =>
        Owner.RequireClient().Videos.CreatePlaybackTracker(this);

    public Task<Transcript> GetTranscriptAsync(TranscriptTrackId trackId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetTranscriptAsync(Id, trackId, cancellationToken);
    public Task<Transcript> GetTranscriptAsync(string trackId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetTranscriptAsync(Id, trackId, cancellationToken);
    public Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetTranscriptTracksAsync(Id, cancellationToken);
    public Task<StreamManifest> GetStreamManifestAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetStreamManifestAsync(Id, cancellationToken);
    /// <summary>Gets YouTube's seek preview metadata without downloading any image sheets.</summary>
    public Task<StoryboardManifest> GetStoryboardManifestAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetStoryboardManifestAsync(Id, cancellationToken);
    public IAsyncEnumerable<CommentThread> GetCommentsAsync(CommentSort sort = CommentSort.Top, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.Comments.GetThreadsAsync(Id, sort, cancellationToken);
    public Task LikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.RateAsync(Id, VideoRating.Like, cancellationToken);
    public Task DislikeAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.RateAsync(Id, VideoRating.Dislike, cancellationToken);
    public Task ClearRatingAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.RateAsync(Id, VideoRating.None, cancellationToken);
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

/// <summary>Represents a structured attribute card such as a game or music track in a video description.</summary>
public sealed record VideoAttributeItem(
    string Title,
    string? Subtitle,
    string? SecondarySubtitle,
    Uri? ImageUrl,
    Uri? TargetUrl,
    bool IsPortrait);

/// <summary>Represents a video chapter with its start timestamp and title.</summary>
public sealed record VideoChapter(TimeSpan Start, string Title);

/// <summary>Represents structured metadata extracted from YouTube's player and watch-next responses.</summary>
public sealed record VideoStructuredMetadata(
    string? Category,
    IReadOnlyList<string> Hashtags,
    IReadOnlyList<VideoAttributeItem> Games,
    IReadOnlyList<VideoAttributeItem> Music,
    bool? IsFamilySafe = null,
    bool? IsUnlisted = null);
