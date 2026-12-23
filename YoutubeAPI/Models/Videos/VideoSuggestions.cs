using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

/// <summary>
///     All suggestion surfaces associated with a YouTube video: the autoplay candidate, creator end screen,
///     creator information cards, featured creator promotions, post-video suggestions, sidebar recommendations
///     (with optional topic filters and pagination), and any creator-linked related video on a Short.
/// </summary>
public sealed record VideoSuggestions
{
    internal static VideoSuggestions Empty(VideoId videoId) => new() { VideoId = videoId };

    /// <summary>Gets the source video these suggestions belong to.</summary>
    public VideoId VideoId { get; init; }

    /// <summary>
    ///     Gets the candidate queued to play automatically when this video finishes ("Up next" / autoplay),
    ///     or <c>null</c> if YouTube did not supply one.
    /// </summary>
    public AutoplaySuggestion? Autoplay { get; init; }

    /// <summary>
    ///     Gets the creator-placed timed end screen overlays shown near the end of playback,
    ///     or <c>null</c> if none were returned.
    /// </summary>
    public VideoEndScreen? EndScreen { get; init; }

    /// <summary>
    ///     Gets the creator-placed information cards shown in the top-right corner during playback,
    ///     or <c>null</c> if none were returned.
    /// </summary>
    public VideoCards? Cards { get; init; }

    /// <summary>
    ///     Gets creator-configured in-video featured promotions (such as a featured video, playlist, or channel watermark).
    /// </summary>
    public IReadOnlyList<FeaturedPromotion> FeaturedPromotions { get; init; } = [];

    /// <summary>
    ///     Gets the videos and playlists suggested inside the player after playback finishes ("You may also like..."),
    ///     or <c>null</c> if none were returned.
    /// </summary>
    public PostVideoSuggestions? AfterVideo { get; init; }

    /// <summary>
    ///     Gets the sidebar ("Watch next") suggestions, including topic/category filters and pagination state.
    /// </summary>
    public SidebarSuggestions Sidebar { get; init; } = SidebarSuggestions.Empty;

    /// <summary>
    ///     Gets a creator-linked related video attached to a YouTube Short, or <c>null</c> if none was supplied.
    /// </summary>
    public RelatedVideoLink? LinkedVideo { get; init; }

    /// <summary>
    ///     Returns all timed creator suggestions active at the specified playback position
    ///     (active cards, scheduled card teasers, end-screen elements, and featured promotions).
    /// </summary>
    public VideoSuggestionsAtTime GetActiveAt(TimeSpan position) => new(
        position,
        Cards is null ? [] : Cards.GetActiveCards(position).ToArray(),
        Cards is null ? [] : Cards.GetScheduledTeasers(position).ToArray(),
        EndScreen is null ? [] : EndScreen.GetActiveElements(position).ToArray(),
        FeaturedPromotions.Count == 0 ? [] : FeaturedPromotions.Where(p => p.IsActiveAt(position)).ToArray());

    /// <summary>
    ///     Streams sidebar suggestions starting from the already-loaded items and automatically fetching additional pages.
    /// </summary>
    public IAsyncEnumerable<VideoSuggestionItem> GetSidebarAsync(CancellationToken cancellationToken = default) =>
        Sidebar.GetAllAsync(cancellationToken);
}

/// <summary>
///     The timed creator suggestions active at a specific playback position within a video.
/// </summary>
public sealed record VideoSuggestionsAtTime(
    TimeSpan Position,
    IReadOnlyList<VideoCard> ActiveCards,
    IReadOnlyList<VideoCard> ScheduledTeasers,
    IReadOnlyList<EndScreenElement> EndScreenElements,
    IReadOnlyList<FeaturedPromotion> FeaturedPromotions)
{
    /// <summary>Whether any timed card, teaser, end-screen element, or featured promotion is active at <see cref="Position" />.</summary>
    [JsonIgnore]
    public bool HasAny =>
        ActiveCards.Count > 0 ||
        ScheduledTeasers.Count > 0 ||
        EndScreenElements.Count > 0 ||
        FeaturedPromotions.Count > 0;
}

