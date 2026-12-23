using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Live;

/// <summary>
///     Identifies the streaming manifest protocol used by a live variant.
/// </summary>
public enum LiveStreamProtocol
{
    /// <summary>HTTP Live Streaming (HLS / M3U8).</summary>
    Hls,

    /// <summary>Dynamic Adaptive Streaming over HTTP (MPEG-DASH / MPD).</summary>
    Dash
}

/// <summary>
///     Represents a playable live video (or muxed audio+video) variant parsed from a live HLS or DASH manifest.
/// </summary>
public sealed record LiveVideoVariant(
    int? Itag,
    LiveStreamProtocol Protocol,
    Uri Url,
    int? Width,
    int? Height,
    double? Framerate,
    long? Bitrate,
    string? QualityLabel,
    string? Codecs,
    string? VideoCodec,
    string? AudioCodec,
    bool IsMuxed,
    string? AudioGroupId = null);

/// <summary>
///     Represents a playable live audio rendition parsed from a live HLS or DASH manifest.
/// </summary>
public sealed record LiveAudioVariant(
    int? Itag,
    LiveStreamProtocol Protocol,
    Uri Url,
    long? Bitrate,
    string? AudioCodec,
    string? Language,
    string? Name,
    bool IsDefault,
    string? GroupId = null);

/// <summary>
///     Represents one media segment inside a live HLS media playlist.
/// </summary>
public sealed record LiveMediaSegment(
    long Sequence,
    TimeSpan Duration,
    Uri Url,
    DateTimeOffset? ProgramDateTime = null,
    bool IsDiscontinuity = false);

/// <summary>
///     Represents a parsed HLS media playlist for a live stream variant.
/// </summary>
public sealed record LiveMediaPlaylist(
    Uri PlaylistUrl,
    long MediaSequence,
    TimeSpan TargetDuration,
    bool IsEnded,
    Uri? InitializationSegmentUrl,
    IReadOnlyList<LiveMediaSegment> Segments)
{
    /// <summary>Gets the sum of segment durations currently listed in this playlist window.</summary>
    [JsonIgnore]
    public TimeSpan TotalDuration
    {
        get
        {
            var ticks = 0L;
            foreach (var segment in Segments)
                ticks += segment.Duration.Ticks;
            return TimeSpan.FromTicks(ticks);
        }
    }
}

/// <summary>
///     Represents the resolved, parsed live streaming manifest for an active YouTube live broadcast,
///     including parsed HLS/DASH quality variants, DVR metadata, and closed caption tracks.
/// </summary>
public sealed class LiveStreamManifest
{
    public LiveStreamManifest(
        VideoId videoId,
        Uri? hlsManifestUrl,
        Uri? dashManifestUrl,
        IReadOnlyList<LiveVideoVariant> videoVariants,
        IReadOnlyList<LiveAudioVariant> audioVariants,
        IReadOnlyList<ClosedCaptionTrack> closedCaptions,
        string? userAgent = null,
        DateTimeOffset? expiresAt = null,
        bool isDvrEnabled = false,
        TimeSpan? dvrWindowDuration = null,
        TimeSpan? targetSegmentDuration = null,
        bool isLowLatency = false)
    {
        VideoId = videoId;
        HlsManifestUrl = hlsManifestUrl;
        DashManifestUrl = dashManifestUrl;
        VideoVariants = videoVariants ?? [];
        AudioVariants = audioVariants ?? [];
        ClosedCaptions = closedCaptions ?? [];
        UserAgent = userAgent;
        ExpiresAt = expiresAt;
        IsDvrEnabled = isDvrEnabled;
        DvrWindowDuration = dvrWindowDuration;
        TargetSegmentDuration = targetSegmentDuration;
        IsLowLatency = isLowLatency;
    }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    /// <summary>Gets the video identifier of the live broadcast.</summary>
    public VideoId VideoId { get; }

    /// <summary>Gets the HLS master playlist URL, if supplied by YouTube.</summary>
    public Uri? HlsManifestUrl { get; }

    /// <summary>Gets the MPEG-DASH MPD manifest URL, if supplied by YouTube.</summary>
    public Uri? DashManifestUrl { get; }

    /// <summary>Gets the matching User-Agent string to send when fetching playlists or segments.</summary>
    public string? UserAgent { get; }

    /// <summary>Gets the earliest expiry timestamp for the resolved manifest URLs, if known.</summary>
    public DateTimeOffset? ExpiresAt { get; }

