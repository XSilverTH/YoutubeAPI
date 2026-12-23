namespace YoutubeAPI.Models.Enums;

/// <summary>
///     Indicates whether one or more videos are already contained in a playlist.
/// </summary>
public enum PlaylistMembershipStatus
{
    /// <summary>None of the queried videos are in the playlist.</summary>
    None,

    /// <summary>Some, but not all, of the queried videos are in the playlist.</summary>
    Some,

    /// <summary>All of the queried videos are in the playlist.</summary>
    All
}
