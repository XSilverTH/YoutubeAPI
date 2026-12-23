using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Represents an occurrence of a video item within a YouTube playlist.
/// </summary>
/// <param name="Id">
///     The unique playlist item occurrence identifier (needed for occurrence-specific removal or reordering), or <c>null</c> if
///     unavailable/unsupported.
/// </param>
/// <param name="Position">The 1-based playlist item index, or <c>null</c>.</param>
/// <param name="Video">The summary of the video at this position, or <c>null</c> if unavailable/deleted.</param>
/// <param name="DisplayTitle">The display title of the item (including placeholders for deleted/private items).</param>
/// <param name="IsAvailable">Whether the video is currently available and playable.</param>
public sealed record PlaylistItem(
    PlaylistItemId? Id,
    int? Position,
    VideoSummary? Video,
    string DisplayTitle,
    bool IsAvailable)
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>
    ///     Gets the identifier of the playlist that contains this item occurrence, when known.
    /// </summary>
    public PlaylistId? PlaylistId { get; init; }

    /// <summary>
    ///     Gets the reason the item is unavailable (for example, "Deleted video" or "Private video"), when applicable.
    /// </summary>
    public string? UnavailableReason { get; init; }

    /// <summary>
    ///     Gets the authenticated viewer's playback state when supplied by this response, or <c>null</c>.
    /// </summary>
    public VideoPlaybackProgress? PlaybackProgress { get; init; }

    /// <summary>Loads full metadata for the underlying video.</summary>
    public Task<Video> GetVideoDetailsAsync(CancellationToken cancellationToken = default)
    {
        var video = Video ?? throw new InvalidOperationException("This playlist item does not reference an available video.");
        return Owner.RequireClient().Videos.GetAsync(video.Id, cancellationToken);
    }

    /// <summary>
    ///     Removes this item occurrence from its containing playlist. Uses the exact occurrence ID when available,
    ///     falling back to the video ID otherwise.
    /// </summary>
    public Task RemoveAsync(CancellationToken cancellationToken = default)
    {
        var playlistId = RequirePlaylistId();
        return Owner.RequireClient().Playlists.RemoveItemAsync(playlistId, this, cancellationToken);
    }

    /// <summary>Moves this item immediately before another item occurrence in the same playlist.</summary>
    public Task MoveBeforeAsync(PlaylistItem target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        return MoveBeforeAsync(target.RequireItemId(), cancellationToken);
    }

    /// <summary>Moves this item immediately before another item occurrence in the same playlist.</summary>
    public Task MoveBeforeAsync(PlaylistItemId beforeItemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemBeforeAsync(RequirePlaylistId(), RequireItemId(), beforeItemId, cancellationToken);

    /// <summary>Moves this item immediately after another item occurrence in the same playlist.</summary>
    public Task MoveAfterAsync(PlaylistItem target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        return MoveAfterAsync(target.RequireItemId(), cancellationToken);
    }

    /// <summary>Moves this item immediately after another item occurrence in the same playlist.</summary>
    public Task MoveAfterAsync(PlaylistItemId afterItemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemAfterAsync(RequirePlaylistId(), RequireItemId(), afterItemId, cancellationToken);

    /// <summary>Moves this item to the first position (top) of its playlist.</summary>
    public Task MoveToTopAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemToTopAsync(RequirePlaylistId(), RequireItemId(), cancellationToken);

    /// <summary>Moves this item to the last position (bottom) of its playlist.</summary>
    public Task MoveToBottomAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemToBottomAsync(RequirePlaylistId(), RequireItemId(), cancellationToken);

    /// <summary>Moves this item to the specified 1-based position in its playlist.</summary>
    public Task MoveToAsync(int targetPosition, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemAsync(RequirePlaylistId(), RequireItemId(), targetPosition, cancellationToken);

    private PlaylistId RequirePlaylistId() =>
        PlaylistId ?? throw new InvalidOperationException("This playlist item is not associated with a playlist identifier.");

    private PlaylistItemId RequireItemId() =>
        Id ?? throw new InvalidOperationException("This playlist item does not have an occurrence identifier required for reordering.");
}
