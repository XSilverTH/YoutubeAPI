namespace YoutubeAPI.Models.Videos;

/// <summary>
///     Represents the playback tracking endpoints returned by an InnerTube player response.
/// </summary>
/// <param name="PlaybackUrl">The videostats playback tracking URL (<c>videostatsPlaybackUrl.baseUrl</c>), or <c>null</c>.</param>
/// <param name="WatchtimeUrl">The videostats watchtime tracking URL (<c>videostatsWatchtimeUrl.baseUrl</c>), or <c>null</c>.</param>
/// <param name="DelayplayUrl">The videostats delayplay tracking URL (<c>videostatsDelayplayUrl.baseUrl</c>), or <c>null</c>.</param>
/// <param name="AtrUrl">The ATR tracking URL (<c>atrUrl.baseUrl</c>), or <c>null</c>.</param>
internal sealed record PlaybackTrackingInfo(
    Uri? PlaybackUrl,
    Uri? WatchtimeUrl,
    Uri? DelayplayUrl = null,
    Uri? AtrUrl = null,
    double AtrAfterSeconds = 5);
