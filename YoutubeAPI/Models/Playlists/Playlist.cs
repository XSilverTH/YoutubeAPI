using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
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

    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsAsync(Id, cancellationToken);

    public Task AddVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(Id, videoId, cancellationToken);

    public Task AddVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(Id, videoId, cancellationToken);

    public Task RemoveItemAsync(PlaylistItemId itemId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveItemAsync(Id, itemId, cancellationToken);

    public Task DeleteAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.DeleteAsync(Id, cancellationToken);
}