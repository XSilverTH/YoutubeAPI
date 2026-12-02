using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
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