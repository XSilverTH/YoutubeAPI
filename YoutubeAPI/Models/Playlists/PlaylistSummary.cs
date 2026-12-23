using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

public interface IPlaylist
{
    PlaylistId Id { get; }
    string Title { get; }
    Uri Url { get; }
    ChannelSummary? Author { get; }
    int? ItemCount { get; }
    IReadOnlyList<Thumbnail> Thumbnails { get; }
    PlaylistKind Kind => PlaylistKind.Standard;
}

/// <summary>
///     Represents a concise summary of a YouTube playlist.
/// </summary>
/// <param name="Id">The unique playlist identifier.</param>
/// <param name="Title">The title of the playlist.</param>
/// <param name="Url">The canonical URL to the playlist page.</param>
/// <param name="Author">The summary of the authoring channel, or <c>null</c> if unknown.</param>
/// <param name="ItemCount">The total number of items in the playlist, or <c>null</c> if unavailable.</param>
/// <param name="Thumbnails">The available thumbnail images for the playlist.</param>
public sealed record PlaylistSummary(
    PlaylistId Id,
    string Title,
    Uri Url,
    ChannelSummary? Author,
    int? ItemCount,
    IReadOnlyList<Thumbnail> Thumbnails) : IPlaylist
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets the high-level category of this playlist (standard, podcast, course, album, mix, etc.).</summary>
    public PlaylistKind Kind { get; init; } = PlaylistKind.Standard;

    /// <summary>Gets the privacy status of this playlist when supplied by the listing response, or <c>null</c>.</summary>
    public PlaylistPrivacy? Privacy { get; init; }

    /// <summary>Gets YouTube's human-readable last-updated text when supplied by the listing response, or <c>null</c>.</summary>
    public string? LastUpdatedText { get; init; }

    /// <summary>Loads full metadata for this playlist.</summary>
    public Task<Playlist> GetDetailsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetAsync(Id, cancellationToken);

    /// <summary>Retrieves the first page of items contained within this playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsPageAsync(Id, cancellationToken);

    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsAsync(Id, cancellationToken);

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

    public Task RemoveVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(Id, videoId, cancellationToken);

    public Task RemoveVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(Id, videoId, cancellationToken);

    public Task UpdateAsync(
        string? title = null,
        string? description = null,
        PlaylistPrivacy? privacy = null,
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.UpdateAsync(Id, title, description, privacy, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.SaveAsync(Id, cancellationToken);

    public Task UnsaveAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.UnsaveAsync(Id, cancellationToken);

    public Task DeleteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.DeleteAsync(Id, cancellationToken);
}