    /// <summary>Gets whether DVR rewinding is enabled for this broadcast.</summary>
    public bool IsDvrEnabled { get; }

    /// <summary>Gets the DVR rewind window duration reported by the manifest or player, if known.</summary>
    public TimeSpan? DvrWindowDuration { get; }

    /// <summary>Gets the nominal media segment duration, if known.</summary>
    public TimeSpan? TargetSegmentDuration { get; }

    /// <summary>Gets whether the broadcast is configured for low-latency streaming.</summary>
    public bool IsLowLatency { get; }

    /// <summary>Gets the parsed video (and muxed audio+video) variants across HLS and DASH.</summary>
    public IReadOnlyList<LiveVideoVariant> VideoVariants { get; }

    /// <summary>Gets the parsed audio-only renditions across HLS and DASH.</summary>
    public IReadOnlyList<LiveAudioVariant> AudioVariants { get; }

    /// <summary>Gets available closed-caption tracks for this broadcast.</summary>
    public IReadOnlyList<ClosedCaptionTrack> ClosedCaptions { get; }

    /// <summary>
    ///     Selects the highest-quality video variant within optional height and protocol constraints.
    /// </summary>
    public LiveVideoVariant? GetBestVideoVariant(
        int? maxHeight = null,
        LiveStreamProtocol? protocol = null,
        bool preferMuxed = true)
    {
        IEnumerable<LiveVideoVariant> candidates = VideoVariants;
        if (protocol.HasValue)
            candidates = candidates.Where(v => v.Protocol == protocol.Value);

        var list = candidates.ToList();
        if (list.Count == 0)
            return null;

        if (maxHeight.HasValue)
        {
            var withinCap = list.Where(v => (v.Height ?? 0) <= maxHeight.Value).ToList();
            if (withinCap.Count > 0)
                list = withinCap;
        }

        return list
            .OrderByDescending(v => preferMuxed && v.IsMuxed)
            .ThenByDescending(v => v.Height ?? 0)
            .ThenByDescending(v => v.Framerate ?? 0)
            .ThenByDescending(v => v.Bitrate ?? 0)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Selects the highest-quality audio rendition matching an optional language and protocol.
    /// </summary>
    public LiveAudioVariant? GetBestAudioVariant(
        string? language = null,
        LiveStreamProtocol? protocol = null,
        string? groupId = null)
    {
        IEnumerable<LiveAudioVariant> candidates = AudioVariants;
        if (protocol.HasValue)
            candidates = candidates.Where(a => a.Protocol == protocol.Value);
        if (!string.IsNullOrWhiteSpace(groupId))
            candidates = candidates.Where(a => string.Equals(a.GroupId, groupId, StringComparison.Ordinal));

        var list = candidates.ToList();
        if (list.Count == 0)
            return null;

        if (!string.IsNullOrWhiteSpace(language))
        {
            var langMatches = list.Where(a =>
                a.Language is not null && a.Language.StartsWith(language, StringComparison.OrdinalIgnoreCase)).ToList();
            if (langMatches.Count > 0)
                list = langMatches;
        }

        return list
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.AudioCodec?.Contains("opus", StringComparison.OrdinalIgnoreCase) == true)
            .ThenByDescending(a => a.Bitrate ?? 0)
            .FirstOrDefault();
    }

    /// <summary>Fetches and parses the current HLS media playlist for a video variant.</summary>
    public Task<LiveMediaPlaylist> GetMediaPlaylistAsync(
        LiveVideoVariant variant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (variant.Protocol != LiveStreamProtocol.Hls)
            throw new NotSupportedException("Media playlist retrieval is only supported for HLS variants.");
        return Owner.RequireClient().Live.GetMediaPlaylistAsync(variant.Url, UserAgent, cancellationToken);
    }

    /// <summary>Fetches and parses the current HLS media playlist for an audio variant.</summary>
    public Task<LiveMediaPlaylist> GetMediaPlaylistAsync(
        LiveAudioVariant variant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(variant);
        if (variant.Protocol != LiveStreamProtocol.Hls)
            throw new NotSupportedException("Media playlist retrieval is only supported for HLS variants.");
        return Owner.RequireClient().Live.GetMediaPlaylistAsync(variant.Url, UserAgent, cancellationToken);
    }

    /// <summary>Re-resolves a fresh live stream manifest with renewed URLs.</summary>
    public Task<LiveStreamManifest> RefreshAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Live.GetStreamManifestAsync(VideoId, cancellationToken);
}