/// <summary>
///     The video queued to automatically play next after the current video finishes ("Up next" / autoplay).
/// </summary>
/// <param name="Video">Summary metadata for the autoplay candidate video.</param>
/// <param name="Countdown">Standard autoplay countdown duration, or <c>null</c> if unreported.</param>
/// <param name="FullscreenCountdown">Fullscreen autoplay countdown duration, or <c>null</c> if unreported.</param>
public sealed record AutoplaySuggestion(
    VideoSummary Video,
    TimeSpan? Countdown,
    TimeSpan? FullscreenCountdown)
{
    /// <summary>The label displayed above the autoplay candidate (for example, "Up next"), if supplied.</summary>
    public string? Label { get; init; }

    /// <summary>The playlist or Mix identifier if autoplay continues inside a playlist, or <c>null</c>.</summary>
    public PlaylistId? PlaylistId { get; init; }

    /// <summary>The zero-based playlist index if autoplay continues inside a playlist, or <c>null</c>.</summary>
    public int? PlaylistIndex { get; init; }

    /// <summary>The starting playback offset for the autoplay video, if specified.</summary>
    public TimeSpan? StartOffset { get; init; }

    /// <summary>Whether YouTube prefers an immediate redirect over a countdown, if supplied.</summary>
    public bool? PreferImmediateTransition { get; init; }

    /// <summary>Whether autoplay was reported as enabled in the player controls, or <c>null</c> if unreported.</summary>
    public bool? IsEnabled { get; init; }

    /// <summary>Loads full metadata for the autoplay candidate video.</summary>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Video.GetDetailsAsync(cancellationToken);

    /// <summary>Loads suggestions for the autoplay candidate video.</summary>
    public Task<VideoSuggestions> GetNextSuggestionsAsync(CancellationToken cancellationToken = default) =>
        Video.GetSuggestionsAsync(cancellationToken);
}

/// <summary>
///     The videos and playlists suggested inside the player after playback finishes ("You may also like...").
/// </summary>
public sealed record PostVideoSuggestions(
    string? Title,
    IReadOnlyList<VideoSuggestionItem> Items)
{
    /// <summary>Enumerates only the suggested videos in response order.</summary>
    [JsonIgnore]
    public IEnumerable<VideoSummary> Videos => Items.OfType<SuggestedVideo>().Select(static item => item.Video);

    /// <summary>Enumerates only the suggested playlists and mixes in response order.</summary>
    [JsonIgnore]
    public IEnumerable<PlaylistSummary> Playlists => Items.OfType<SuggestedPlaylist>().Select(static item => item.Playlist);
}

/// <summary>
///     Related videos, playlists, mixes, and Shorts suggested in the sidebar alongside a video,
///     along with available topic/category filters and pagination state.
/// </summary>
public sealed record SidebarSuggestions(
    IReadOnlyList<VideoSuggestionItem> Items,
    IReadOnlyList<RelatedSuggestionFilter> Filters,
    RelatedSuggestionsContinuation? Next)
{
    internal static SidebarSuggestions Empty { get; } = new([], [], null);

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Whether another page of sidebar suggestions is available.</summary>
    [JsonIgnore]
    public bool HasMore => Next is not null;

    /// <summary>Enumerates only the suggested videos in this loaded page.</summary>
    [JsonIgnore]
    public IEnumerable<VideoSummary> Videos => Items.OfType<SuggestedVideo>().Select(static item => item.Video);

    /// <summary>Enumerates only the suggested playlists and mixes in this loaded page.</summary>
    [JsonIgnore]
    public IEnumerable<PlaylistSummary> Playlists => Items.OfType<SuggestedPlaylist>().Select(static item => item.Playlist);

    /// <summary>
    ///     Fetches the next page of sidebar suggestions, or returns <c>null</c> when no more pages are available.
    /// </summary>
    public async Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>?> GetNextPageAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Next is not { } next)
            return null;

        return await Owner.RequireClient().Videos.GetRelatedPageAsync(next, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Streams sidebar suggestions starting from <see cref="Items" /> and automatically fetching subsequent pages.
    /// </summary>
    public async IAsyncEnumerable<VideoSuggestionItem> GetAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var item in Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }

        var continuation = Next;
        while (continuation is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await Owner.RequireClient().Videos.GetRelatedPageAsync(continuation, cancellationToken)
                .ConfigureAwait(false);
            foreach (var item in page.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return item;
            }

            continuation = page.Next;
        }
    }
}

