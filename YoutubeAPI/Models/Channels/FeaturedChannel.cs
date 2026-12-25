using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Channels;

/// <summary>A channel the creator features on their channel Home tab.</summary>
/// <param name="Id">The featured channel's unique identifier.</param>
/// <param name="Title">The featured channel's name.</param>
/// <param name="Url">The canonical URL of the featured channel.</param>
/// <param name="Handle">The channel's handle, if supplied.</param>
/// <param name="Thumbnails">The available channel avatars.</param>
/// <param name="SubscriberCountText">The localized subscriber count displayed by YouTube, if supplied.</param>
public sealed record FeaturedChannel(
    ChannelId Id,
    string Title,
    Uri Url,
    string? Handle,
    IReadOnlyList<Thumbnail> Thumbnails,
    string? SubscriberCountText);
