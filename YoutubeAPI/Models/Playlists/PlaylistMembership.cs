using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Playlists;

/// <summary>
///     Describes whether one or more videos belong to one of the authenticated viewer's playlists.
/// </summary>
/// <param name="PlaylistId">The identifier of the playlist.</param>
/// <param name="Title">The title of the playlist.</param>
/// <param name="Privacy">The privacy status of the playlist, if supplied by YouTube.</param>
/// <param name="Status">Whether none, some, or all queried videos are in this playlist.</param>
public sealed record PlaylistMembership(
    PlaylistId PlaylistId,
    string Title,
    PlaylistPrivacy? Privacy,
    PlaylistMembershipStatus Status)
{
    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets whether all queried videos are present in this playlist.</summary>
    [JsonIgnore]
    public bool ContainsAll => Status == PlaylistMembershipStatus.All;

    /// <summary>Gets whether at least one queried video is present in this playlist.</summary>
    [JsonIgnore]
    public bool ContainsAny => Status is PlaylistMembershipStatus.Some or PlaylistMembershipStatus.All;

    /// <summary>Loads full metadata for this playlist.</summary>
    public Task<Playlist> GetDetailsAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetAsync(PlaylistId, cancellationToken);

    /// <summary>Adds a video to this playlist.</summary>
    public Task AddVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(PlaylistId, videoId, cancellationToken);

    /// <summary>Adds a video by ID or URL to this playlist.</summary>
    public Task AddVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.AddVideoAsync(PlaylistId, videoId, cancellationToken);

    /// <summary>Removes a video from this playlist by video ID.</summary>
    public Task RemoveVideoAsync(VideoId videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(PlaylistId, videoId, cancellationToken);

    /// <summary>Removes a video by ID or URL from this playlist.</summary>
    public Task RemoveVideoAsync(string videoId, CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.RemoveVideoAsync(PlaylistId, videoId, cancellationToken);
}
