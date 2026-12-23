using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Represents a video entry added to a playlist, including its newly assigned playlist occurrence identifier when returned by YouTube.
/// </summary>
/// <param name="VideoId">The video identifier that was added.</param>
/// <param name="ItemId">The unique playlist occurrence identifier assigned to this entry, or <c>null</c> if YouTube did not return one.</param>
public sealed record AddedPlaylistItem(
    VideoId VideoId,
    PlaylistItemId? ItemId);
