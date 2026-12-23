using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Represents a sort or filter view offered by YouTube for a playlist (for example, "Latest", "Oldest", "Popular", "Videos", or "Shorts").
/// </summary>
/// <param name="Title">The human-readable display label for this view.</param>
/// <param name="IsSelected">Whether this view was active when the playlist was fetched.</param>
public sealed record PlaylistView(
    string Title,
    bool IsSelected)
{
    [JsonIgnore]
    internal ModelState<PlaylistViewTarget> Target { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal PlaylistView(string title, bool isSelected, PlaylistViewTarget target)
        : this(title, isSelected)
    {
        Target = new ModelState<PlaylistViewTarget>(target);
    }

    /// <summary>
    ///     Retrieves the first page of playlist items using this sort or filter view.
    /// </summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsPageAsync(this, cancellationToken);

    /// <summary>
    ///     Streams playlist items across pages using this sort or filter view.
    /// </summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(
        CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetItemsAsync(this, cancellationToken);
}

internal readonly record struct PlaylistViewTarget(
    PlaylistId PlaylistId,
    string? BrowseParams,
    string? ContinuationToken);
