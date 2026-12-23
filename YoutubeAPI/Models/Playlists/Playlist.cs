using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Represents full metadata for a YouTube playlist.
/// </summary>
/// <param name="Id">The unique playlist identifier.</param>
/// <param name="Title">The title of the playlist.</param>
/// <param name="Url">The canonical URL to the playlist page.</param>
/// <param name="Author">The summary of the authoring channel, or <c>null</c> if unknown.</param>
/// <param name="ItemCount">The total number of items in the playlist, or <c>null</c> if unavailable.</param>
/// <param name="Thumbnails">The available thumbnail images for the playlist.</param>
/// <param name="Description">The full description text of the playlist, or <c>null</c>.</param>
/// <param name="Privacy">The privacy status of the playlist, or <c>null</c> if unknown.</param>
public sealed record Playlist(
    PlaylistId Id,
    string Title,
    Uri Url,
    ChannelSummary? Author,
    int? ItemCount,
    IReadOnlyList<Thumbnail> Thumbnails,
    string? Description,
    PlaylistPrivacy? Privacy) : IPlaylist
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets the high-level category of this playlist (standard, podcast, course, album, mix, etc.).</summary>
    public PlaylistKind Kind { get; init; } = PlaylistKind.Standard;

    /// <summary>Gets the total view count reported for the playlist, or <c>null</c> if unavailable.</summary>
    public long? ViewCount { get; init; }

    /// <summary>Gets YouTube's human-readable last-updated text (for example, "Updated 2 days ago"), or <c>null</c>.</summary>
    public string? LastUpdatedText { get; init; }

    /// <summary>Gets whether the authenticated viewer can edit this playlist's contents or metadata.</summary>
    public bool IsEditable { get; init; }

    /// <summary>Gets whether the authenticated viewer can manually reorder items in this playlist.</summary>
    public bool CanReorder { get; init; }

    /// <summary>Gets whether the authenticated viewer can delete this playlist.</summary>
    public bool CanDelete { get; init; }

    /// <summary>
    ///     Gets whether the authenticated viewer has saved this playlist to their library, or <c>null</c> if unknown or not applicable.
    /// </summary>
    public bool? IsSaved { get; init; }

    /// <summary>Gets whether this playlist is an infinite auto-generated queue such as a YouTube Mix.</summary>
    public bool IsInfinite { get; init; }

    /// <summary>Gets the count of hidden unavailable videos reported by YouTube, if present.</summary>
    public int? UnavailableItemCount { get; init; }

    /// <summary>
    ///     Gets the sort or filter views offered by YouTube for this playlist (for example, "Latest", "Oldest", "Popular", "Videos", "Shorts").
    /// </summary>
    public IReadOnlyList<PlaylistView> Views { get; init; } = [];

    /// <summary>Reloads the latest full metadata for this playlist.</summary>
    public Task<Playlist> GetDetailsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetAsync(Id, cancellationToken);

    /// <summary>Retrieves the first page of items contained within this playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsPageAsync(Id, cancellationToken);

    /// <summary>Retrieves the first page of items using one of this playlist's available sort or filter views.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistView view,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsPageAsync(view, cancellationToken);

    /// <summary>Streams all items contained within this playlist across pages.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsAsync(Id, cancellationToken);

    /// <summary>Streams items contained within this playlist using one of its available sort or filter views.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(
        PlaylistView view,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsAsync(view, cancellationToken);

    public Task AddVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(Id, videoId, cancellationToken);

    public Task AddVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(Id, videoId, cancellationToken);

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        IEnumerable<VideoId> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideosAsync(Id, videoIds, allowDuplicates, cancellationToken);

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        IEnumerable<string> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideosAsync(Id, videoIds, allowDuplicates, cancellationToken);

    public Task AddPlaylistAsync(PlaylistId sourcePlaylistId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddPlaylistAsync(Id, sourcePlaylistId, cancellationToken);

    public Task AddPlaylistAsync(string sourcePlaylistId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddPlaylistAsync(Id, sourcePlaylistId, cancellationToken);

    public Task RemoveItemAsync(PlaylistItemId itemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveItemAsync(Id, itemId, cancellationToken);

    public Task RemoveItemAsync(PlaylistItem item, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveItemAsync(Id, item, cancellationToken);

    public Task RemoveItemsAsync(IEnumerable<PlaylistItemId> itemIds, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveItemsAsync(Id, itemIds, cancellationToken);

    public Task RemoveVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(Id, videoId, cancellationToken);

    public Task RemoveVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(Id, videoId, cancellationToken);

    public Task RemoveVideosAsync(IEnumerable<VideoId> videoIds, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideosAsync(Id, videoIds, cancellationToken);

    public Task MoveItemBeforeAsync(
        PlaylistItemId itemId,
        PlaylistItemId beforeItemId,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemBeforeAsync(Id, itemId, beforeItemId, cancellationToken);

    public Task MoveItemAfterAsync(
        PlaylistItemId itemId,
        PlaylistItemId afterItemId,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemAfterAsync(Id, itemId, afterItemId, cancellationToken);

    public Task MoveItemToTopAsync(PlaylistItemId itemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemToTopAsync(Id, itemId, cancellationToken);

    public Task MoveItemToBottomAsync(PlaylistItemId itemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemToBottomAsync(Id, itemId, cancellationToken);

    public Task MoveItemAsync(
        PlaylistItemId itemId,
        int targetPosition,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.MoveItemAsync(Id, itemId, targetPosition, cancellationToken);

    public Task UpdateAsync(UpdatePlaylistRequest request, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.UpdateAsync(Id, request, cancellationToken);

    public Task UpdateAsync(
        string? title = null,
        string? description = null,
        PlaylistPrivacy? privacy = null,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.UpdateAsync(Id, title, description, privacy, cancellationToken);

    public Task RenameAsync(string title, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RenameAsync(Id, title, cancellationToken);

    public Task SetDescriptionAsync(string description, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.SetDescriptionAsync(Id, description, cancellationToken);

    public Task SetPrivacyAsync(PlaylistPrivacy privacy, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.SetPrivacyAsync(Id, privacy, cancellationToken);

    public Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(
        Action<PlaylistEditBuilder> configure,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.EditAsync(Id, configure, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.SaveAsync(Id, cancellationToken);

    public Task UnsaveAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.UnsaveAsync(Id, cancellationToken);

    public Task DeleteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.DeleteAsync(Id, cancellationToken);
}
