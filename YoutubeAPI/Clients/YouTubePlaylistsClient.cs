using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>
///     Provides operations for querying, browsing, creating, editing, reordering, saving, and managing YouTube playlists and their items.
/// </summary>
public interface IPlaylistsClient
{
    Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task<Playlist> GetAsync(string playlistId, CancellationToken cancellationToken = default);

    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(string playlistId, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistView view, CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistItemsContinuation continuation, CancellationToken cancellationToken = default);

    IAsyncEnumerable<PlaylistItem> GetItemsAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetItemsAsync(string playlistId, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetItemsAsync(PlaylistView view, CancellationToken cancellationToken = default);

    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(CancellationToken cancellationToken = default);
    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(OwnedPlaylistsContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistSummary> GetMineAsync(CancellationToken cancellationToken = default);

    Task<Playlist> GetWatchLaterAsync(CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetWatchLaterItemsPageAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetWatchLaterItemsAsync(CancellationToken cancellationToken = default);
    Task AddToWatchLaterAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task AddToWatchLaterAsync(string videoId, CancellationToken cancellationToken = default);
    Task RemoveFromWatchLaterAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task RemoveFromWatchLaterAsync(string videoId, CancellationToken cancellationToken = default);

    Task<Playlist> GetLikedVideosAsync(CancellationToken cancellationToken = default);
    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetLikedVideosItemsPageAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<PlaylistItem> GetLikedVideosItemsAsync(CancellationToken cancellationToken = default);

    Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken = default);
    Task<PlaylistId> CreateAsync(string title, PlaylistPrivacy privacy = PlaylistPrivacy.Private, string? description = null, IEnumerable<VideoId>? initialVideos = null, CancellationToken cancellationToken = default);

    Task UpdateAsync(PlaylistId playlistId, UpdatePlaylistRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(string playlistId, UpdatePlaylistRequest request, CancellationToken cancellationToken = default);
    Task UpdateAsync(PlaylistId playlistId, string? title = null, string? description = null, PlaylistPrivacy? privacy = null, CancellationToken cancellationToken = default);
    Task UpdateAsync(string playlistId, string? title = null, string? description = null, PlaylistPrivacy? privacy = null, CancellationToken cancellationToken = default);
    Task RenameAsync(PlaylistId playlistId, string title, CancellationToken cancellationToken = default);
    Task RenameAsync(string playlistId, string title, CancellationToken cancellationToken = default);
    Task SetDescriptionAsync(PlaylistId playlistId, string description, CancellationToken cancellationToken = default);
    Task SetDescriptionAsync(string playlistId, string description, CancellationToken cancellationToken = default);
    Task SetPrivacyAsync(PlaylistId playlistId, PlaylistPrivacy privacy, CancellationToken cancellationToken = default);
    Task SetPrivacyAsync(string playlistId, PlaylistPrivacy privacy, CancellationToken cancellationToken = default);

    Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task DeleteAsync(string playlistId, CancellationToken cancellationToken = default);

    Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task AddVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(PlaylistId playlistId, IEnumerable<VideoId> videoIds, bool allowDuplicates = true, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(string playlistId, IEnumerable<VideoId> videoIds, bool allowDuplicates = true, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(PlaylistId playlistId, IEnumerable<string> videoIds, bool allowDuplicates = true, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(string playlistId, IEnumerable<string> videoIds, bool allowDuplicates = true, CancellationToken cancellationToken = default);

    Task AddPlaylistAsync(PlaylistId playlistId, PlaylistId sourcePlaylistId, CancellationToken cancellationToken = default);
    Task AddPlaylistAsync(string playlistId, PlaylistId sourcePlaylistId, CancellationToken cancellationToken = default);
    Task AddPlaylistAsync(PlaylistId playlistId, string sourcePlaylistId, CancellationToken cancellationToken = default);
    Task AddPlaylistAsync(string playlistId, string sourcePlaylistId, CancellationToken cancellationToken = default);

    Task RemoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(string playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(PlaylistId playlistId, PlaylistItem item, CancellationToken cancellationToken = default);
    Task RemoveItemAsync(string playlistId, PlaylistItem item, CancellationToken cancellationToken = default);

    Task RemoveItemsAsync(PlaylistId playlistId, IEnumerable<PlaylistItemId> itemIds, CancellationToken cancellationToken = default);
    Task RemoveItemsAsync(string playlistId, IEnumerable<PlaylistItemId> itemIds, CancellationToken cancellationToken = default);

    Task RemoveVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task RemoveVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default);
    Task RemoveVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default);
    Task RemoveVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default);

    Task RemoveVideosAsync(PlaylistId playlistId, IEnumerable<VideoId> videoIds, CancellationToken cancellationToken = default);
    Task RemoveVideosAsync(string playlistId, IEnumerable<VideoId> videoIds, CancellationToken cancellationToken = default);
    Task RemoveVideosAsync(PlaylistId playlistId, IEnumerable<string> videoIds, CancellationToken cancellationToken = default);
    Task RemoveVideosAsync(string playlistId, IEnumerable<string> videoIds, CancellationToken cancellationToken = default);

    Task MoveItemBeforeAsync(PlaylistId playlistId, PlaylistItemId itemId, PlaylistItemId beforeItemId, CancellationToken cancellationToken = default);
    Task MoveItemBeforeAsync(string playlistId, PlaylistItemId itemId, PlaylistItemId beforeItemId, CancellationToken cancellationToken = default);

    Task MoveItemAfterAsync(PlaylistId playlistId, PlaylistItemId itemId, PlaylistItemId afterItemId, CancellationToken cancellationToken = default);
    Task MoveItemAfterAsync(string playlistId, PlaylistItemId itemId, PlaylistItemId afterItemId, CancellationToken cancellationToken = default);

    Task MoveItemToTopAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
    Task MoveItemToTopAsync(string playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);

    Task MoveItemToBottomAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);
    Task MoveItemToBottomAsync(string playlistId, PlaylistItemId itemId, CancellationToken cancellationToken = default);

    Task MoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, int targetPosition, CancellationToken cancellationToken = default);
    Task MoveItemAsync(string playlistId, PlaylistItemId itemId, int targetPosition, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(PlaylistId playlistId, Action<PlaylistEditBuilder> configure, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(string playlistId, Action<PlaylistEditBuilder> configure, CancellationToken cancellationToken = default);

    Task SaveAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task SaveAsync(string playlistId, CancellationToken cancellationToken = default);
    Task UnsaveAsync(PlaylistId playlistId, CancellationToken cancellationToken = default);
    Task UnsaveAsync(string playlistId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(VideoId videoId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(string videoId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(IEnumerable<VideoId> videoIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(IEnumerable<string> videoIds, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for querying, browsing, creating, editing, reordering, saving, and managing YouTube playlists and their items.
/// </summary>
public sealed class YouTubePlaylistsClient : IPlaylistsClient
{
    private readonly IYouTubePlaylistsHandler _handler;

    internal YouTubePlaylistsClient(IYouTubePlaylistsHandler handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    /// <summary>Gets full metadata for a YouTube playlist by ID.</summary>
    public Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken = default) =>
        _handler.GetAsync(playlistId, cancellationToken);

    /// <summary>Gets full metadata for a YouTube playlist by ID or URL.</summary>
    public Task<Playlist> GetAsync(string playlistId, CancellationToken cancellationToken = default) =>
        GetAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>Retrieves the first page of items contained within a playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistId playlistId,
        CancellationToken cancellationToken = default) =>
        _handler.GetItemsPageAsync(playlistId, cancellationToken);

    /// <summary>Retrieves the first page of items contained within a playlist by ID or URL.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        string playlistId,
        CancellationToken cancellationToken = default) =>
        GetItemsPageAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>Retrieves the first page of items for a specific sort or filter view of a playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistView view,
        CancellationToken cancellationToken = default) =>
        _handler.GetItemsPageAsync(view, cancellationToken);

    /// <summary>Retrieves the next page of items contained within a playlist using a continuation token.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistItemsContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _handler.GetItemsPageAsync(continuation, cancellationToken);

    /// <summary>Streams all items contained within a playlist across pages.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(
        PlaylistId playlistId,
        CancellationToken cancellationToken = default) =>
        PageItems.Stream<PlaylistItem, PlaylistItemsContinuation>(
            ct => _handler.GetItemsPageAsync(playlistId, ct),
            (continuation, ct) => _handler.GetItemsPageAsync(continuation, ct),
            cancellationToken);

    /// <summary>Streams all items contained within a playlist by ID or URL across pages.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(
        string playlistId,
        CancellationToken cancellationToken = default) =>
        GetItemsAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>Streams items for a specific sort or filter view of a playlist across pages.</summary>
    public IAsyncEnumerable<PlaylistItem> GetItemsAsync(
        PlaylistView view,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        return PageItems.Stream<PlaylistItem, PlaylistItemsContinuation>(
            ct => _handler.GetItemsPageAsync(view, ct),
            (continuation, ct) => _handler.GetItemsPageAsync(continuation, ct),
            cancellationToken);
    }

    /// <summary>Retrieves the first page of playlists owned or saved by the authenticated user.</summary>
    public Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        CancellationToken cancellationToken = default) =>
        _handler.GetMinePageAsync(cancellationToken);

    /// <summary>Retrieves the next page of the authenticated user's playlists using a continuation token.</summary>
    public Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        OwnedPlaylistsContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _handler.GetMinePageAsync(continuation, cancellationToken);

    /// <summary>Streams playlists owned or saved by the authenticated user across pages.</summary>
    public IAsyncEnumerable<PlaylistSummary> GetMineAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<PlaylistSummary, OwnedPlaylistsContinuation>(
            ct => _handler.GetMinePageAsync(ct),
            (continuation, ct) => _handler.GetMinePageAsync(continuation, ct),
            cancellationToken);

    /// <summary>Gets metadata for the authenticated user's Watch Later playlist.</summary>
    public Task<Playlist> GetWatchLaterAsync(CancellationToken cancellationToken = default) =>
        GetAsync(PlaylistId.WatchLater, cancellationToken);

    /// <summary>Retrieves the first page of items in the authenticated user's Watch Later playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetWatchLaterItemsPageAsync(
        CancellationToken cancellationToken = default) =>
        GetItemsPageAsync(PlaylistId.WatchLater, cancellationToken);

    /// <summary>Streams items in the authenticated user's Watch Later playlist.</summary>
    public IAsyncEnumerable<PlaylistItem> GetWatchLaterItemsAsync(CancellationToken cancellationToken = default) =>
        GetItemsAsync(PlaylistId.WatchLater, cancellationToken);

    /// <summary>Adds a video to the authenticated user's Watch Later playlist.</summary>
    public Task AddToWatchLaterAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        AddVideoAsync(PlaylistId.WatchLater, videoId, cancellationToken);

    /// <summary>Adds a video by ID or URL to the authenticated user's Watch Later playlist.</summary>
    public Task AddToWatchLaterAsync(string videoId, CancellationToken cancellationToken = default) =>
        AddToWatchLaterAsync(VideoId.Parse(videoId), cancellationToken);

    /// <summary>Removes a video from the authenticated user's Watch Later playlist.</summary>
    public Task RemoveFromWatchLaterAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        RemoveVideoAsync(PlaylistId.WatchLater, videoId, cancellationToken);

    /// <summary>Removes a video by ID or URL from the authenticated user's Watch Later playlist.</summary>
    public Task RemoveFromWatchLaterAsync(string videoId, CancellationToken cancellationToken = default) =>
        RemoveFromWatchLaterAsync(VideoId.Parse(videoId), cancellationToken);

    /// <summary>Gets metadata for the authenticated user's Liked Videos playlist.</summary>
    public Task<Playlist> GetLikedVideosAsync(CancellationToken cancellationToken = default) =>
        GetAsync(PlaylistId.LikedVideos, cancellationToken);

    /// <summary>Retrieves the first page of items in the authenticated user's Liked Videos playlist.</summary>
    public Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetLikedVideosItemsPageAsync(
        CancellationToken cancellationToken = default) =>
        GetItemsPageAsync(PlaylistId.LikedVideos, cancellationToken);

    /// <summary>Streams items in the authenticated user's Liked Videos playlist.</summary>
    public IAsyncEnumerable<PlaylistItem> GetLikedVideosItemsAsync(CancellationToken cancellationToken = default) =>
        GetItemsAsync(PlaylistId.LikedVideos, cancellationToken);

    /// <summary>Creates a new playlist for the authenticated user.</summary>
    public Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken = default) =>
        _handler.CreateAsync(request, cancellationToken);

    /// <summary>Creates a new playlist for the authenticated user.</summary>
    public Task<PlaylistId> CreateAsync(
        string title,
        PlaylistPrivacy privacy = PlaylistPrivacy.Private,
        string? description = null,
        IEnumerable<VideoId>? initialVideos = null,
        CancellationToken cancellationToken = default) =>
        CreateAsync(new CreatePlaylistRequest(title, description, privacy)
        {
            InitialVideos = initialVideos?.ToArray()
        }, cancellationToken);

    /// <summary>Updates one or more metadata properties (title, description, privacy) of an owned playlist.</summary>
    public Task UpdateAsync(
        PlaylistId playlistId,
        UpdatePlaylistRequest request,
        CancellationToken cancellationToken = default) =>
        _handler.UpdateAsync(playlistId, request, cancellationToken);

    /// <summary>Updates one or more metadata properties of an owned playlist by ID or URL.</summary>
    public Task UpdateAsync(
        string playlistId,
        UpdatePlaylistRequest request,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(PlaylistId.Parse(playlistId), request, cancellationToken);

    /// <summary>Updates the specified non-null metadata fields of an owned playlist in a single request.</summary>
    public Task UpdateAsync(
        PlaylistId playlistId,
        string? title = null,
        string? description = null,
        PlaylistPrivacy? privacy = null,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(playlistId, new UpdatePlaylistRequest
        {
            Title = title,
            Description = description,
            Privacy = privacy
        }, cancellationToken);

    /// <summary>Updates the specified non-null metadata fields of an owned playlist by ID or URL.</summary>
    public Task UpdateAsync(
        string playlistId,
        string? title = null,
        string? description = null,
        PlaylistPrivacy? privacy = null,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(PlaylistId.Parse(playlistId), title, description, privacy, cancellationToken);

    /// <summary>Renames an owned playlist.</summary>
    public Task RenameAsync(PlaylistId playlistId, string title, CancellationToken cancellationToken = default) =>
        UpdateAsync(playlistId, title: title, cancellationToken: cancellationToken);

    /// <summary>Renames an owned playlist by ID or URL.</summary>
    public Task RenameAsync(string playlistId, string title, CancellationToken cancellationToken = default) =>
        RenameAsync(PlaylistId.Parse(playlistId), title, cancellationToken);

    /// <summary>Sets or clears the description of an owned playlist.</summary>
    public Task SetDescriptionAsync(PlaylistId playlistId, string description, CancellationToken cancellationToken = default) =>
        UpdateAsync(playlistId, description: description, cancellationToken: cancellationToken);

    /// <summary>Sets or clears the description of an owned playlist by ID or URL.</summary>
    public Task SetDescriptionAsync(string playlistId, string description, CancellationToken cancellationToken = default) =>
        SetDescriptionAsync(PlaylistId.Parse(playlistId), description, cancellationToken);

    /// <summary>Changes the privacy status of an owned playlist.</summary>
    public Task SetPrivacyAsync(PlaylistId playlistId, PlaylistPrivacy privacy, CancellationToken cancellationToken = default) =>
        UpdateAsync(playlistId, privacy: privacy, cancellationToken: cancellationToken);

    /// <summary>Changes the privacy status of an owned playlist by ID or URL.</summary>
    public Task SetPrivacyAsync(string playlistId, PlaylistPrivacy privacy, CancellationToken cancellationToken = default) =>
        SetPrivacyAsync(PlaylistId.Parse(playlistId), privacy, cancellationToken);

    /// <summary>Deletes a playlist owned by the authenticated user.</summary>
    public Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken = default) =>
        _handler.DeleteAsync(playlistId, cancellationToken);

    /// <summary>Deletes a playlist owned by the authenticated user by ID or URL.</summary>
    public Task DeleteAsync(string playlistId, CancellationToken cancellationToken = default) =>
        DeleteAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>Appends a single video to an owned playlist.</summary>
    public Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.AddVideoAsync(playlistId, videoId, cancellationToken);

    public Task AddVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default) =>
        AddVideoAsync(playlistId, VideoId.Parse(videoId), cancellationToken);

    public Task AddVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default) =>
        AddVideoAsync(PlaylistId.Parse(playlistId), videoId, cancellationToken);

    public Task AddVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default) =>
        AddVideoAsync(PlaylistId.Parse(playlistId), VideoId.Parse(videoId), cancellationToken);

    /// <summary>Adds multiple videos to an owned playlist in a single request and returns any occurrence IDs supplied by YouTube.</summary>
    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        PlaylistId playlistId,
        IEnumerable<VideoId> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return _handler.AddVideosAsync(playlistId, videoIds as IReadOnlyList<VideoId> ?? videoIds.ToArray(), allowDuplicates, cancellationToken);
    }

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        string playlistId,
        IEnumerable<VideoId> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default) =>
        AddVideosAsync(PlaylistId.Parse(playlistId), videoIds, allowDuplicates, cancellationToken);

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        PlaylistId playlistId,
        IEnumerable<string> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return AddVideosAsync(playlistId, videoIds.Select(VideoId.Parse).ToArray(), allowDuplicates, cancellationToken);
    }

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        string playlistId,
        IEnumerable<string> videoIds,
        bool allowDuplicates = true,
        CancellationToken cancellationToken = default) =>
        AddVideosAsync(PlaylistId.Parse(playlistId), videoIds, allowDuplicates, cancellationToken);

    /// <summary>Copies all videos from another playlist into an owned playlist in a single server-side operation.</summary>
    public Task AddPlaylistAsync(
        PlaylistId playlistId,
        PlaylistId sourcePlaylistId,
        CancellationToken cancellationToken = default) =>
        _handler.AddPlaylistAsync(playlistId, sourcePlaylistId, cancellationToken);

    public Task AddPlaylistAsync(
        string playlistId,
        PlaylistId sourcePlaylistId,
        CancellationToken cancellationToken = default) =>
        AddPlaylistAsync(PlaylistId.Parse(playlistId), sourcePlaylistId, cancellationToken);

    public Task AddPlaylistAsync(
        PlaylistId playlistId,
        string sourcePlaylistId,
        CancellationToken cancellationToken = default) =>
        AddPlaylistAsync(playlistId, PlaylistId.Parse(sourcePlaylistId), cancellationToken);

    public Task AddPlaylistAsync(
        string playlistId,
        string sourcePlaylistId,
        CancellationToken cancellationToken = default) =>
        AddPlaylistAsync(PlaylistId.Parse(playlistId), PlaylistId.Parse(sourcePlaylistId), cancellationToken);

    /// <summary>Removes an item occurrence from a playlist owned by the authenticated user using its playlist item ID.</summary>
    public Task RemoveItemAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        _handler.RemoveItemAsync(playlistId, itemId, cancellationToken);

    public Task RemoveItemAsync(
        string playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        RemoveItemAsync(PlaylistId.Parse(playlistId), itemId, cancellationToken);

    /// <summary>
    ///     Removes a <see cref="PlaylistItem" /> from a playlist, using its occurrence ID when available and falling back to its video ID.
    /// </summary>
    public Task RemoveItemAsync(
        PlaylistId playlistId,
        PlaylistItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id is { } itemId)
            return RemoveItemAsync(playlistId, itemId, cancellationToken);
        if (item.Video is { } video)
            return RemoveVideoAsync(playlistId, video.Id, cancellationToken);

        throw new InvalidOperationException("This playlist item has neither an occurrence ID nor a video ID.");
    }

    public Task RemoveItemAsync(
        string playlistId,
        PlaylistItem item,
        CancellationToken cancellationToken = default) =>
        RemoveItemAsync(PlaylistId.Parse(playlistId), item, cancellationToken);

    /// <summary>Removes multiple item occurrences from an owned playlist in a single request.</summary>
    public Task RemoveItemsAsync(
        PlaylistId playlistId,
        IEnumerable<PlaylistItemId> itemIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        return _handler.RemoveItemsAsync(playlistId, itemIds as IReadOnlyList<PlaylistItemId> ?? itemIds.ToArray(), cancellationToken);
    }

    public Task RemoveItemsAsync(
        string playlistId,
        IEnumerable<PlaylistItemId> itemIds,
        CancellationToken cancellationToken = default) =>
        RemoveItemsAsync(PlaylistId.Parse(playlistId), itemIds, cancellationToken);

    /// <summary>Removes a video from an owned playlist by video ID without requiring a playlist item occurrence ID.</summary>
    public Task RemoveVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken = default) =>
        _handler.RemoveVideoAsync(playlistId, videoId, cancellationToken);

    public Task RemoveVideoAsync(PlaylistId playlistId, string videoId, CancellationToken cancellationToken = default) =>
        RemoveVideoAsync(playlistId, VideoId.Parse(videoId), cancellationToken);

    public Task RemoveVideoAsync(string playlistId, VideoId videoId, CancellationToken cancellationToken = default) =>
        RemoveVideoAsync(PlaylistId.Parse(playlistId), videoId, cancellationToken);

    public Task RemoveVideoAsync(string playlistId, string videoId, CancellationToken cancellationToken = default) =>
        RemoveVideoAsync(PlaylistId.Parse(playlistId), VideoId.Parse(videoId), cancellationToken);

    /// <summary>Removes multiple videos from an owned playlist by video ID in a single request.</summary>
    public Task RemoveVideosAsync(
        PlaylistId playlistId,
        IEnumerable<VideoId> videoIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return _handler.RemoveVideosAsync(playlistId, videoIds as IReadOnlyList<VideoId> ?? videoIds.ToArray(), cancellationToken);
    }

    public Task RemoveVideosAsync(
        string playlistId,
        IEnumerable<VideoId> videoIds,
        CancellationToken cancellationToken = default) =>
        RemoveVideosAsync(PlaylistId.Parse(playlistId), videoIds, cancellationToken);

    public Task RemoveVideosAsync(
        PlaylistId playlistId,
        IEnumerable<string> videoIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return RemoveVideosAsync(playlistId, videoIds.Select(VideoId.Parse).ToArray(), cancellationToken);
    }

    public Task RemoveVideosAsync(
        string playlistId,
        IEnumerable<string> videoIds,
        CancellationToken cancellationToken = default) =>
        RemoveVideosAsync(PlaylistId.Parse(playlistId), videoIds, cancellationToken);

    /// <summary>Moves a playlist item occurrence immediately before another item occurrence.</summary>
    public Task MoveItemBeforeAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        PlaylistItemId beforeItemId,
        CancellationToken cancellationToken = default) =>
        _handler.MoveItemBeforeAsync(playlistId, itemId, beforeItemId, cancellationToken);

    public Task MoveItemBeforeAsync(
        string playlistId,
        PlaylistItemId itemId,
        PlaylistItemId beforeItemId,
        CancellationToken cancellationToken = default) =>
        MoveItemBeforeAsync(PlaylistId.Parse(playlistId), itemId, beforeItemId, cancellationToken);

    /// <summary>Moves a playlist item occurrence immediately after another item occurrence.</summary>
    public Task MoveItemAfterAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        PlaylistItemId afterItemId,
        CancellationToken cancellationToken = default) =>
        _handler.MoveItemAfterAsync(playlistId, itemId, afterItemId, cancellationToken);

    public Task MoveItemAfterAsync(
        string playlistId,
        PlaylistItemId itemId,
        PlaylistItemId afterItemId,
        CancellationToken cancellationToken = default) =>
        MoveItemAfterAsync(PlaylistId.Parse(playlistId), itemId, afterItemId, cancellationToken);

    /// <summary>Moves a playlist item occurrence to the first position (top) of the playlist.</summary>
    public Task MoveItemToTopAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        _handler.MoveItemToTopAsync(playlistId, itemId, cancellationToken);

    public Task MoveItemToTopAsync(
        string playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        MoveItemToTopAsync(PlaylistId.Parse(playlistId), itemId, cancellationToken);

    /// <summary>Moves a playlist item occurrence to the last position (bottom) of the playlist.</summary>
    public Task MoveItemToBottomAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        _handler.MoveItemToBottomAsync(playlistId, itemId, cancellationToken);

    public Task MoveItemToBottomAsync(
        string playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken = default) =>
        MoveItemToBottomAsync(PlaylistId.Parse(playlistId), itemId, cancellationToken);

    /// <summary>Moves a playlist item occurrence to the specified 1-based position in the playlist.</summary>
    public Task MoveItemAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        int targetPosition,
        CancellationToken cancellationToken = default) =>
        _handler.MoveItemAsync(playlistId, itemId, targetPosition, cancellationToken);

    public Task MoveItemAsync(
        string playlistId,
        PlaylistItemId itemId,
        int targetPosition,
        CancellationToken cancellationToken = default) =>
        MoveItemAsync(PlaylistId.Parse(playlistId), itemId, targetPosition, cancellationToken);

    /// <summary>Applies an atomic batch of playlist edits configured via <see cref="PlaylistEditBuilder" /> in a single request.</summary>
    public Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(
        PlaylistId playlistId,
        Action<PlaylistEditBuilder> configure,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new PlaylistEditBuilder();
        configure(builder);
        return _handler.EditAsync(playlistId, builder.Operations, cancellationToken);
    }

    public Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(
        string playlistId,
        Action<PlaylistEditBuilder> configure,
        CancellationToken cancellationToken = default) =>
        EditAsync(PlaylistId.Parse(playlistId), configure, cancellationToken);

    /// <summary>Saves (bookmarks) another user's playlist to the authenticated user's library.</summary>
    public Task SaveAsync(PlaylistId playlistId, CancellationToken cancellationToken = default) =>
        _handler.SaveAsync(playlistId, cancellationToken);

    public Task SaveAsync(string playlistId, CancellationToken cancellationToken = default) =>
        SaveAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>Removes a saved playlist from the authenticated user's library.</summary>
    public Task UnsaveAsync(PlaylistId playlistId, CancellationToken cancellationToken = default) =>
        _handler.UnsaveAsync(playlistId, cancellationToken);

    public Task UnsaveAsync(string playlistId, CancellationToken cancellationToken = default) =>
        UnsaveAsync(PlaylistId.Parse(playlistId), cancellationToken);

    /// <summary>
    ///     Returns the authenticated user's playlists and indicates whether the specified video is already in each one.
    /// </summary>
    public Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(
        VideoId videoId,
        CancellationToken cancellationToken = default) =>
        _handler.GetMembershipsAsync([videoId], cancellationToken);

    public Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(
        string videoId,
        CancellationToken cancellationToken = default) =>
        GetMembershipsAsync(VideoId.Parse(videoId), cancellationToken);

    /// <summary>
    ///     Returns the authenticated user's playlists and indicates whether none, some, or all of the specified videos are in each one.
    /// </summary>
    public Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(
        IEnumerable<VideoId> videoIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return _handler.GetMembershipsAsync(videoIds as IReadOnlyList<VideoId> ?? videoIds.ToArray(), cancellationToken);
    }

    public Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(
        IEnumerable<string> videoIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        return GetMembershipsAsync(videoIds.Select(VideoId.Parse).ToArray(), cancellationToken);
    }
}
