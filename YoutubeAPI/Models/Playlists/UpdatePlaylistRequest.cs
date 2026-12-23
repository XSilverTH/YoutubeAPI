using YoutubeAPI.Models.Enums;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Represents metadata changes to apply to an existing YouTube playlist.
///     Only non-null properties are updated.
/// </summary>
public sealed record UpdatePlaylistRequest
{
    /// <summary>Gets the new title for the playlist, or <c>null</c> to leave it unchanged.</summary>
    public string? Title { get; init; }

    /// <summary>
    ///     Gets the new description for the playlist, or <c>null</c> to leave it unchanged.
    ///     Use <see cref="string.Empty" /> to clear the description.
    /// </summary>
    public string? Description { get; init; }

    /// <summary>Gets the new privacy status for the playlist, or <c>null</c> to leave it unchanged.</summary>
    public PlaylistPrivacy? Privacy { get; init; }

    /// <summary>Gets whether at least one property has a pending change.</summary>
    public bool HasChanges => Title is not null || Description is not null || Privacy is not null;
}