/// <summary>
///     Represents a topic or category filter chip offered by YouTube above a video's sidebar suggestions
///     (for example, "All", "From this channel", "Related", or a topic label).
/// </summary>
public sealed record RelatedSuggestionFilter(
    string Title,
    bool IsSelected)
{
    [JsonIgnore]
    internal ModelState<RelatedSuggestionFilterTarget> Target { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal RelatedSuggestionFilter(string title, bool isSelected, RelatedSuggestionFilterTarget target)
        : this(title, isSelected)
    {
        Target = new ModelState<RelatedSuggestionFilterTarget>(target);
    }

    /// <summary>Retrieves the first page of sidebar suggestions using this filter.</summary>
    public Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetPageAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetRelatedPageAsync(this, cancellationToken);

    /// <summary>Streams sidebar suggestions across pages using this filter.</summary>
    public IAsyncEnumerable<VideoSuggestionItem> GetItemsAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetRelatedAsync(this, cancellationToken);
}

internal readonly record struct RelatedSuggestionFilterTarget(
    VideoId VideoId,
    string? ContinuationToken);

/// <summary>
///     A suggested item recommended alongside or after a video.
///     Pattern-match on <see cref="SuggestedVideo" /> or <see cref="SuggestedPlaylist" />.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SuggestedVideo), "video")]
[JsonDerivedType(typeof(SuggestedPlaylist), "playlist")]
public abstract record VideoSuggestionItem
{
    private protected VideoSuggestionItem() { }

    /// <summary>The title of the grouped shelf this suggestion appeared in (for example, "Related Shorts"), or <c>null</c>.</summary>
    public string? ShelfTitle { get; init; }
}

/// <summary>A suggested video (including regular videos, Shorts, live streams, and movies).</summary>
public sealed record SuggestedVideo(VideoSummary Video) : VideoSuggestionItem
{
    /// <summary>Optional Mix or playlist context attached when opening this suggestion, if supplied.</summary>
    public PlaylistId? PlaylistId { get; init; }

    /// <summary>Loads full metadata for the suggested video.</summary>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Video.GetDetailsAsync(cancellationToken);

    /// <summary>Loads suggestions for the suggested video.</summary>
    public Task<VideoSuggestions> GetSuggestionsAsync(CancellationToken cancellationToken = default) =>
        Video.GetSuggestionsAsync(cancellationToken);
}

/// <summary>A suggested playlist, Mix, podcast, album, or course.</summary>
public sealed record SuggestedPlaylist(PlaylistSummary Playlist) : VideoSuggestionItem
{
    /// <summary>The entry video that plays first when opening this suggested playlist, if supplied.</summary>
    public VideoId? EntryVideoId { get; init; }

    /// <summary>Loads full metadata for the suggested playlist.</summary>
    public Task<Playlist> GetPlaylistAsync(CancellationToken cancellationToken = default) =>
        Playlist.GetDetailsAsync(cancellationToken);

    /// <summary>Streams the items in this suggested playlist.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(CancellationToken cancellationToken = default) =>
        Playlist.GetItemsAsync(cancellationToken);
}

/// <summary>The kind of creator-configured in-video featured promotion.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FeaturedPromotionKind>))]
public enum FeaturedPromotionKind { Unknown, Video, Playlist, Channel }

/// <summary>
///     A creator-configured in-video featured promotion overlay (such as a featured video, featured playlist,
///     or channel branding watermark).
/// </summary>
public sealed record FeaturedPromotion(
    FeaturedPromotionKind Kind,
    string? Title,
    PlaybackWindow Window,
    IReadOnlyList<Thumbnail> Thumbnails,
    InteractiveDestination? Destination)
{
    /// <summary>The optional identifier supplied by YouTube for this overlay.</summary>
    public string? Id { get; init; }

    /// <summary>Whether the viewer is allowed to dismiss this overlay, if supplied.</summary>
    public bool? AllowDismiss { get; init; }

    /// <summary>Returns whether this featured promotion is active at the given playback position.</summary>
    public bool IsActiveAt(TimeSpan position) => Window.Contains(position);
}

/// <summary>
///     A creator-linked related video attached to a YouTube Short.
/// </summary>
public sealed record RelatedVideoLink(
    VideoId VideoId,
    string? Title,
    Uri Url,
    IReadOnlyList<Thumbnail> Thumbnails)
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Loads full metadata for the linked video.</summary>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetAsync(VideoId, cancellationToken);
}
