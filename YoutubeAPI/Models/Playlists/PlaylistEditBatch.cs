using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Builds an atomic batch of edits to apply to a YouTube playlist in a single request.
/// </summary>
public sealed class PlaylistEditBuilder
{
    private readonly List<PlaylistEditOperation> _operations = [];

    internal IReadOnlyList<PlaylistEditOperation> Operations => _operations;

    /// <summary>Gets the number of queued edit operations.</summary>
    public int Count => _operations.Count;

    /// <summary>Sets the playlist title.</summary>
    public PlaylistEditBuilder SetTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Playlist title cannot be empty or whitespace.", nameof(title));

        _operations.Add(new PlaylistEditOperation.SetTitle(title));
        return this;
    }

    /// <summary>Sets the playlist description. Pass an empty string to clear it.</summary>
    public PlaylistEditBuilder SetDescription(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        _operations.Add(new PlaylistEditOperation.SetDescription(description));
        return this;
    }

    /// <summary>Sets the playlist privacy status.</summary>
    public PlaylistEditBuilder SetPrivacy(PlaylistPrivacy privacy)
    {
        _operations.Add(new PlaylistEditOperation.SetPrivacy(privacy));
        return this;
    }

    /// <summary>Adds a video to the playlist.</summary>
    /// <param name="videoId">The video to add.</param>
    /// <param name="allowDuplicates">
    ///     When <c>true</c>, adds the video even if it already appears in the playlist; when <c>false</c>, asks YouTube to skip duplicates.
    /// </param>
    public PlaylistEditBuilder AddVideo(VideoId videoId, bool allowDuplicates = true)
    {
        _operations.Add(new PlaylistEditOperation.AddVideo(videoId, allowDuplicates));
        return this;
    }

    /// <summary>Adds a video by ID or URL to the playlist.</summary>
    public PlaylistEditBuilder AddVideo(string videoId, bool allowDuplicates = true) =>
        AddVideo(VideoId.Parse(videoId), allowDuplicates);

    /// <summary>Adds multiple videos to the playlist.</summary>
    public PlaylistEditBuilder AddVideos(IEnumerable<VideoId> videoIds, bool allowDuplicates = true)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        foreach (var videoId in videoIds)
            AddVideo(videoId, allowDuplicates);
        return this;
    }

    /// <summary>Adds multiple videos by ID or URL to the playlist.</summary>
    public PlaylistEditBuilder AddVideos(IEnumerable<string> videoIds, bool allowDuplicates = true)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        foreach (var videoId in videoIds)
            AddVideo(videoId, allowDuplicates);
        return this;
    }

    /// <summary>Copies all videos from another playlist into this playlist.</summary>
    public PlaylistEditBuilder AddPlaylist(PlaylistId sourcePlaylistId)
    {
        _operations.Add(new PlaylistEditOperation.AddPlaylist(sourcePlaylistId));
        return this;
    }

    /// <summary>Copies all videos from another playlist (by ID or URL) into this playlist.</summary>
    public PlaylistEditBuilder AddPlaylist(string sourcePlaylistId) =>
        AddPlaylist(PlaylistId.Parse(sourcePlaylistId));

    /// <summary>Removes a specific item occurrence from the playlist.</summary>
    public PlaylistEditBuilder RemoveItem(PlaylistItemId itemId)
    {
        _operations.Add(new PlaylistEditOperation.RemoveItem(itemId));
        return this;
    }

    /// <summary>Removes a specific item occurrence from the playlist.</summary>
    public PlaylistEditBuilder RemoveItem(PlaylistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Id is { } itemId)
            return RemoveItem(itemId);
        if (item.Video is { } video)
            return RemoveVideo(video.Id);

        throw new InvalidOperationException("This playlist item has neither an occurrence ID nor a video ID.");
    }

    /// <summary>Removes a video from the playlist by video ID.</summary>
    public PlaylistEditBuilder RemoveVideo(VideoId videoId)
    {
        _operations.Add(new PlaylistEditOperation.RemoveVideo(videoId));
        return this;
    }

    /// <summary>Removes a video by ID or URL from the playlist.</summary>
    public PlaylistEditBuilder RemoveVideo(string videoId) =>
        RemoveVideo(VideoId.Parse(videoId));

    /// <summary>Moves a playlist item occurrence immediately before another item occurrence.</summary>
    public PlaylistEditBuilder MoveItemBefore(PlaylistItemId itemId, PlaylistItemId beforeItemId)
    {
        _operations.Add(new PlaylistEditOperation.MoveBefore(itemId, beforeItemId));
        return this;
    }

    /// <summary>Moves a playlist item occurrence immediately before another item occurrence.</summary>
    public PlaylistEditBuilder MoveItemBefore(PlaylistItem item, PlaylistItem beforeItem)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(beforeItem);
        var itemId = item.Id ?? throw new InvalidOperationException("The source playlist item does not have an occurrence ID.");
        var beforeId = beforeItem.Id ?? throw new InvalidOperationException("The target playlist item does not have an occurrence ID.");
        return MoveItemBefore(itemId, beforeId);
    }

    /// <summary>Moves a playlist item occurrence immediately after another item occurrence.</summary>
    public PlaylistEditBuilder MoveItemAfter(PlaylistItemId itemId, PlaylistItemId afterItemId)
    {
        _operations.Add(new PlaylistEditOperation.MoveAfter(itemId, afterItemId));
        return this;
    }

    /// <summary>Moves a playlist item occurrence immediately after another item occurrence.</summary>
    public PlaylistEditBuilder MoveItemAfter(PlaylistItem item, PlaylistItem afterItem)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(afterItem);
        var itemId = item.Id ?? throw new InvalidOperationException("The source playlist item does not have an occurrence ID.");
        var afterId = afterItem.Id ?? throw new InvalidOperationException("The target playlist item does not have an occurrence ID.");
        return MoveItemAfter(itemId, afterId);
    }
}

internal abstract record PlaylistEditOperation
{
    internal sealed record SetTitle(string Title) : PlaylistEditOperation;
    internal sealed record SetDescription(string Description) : PlaylistEditOperation;
    internal sealed record SetPrivacy(PlaylistPrivacy Privacy) : PlaylistEditOperation;
    internal sealed record AddVideo(VideoId VideoId, bool AllowDuplicates) : PlaylistEditOperation;
    internal sealed record AddPlaylist(PlaylistId SourcePlaylistId) : PlaylistEditOperation;
    internal sealed record RemoveItem(PlaylistItemId ItemId) : PlaylistEditOperation;
    internal sealed record RemoveVideo(VideoId VideoId) : PlaylistEditOperation;
    internal sealed record MoveBefore(PlaylistItemId ItemId, PlaylistItemId BeforeItemId) : PlaylistEditOperation;
    internal sealed record MoveAfter(PlaylistItemId ItemId, PlaylistItemId AfterItemId) : PlaylistEditOperation;
}
