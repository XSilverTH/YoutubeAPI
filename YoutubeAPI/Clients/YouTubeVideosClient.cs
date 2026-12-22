using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Clients;

/// <summary>Provides video metadata, streams, storyboards, playback, transcript, comment, and rating operations.</summary>
public interface IVideosClient
{
    ICommentsClient Comments { get; }
    PlaybackTracker CreatePlaybackTracker(Video video);
    Task<Video> GetAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task<Video> GetAsync(string videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets YouTube's Most replayed heatmap, or <c>null</c> if no usable data was supplied.</summary>
    /// <remarks>A failed request throws rather than returning <c>null</c>.</remarks>
    async Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        (await GetAsync(videoId, cancellationToken).ConfigureAwait(false)).ReplayHeatmap;
    /// <summary>Gets YouTube's Most replayed heatmap for a video ID or URL, or <c>null</c> if unavailable.</summary>
    Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetReplayHeatmapAsync(VideoId.Parse(videoId), cancellationToken);
    Task<StreamManifest> GetStreamManifestAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Resolves streams, optionally opting out of the client's experimental fast-startup setting for this request.</summary>
    Task<StreamManifest> GetStreamManifestAsync(VideoId videoId, bool enableExperimentalFastStartup, CancellationToken cancellationToken) =>
        GetStreamManifestAsync(videoId, cancellationToken);
    Task<StreamManifest> GetStreamManifestAsync(string videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets YouTube's seek preview metadata without downloading any image sheets.</summary>
    Task<StoryboardManifest> GetStoryboardManifestAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets YouTube's seek preview metadata for a video ID or supported URL.</summary>
    Task<StoryboardManifest> GetStoryboardManifestAsync(string videoId, CancellationToken cancellationToken = default);
    Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(string videoId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(string videoId, CancellationToken cancellationToken = default);
    Task<Transcript> GetTranscriptAsync(VideoId videoId, TranscriptTrackId trackId, CancellationToken cancellationToken = default);
    Task<Transcript> GetTranscriptAsync(VideoId videoId, string trackId, CancellationToken cancellationToken = default);
    Task<Transcript> GetTranscriptAsync(string videoId, TranscriptTrackId trackId, CancellationToken cancellationToken = default);
    Task<Transcript> GetTranscriptAsync(string videoId, string trackId, CancellationToken cancellationToken = default);
    Task<VideoRating> GetRatingAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task<VideoRating> GetRatingAsync(string videoId, CancellationToken cancellationToken = default);
    Task RateAsync(VideoId videoId, VideoRating rating, CancellationToken cancellationToken = default);
    Task RateAsync(string videoId, VideoRating rating, CancellationToken cancellationToken = default);
}

/// <summary>Provides access to YouTube video metadata, streams, playback state, details, and transcript operations.</summary>
public sealed class YouTubeVideosClient : IVideosClient
{
    private readonly IYouTubeVideosHandler _handler;
    private readonly IYouTubeRatingsHandler _ratings;
    private readonly InnerTubeSession _session;

    internal YouTubeVideosClient(IYouTubeVideosHandler handler, IYouTubeRatingsHandler ratings, ICommentsClient comments, InnerTubeSession session)
    {
        _handler = handler;
        _ratings = ratings;
        _session = session;
        Comments = comments;
    }

    public PlaybackTracker CreatePlaybackTracker(Video video)
    {
        ArgumentNullException.ThrowIfNull(video);
        _session.ThrowIfDisposed();
        return new PlaybackTracker(_session, video);
    }

    public ICommentsClient Comments { get; }

    public Task<Video> GetAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetAsync(videoId, cancellationToken);
    public Task<Video> GetAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetAsync(VideoId.Parse(videoId), cancellationToken);

    /// <inheritdoc />
    public Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetReplayHeatmapAsync(videoId, cancellationToken);
    /// <inheritdoc />
    public Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetReplayHeatmapAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<StreamManifest> GetStreamManifestAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        GetStreamManifestAsync(videoId, true, cancellationToken);
    public Task<StreamManifest> GetStreamManifestAsync(VideoId videoId, bool enableExperimentalFastStartup, CancellationToken cancellationToken) =>
        _handler.GetStreamManifestAsync(videoId, enableExperimentalFastStartup, cancellationToken);
    public Task<StreamManifest> GetStreamManifestAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetStreamManifestAsync(VideoId.Parse(videoId), cancellationToken);

    /// <inheritdoc />
    public Task<StoryboardManifest> GetStoryboardManifestAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetStoryboardManifestAsync(videoId, cancellationToken);

    /// <inheritdoc />
    public Task<StoryboardManifest> GetStoryboardManifestAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetStoryboardManifestAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetPlaybackProgressAsync(videoId, cancellationToken);
    public Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetPlaybackProgressAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetTranscriptTracksAsync(videoId, cancellationToken);
    public Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetTranscriptTracksAsync(VideoId.Parse(videoId), cancellationToken);

    public Task<Transcript> GetTranscriptAsync(VideoId videoId, TranscriptTrackId trackId, CancellationToken cancellationToken = default) =>
        _handler.GetTranscriptAsync(videoId, trackId, cancellationToken);
    public Task<Transcript> GetTranscriptAsync(VideoId videoId, string trackId, CancellationToken cancellationToken = default) =>
        GetTranscriptAsync(videoId, TranscriptTrackId.Parse(trackId), cancellationToken);
    public Task<Transcript> GetTranscriptAsync(string videoId, TranscriptTrackId trackId, CancellationToken cancellationToken = default) =>
        GetTranscriptAsync(VideoId.Parse(videoId), trackId, cancellationToken);
    public Task<Transcript> GetTranscriptAsync(string videoId, string trackId, CancellationToken cancellationToken = default) =>
        GetTranscriptAsync(VideoId.Parse(videoId), TranscriptTrackId.Parse(trackId), cancellationToken);

    public Task<VideoRating> GetRatingAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _ratings.GetAsync(videoId, cancellationToken);
    public Task<VideoRating> GetRatingAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetRatingAsync(VideoId.Parse(videoId), cancellationToken);

    public Task RateAsync(VideoId videoId, VideoRating rating, CancellationToken cancellationToken = default) =>
        _ratings.SetAsync(videoId, rating, cancellationToken);
    public Task RateAsync(string videoId, VideoRating rating, CancellationToken cancellationToken = default) =>
        RateAsync(VideoId.Parse(videoId), rating, cancellationToken);
}