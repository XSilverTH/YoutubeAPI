namespace YoutubeAPI.Models.Enums;

/// <summary>
///     Identifies the high-level category of a YouTube playlist.
/// </summary>
public enum PlaylistKind
{
    /// <summary>A standard user- or channel-curated playlist.</summary>
    Standard,

    /// <summary>A podcast series playlist.</summary>
    Podcast,

    /// <summary>A structured course playlist.</summary>
    Course,

    /// <summary>A music album or release playlist.</summary>
    Album,

    /// <summary>An auto-generated YouTube Mix or radio playlist.</summary>
    Mix,

    /// <summary>The signed-in viewer's Watch Later playlist.</summary>
    WatchLater,

    /// <summary>The signed-in viewer's Liked Videos playlist.</summary>
    LikedVideos,

    /// <summary>A channel's auto-generated uploads playlist.</summary>
    ChannelUploads
}
