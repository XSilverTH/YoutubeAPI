using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>
///     Provides operations for querying, managing, creating, and modifying YouTube playlists and their items.
/// </summary>
public interface IPlaylistsClient
{
    Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task<Playlist> GetAsync(string playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(string playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistItemsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetItemsAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetItemsAsync(string playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(OwnedPlaylistsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistSummary> GetMineAsync(CancellationToken cancellationToken = default);
    Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken = default);
    Task<PlaylistId> CreateAsync(string title, PlaylistPrivacy privacy = PlaylistPrivacy.Private, string? description = null, IEnumerable<VideoId>? initialVideos = null, CancellationToken cancellationToken = default);
    Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string playlistId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(string playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for querying, managing, creating, and modifying YouTube playlists and their items.
/// </summary>
public sealed class YouTubePlaylistsClient : IPlaylistsClient
{
    private readonly IYouTubePlaylistsHandler _handler;

    internal YouTubePlaylistsClient(IYouTubePlaylistsHandler handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    /// <summary>
    ///     Gets full metadata for a YouTube playlist by ID.
    /// </summary>
    /// <param name="playlistId">The unique playlist identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the full <see cref="Playlist" /> metadata.</returns>
    public Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken = default)
    {
        return _handler.GetAsync(playlistId, cancellationToken);
    }

    public Task<Playlist> GetAsync(string playlistId, CancellationToken cancellationToken = default)
    {
        return GetAsync(PlaylistId.Parse(playlistId), cancellationToken);
    }

    /// <summary>
    ///     Retrieves the first page of items contained within a playlist.
    /// </summary>
    /// <param name="playlistId">The unique playlist identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding a page of playlist items with an optional continuation token.</returns>
    /// <exception cref="NotSupportedException">Thrown when no underlying handler is configured.</exception>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistId playlistId,
        CancellationToken cancellationToken = default)
    {
        return _handler.GetItemsPageAsync(playlistId, cancellationToken);
    }
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(string playlistId,
        CancellationToken cancellationToken = default)
    {
        return GetItemsPageAsync(PlaylistId.Parse(playlistId), cancellationToken);
    }

    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(PlaylistId playlistId, CancellationToken cancellationToken = default)
    {
        return PageItems.Stream<PlaylistItem, PlaylistItemsContinuation>(
            ct => _handler.GetItemsPageAsync(playlistId, ct),
            (continuation, ct) => _handler.GetItemsPageAsync(continuation, ct),
            cancellationToken);
    }
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(string playlistId,
        CancellationToken cancellationToken = default)
    {
        return GetItemsAsync(PlaylistId.Parse(playlistId), cancellationToken);
    }

    /// <summary>
    ///     Retrieves the next page of items contained within a playlist using a continuation token.
    /// </summary>
    /// <param name="continuation">The continuation token from a previous playlist items page.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the next page of playlist items with an optional continuation token.</returns>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistItemsContinuation continuation,
        CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Playlists handler is not configured.")
            : _handler.GetItemsPageAsync(continuation, cancellationToken);
    }

    /// <summary>
    ///     Retrieves the first page of playlists owned by the authenticated user.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding a page of owned playlist summaries with an optional continuation token.</returns>
    public Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        CancellationToken cancellationToken = default)
    {
        return _handler.GetMinePageAsync(cancellationToken);
    }
    public IAsyncEnumerable<PlaylistSummary> GetMineAsync(CancellationToken cancellationToken = default)
    {
        return PageItems.Stream<PlaylistSummary, OwnedPlaylistsContinuation>(
            ct => _handler.GetMinePageAsync(ct),
            (continuation, ct) => _handler.GetMinePageAsync(continuation, ct),
            cancellationToken);
    }

    /// <summary>
    ///     Retrieves the next page of playlists owned by the authenticated user using a continuation token.
    /// </summary>
    /// <param name="continuation">The continuation token from a previous owned playlists page.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the next page of owned playlist summaries with an optional continuation token.</returns>
    public Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        OwnedPlaylistsContinuation continuation, CancellationToken cancellationToken = default)
    {
        return _handler == null
            ? throw new NotSupportedException("Playlists handler is not configured.")
            : _handler.GetMinePageAsync(continuation, cancellationToken);
    }

    /// <summary>
    ///     Creates a new playlist for the authenticated user.
    /// </summary>
    /// <param name="request">The creation parameters for the new playlist.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task yielding the <see cref="PlaylistId" /> of the newly created playlist.</returns>
    public Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken = default)
    {
        return _handler.CreateAsync(request, cancellationToken);
    }

    public Task<PlaylistId> CreateAsync(string title, PlaylistPrivacy privacy = PlaylistPrivacy.Private,
        string? description = null, IEnumerable<VideoId>? initialVideos = null,
        CancellationToken cancellationToken = default)
    {
        return CreateAsync(new CreatePlaylistRequest(title, description, privacy)
        {
            InitialVideos = initialVideos?.ToArray()
        }, cancellationToken);
    }

    /// <summary>
    ///     Deletes a playlist owned by the authenticated user.
    /// </summary>
    /// <param name="playlistId">The unique identifier of the playlist to delete.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous delete operation.</returns>
    public Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken = default)
    {
        return _handler.DeleteAsync(playlistId, cancellationToken);
    }

    public Task DeleteAsync(string playlistId, CancellationToken cancellationToken = default)
    {
        return DeleteAsync(PlaylistId.Parse(playlistId), cancellationToken);
    }
    public Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default)
    {
        return _handler.AddVideoAsync(playlistId, videoId, cancellationToken);
    }

    public Task AddVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default)
    {
        return AddVideoAsync(playlistId, VideoId.Parse(videoId), cancellationToken);
    }

    public Task AddVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default)
    {
        return AddVideoAsync(PlaylistId.Parse(playlistId), videoId, cancellationToken);
    }

    public Task AddVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default)
    {
        return AddVideoAsync(PlaylistId.Parse(playlistId), VideoId.Parse(videoId), cancellationToken);
    }


    /// <summary>
    ///     Removes an item occurrence from a playlist owned by the authenticated user using its playlist item ID.
    /// </summary>
    /// <param name="playlistId">The playlist identifier.</param>
    /// <param name="itemId">The playlist item occurrence identifier to remove.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous removal operation.</returns>
    public Task RemoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId,
        CancellationToken cancellationToken = default)
    {
        return _handler.RemoveItemAsync(playlistId, itemId, cancellationToken);
    }
    public Task RemoveItemAsync(string playlistId, PlaylistItemId itemId,
        CancellationToken cancellationToken = default)
    {
        return RemoveItemAsync(PlaylistId.Parse(playlistId), itemId, cancellationToken);
    }
}