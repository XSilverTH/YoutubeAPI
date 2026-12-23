using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;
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
    /// <summary>
    ///     Gets all suggestions associated with a video: autoplay candidate, creator end screen,
    ///     creator information cards, featured promotions, post-video suggestions, sidebar recommendations,
    ///     and any Short-linked related video.
    /// </summary>
    Task<VideoSuggestions> GetSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets all suggestions associated with a video ID or supported URL.</summary>
    Task<VideoSuggestions> GetSuggestionsAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetSuggestionsAsync(VideoId.Parse(videoId), cancellationToken);
    /// <summary>Gets the autoplay ("Up next") candidate for a video, or <c>null</c> if unavailable.</summary>
    Task<AutoplaySuggestion?> GetAutoplayAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets the autoplay ("Up next") candidate for a video ID or supported URL, or <c>null</c> if unavailable.</summary>
    Task<AutoplaySuggestion?> GetAutoplayAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetAutoplayAsync(VideoId.Parse(videoId), cancellationToken);
    /// <summary>Gets the post-video suggestions shown inside the player after playback finishes, or <c>null</c> if unavailable.</summary>
    Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets the post-video suggestions for a video ID or supported URL, or <c>null</c> if unavailable.</summary>
    Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetAfterVideoSuggestionsAsync(VideoId.Parse(videoId), cancellationToken);
    /// <summary>Gets the first page of sidebar suggestions for a video.</summary>
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Gets the first page of sidebar suggestions for a video ID or supported URL.</summary>
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        string videoId, CancellationToken cancellationToken = default) =>
        GetRelatedPageAsync(VideoId.Parse(videoId), cancellationToken);
    /// <summary>Gets the first page of sidebar suggestions using one of the video's available topic/category filters.</summary>
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionFilter filter, CancellationToken cancellationToken = default);
    /// <summary>Gets the next page of sidebar suggestions using a continuation token.</summary>
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionsContinuation continuation, CancellationToken cancellationToken = default);
    /// <summary>Streams sidebar suggestions for a video across pages.</summary>
    IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        VideoId videoId, CancellationToken cancellationToken = default);
    /// <summary>Streams sidebar suggestions for a video ID or supported URL across pages.</summary>
    IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        string videoId, CancellationToken cancellationToken = default) =>
        GetRelatedAsync(VideoId.Parse(videoId), cancellationToken);
    /// <summary>Streams sidebar suggestions across pages using one of the video's available topic/category filters.</summary>
    IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        RelatedSuggestionFilter filter, CancellationToken cancellationToken = default);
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
    public Task<VideoSuggestions> GetSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetSuggestionsAsync(videoId, cancellationToken);
    /// <inheritdoc />
    public Task<VideoSuggestions> GetSuggestionsAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetSuggestionsAsync(VideoId.Parse(videoId), cancellationToken);

    /// <inheritdoc />
    public Task<AutoplaySuggestion?> GetAutoplayAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetAutoplayAsync(videoId, cancellationToken);
    /// <inheritdoc />
    public Task<AutoplaySuggestion?> GetAutoplayAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetAutoplayAsync(VideoId.Parse(videoId), cancellationToken);

    /// <inheritdoc />
    public Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetAfterVideoSuggestionsAsync(videoId, cancellationToken);
    /// <inheritdoc />
    public Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(string videoId, CancellationToken cancellationToken = default) =>
        GetAfterVideoSuggestionsAsync(VideoId.Parse(videoId), cancellationToken);

    /// <inheritdoc />
    public Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.GetRelatedPageAsync(videoId, cancellationToken);
    /// <inheritdoc />
    public Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        string videoId, CancellationToken cancellationToken = default) =>
        GetRelatedPageAsync(VideoId.Parse(videoId), cancellationToken);
    /// <inheritdoc />
    public Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionFilter filter, CancellationToken cancellationToken = default) =>
        _handler.GetRelatedPageAsync(filter, cancellationToken);
    /// <inheritdoc />
    public Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(
        RelatedSuggestionsContinuation continuation, CancellationToken cancellationToken = default) =>
        _handler.GetRelatedPageAsync(continuation, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        VideoId videoId, CancellationToken cancellationToken = default) =>
        PageItems.Stream(
            ct => GetRelatedPageAsync(videoId, ct),
            GetRelatedPageAsync,
            cancellationToken);
    /// <inheritdoc />
    public IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        string videoId, CancellationToken cancellationToken = default) =>
        GetRelatedAsync(VideoId.Parse(videoId), cancellationToken);
    /// <inheritdoc />
    public IAsyncEnumerable<VideoSuggestionItem> GetRelatedAsync(
        RelatedSuggestionFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return PageItems.Stream(
            ct => GetRelatedPageAsync(filter, ct),
            GetRelatedPageAsync,
            cancellationToken);
    }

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