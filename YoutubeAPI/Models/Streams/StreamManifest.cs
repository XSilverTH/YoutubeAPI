namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents the complete manifest of playable streams and closed captions for a video.
/// </summary>
public sealed class StreamManifest
{
    public StreamManifest(
        IReadOnlyList<MuxedStreamInfo> muxedStreams,
        IReadOnlyList<VideoStreamInfo> videoOnlyStreams,
        IReadOnlyList<AudioStreamInfo> audioOnlyStreams,
        IReadOnlyList<ClosedCaptionTrack> closedCaptions,
        TimeSpan? duration = null,
        DateTimeOffset? expiresAt = null,
        string? userAgent = null,
        string? hlsManifestUrl = null,
        string? dashManifestUrl = null,
        bool isLive = false,
        DateTimeOffset? availableAt = null)
    {
        MuxedStreams = muxedStreams ?? [];
        VideoOnlyStreams = videoOnlyStreams ?? [];
        AudioOnlyStreams = audioOnlyStreams ?? [];
        ClosedCaptions = closedCaptions ?? [];
        Duration = duration;
        ExpiresAt = expiresAt;
        UserAgent = userAgent;
        HlsManifestUrl = hlsManifestUrl;
        DashManifestUrl = dashManifestUrl;
        IsLive = isLive;
        AvailableAt = availableAt;
    }

    /// <summary>The matching User-Agent string to be used when streaming media chunks.</summary>
    public string? UserAgent { get; }

    /// <summary>The YouTube client profile that supplied the manifest, or <c>null</c> if unknown.</summary>
    public string? ClientProfile { get; init; }

    /// <summary>Whether this manifest came from an experimental fast-startup request, regardless of any remaining ad delay.</summary>
    public bool UsedExperimentalFastStartup { get; init; }

    /// <summary>HLS master playlist URL (commonly provided for live streams or Apple clients).</summary>
    public string? HlsManifestUrl { get; }

    /// <summary>MPEG-DASH manifest URL (commonly provided for live streams).</summary>
    public string? DashManifestUrl { get; }

    /// <summary>Whether the resolved media represents an active live broadcast.</summary>
    public bool IsLive { get; }

    /// <summary>Earliest timestamp when the stream URLs become available (e.g. after pre-roll ad delay), or <c>null</c> if immediately playable.</summary>
    public DateTimeOffset? AvailableAt { get; }
    /// <summary>Muxed streams containing both video and audio.</summary>
    public IReadOnlyList<MuxedStreamInfo> MuxedStreams { get; }

    /// <summary>Adaptive video-only streams.</summary>
    public IReadOnlyList<VideoStreamInfo> VideoOnlyStreams { get; }

    /// <summary>Adaptive audio-only streams.</summary>
    public IReadOnlyList<AudioStreamInfo> AudioOnlyStreams { get; }

    /// <summary>Available closed-caption and subtitle tracks.</summary>
    public IReadOnlyList<ClosedCaptionTrack> ClosedCaptions { get; }

    /// <summary>Duration of the media.</summary>
    public TimeSpan? Duration { get; }

    /// <summary>Expiry timestamp for the media stream URLs.</summary>
    public DateTimeOffset? ExpiresAt { get; }

    /// <summary>Returns all video-capable streams (both adaptive video-only and muxed).</summary>
    public IEnumerable<IVideoStreamInfo> GetAllVideoStreams()
    {
        return VideoOnlyStreams.Cast<IVideoStreamInfo>().Concat(MuxedStreams);
    }

    /// <summary>Returns all audio-capable streams (both adaptive audio-only and muxed).</summary>
    public IEnumerable<IAudioStreamInfo> GetAllAudioStreams()
    {
        return AudioOnlyStreams.Cast<IAudioStreamInfo>().Concat(MuxedStreams);
    }

    /// <summary>
    ///     Gets the highest-quality audio stream (prioritizing default/original track, Opus 251, then highest bitrate).
    /// </summary>
    public AudioStreamInfo? GetBestAudioStream()
    {
        if (AudioOnlyStreams.Count == 0) return null;

        return AudioOnlyStreams
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.Itag == 251)
            .ThenByDescending(a => a.AudioCodec?.Contains("opus", StringComparison.OrdinalIgnoreCase) == true)
            .ThenByDescending(a => a.Bitrate)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Gets the video stream matching the preferred quality, or the highest available if not found.
    ///     Supports labels like "1080p", "720p", "480p", "360p", or "Best".
    /// </summary>
    public IVideoStreamInfo? GetVideoStream(string? preferredQuality = null)
    {
        var allVideos = GetAllVideoStreams().ToList();
        if (allVideos.Count == 0) return null;

        if (string.IsNullOrWhiteSpace(preferredQuality) ||
            string.Equals(preferredQuality, "Best", StringComparison.OrdinalIgnoreCase))
        {
            return allVideos
                .OrderByDescending(v => v.Height ?? 0)
                .ThenByDescending(v => v.Framerate ?? 0)
                .ThenByDescending(v => v.Bitrate)
                .FirstOrDefault();
        }

        var targetHeight = ParseHeightFromQuality(preferredQuality);
        if (targetHeight.HasValue)
        {
            var matching = allVideos
                .Where(v => v.Height == targetHeight.Value)
                .OrderByDescending(v => v.Framerate ?? 0)
                .ThenByDescending(v => v.Bitrate)
                .FirstOrDefault();

            if (matching != null) return matching;

            var belowOrEqual = allVideos
                .Where(v => (v.Height ?? 0) <= targetHeight.Value)
                .OrderByDescending(v => v.Height ?? 0)
                .ThenByDescending(v => v.Bitrate)
                .FirstOrDefault();

            if (belowOrEqual != null) return belowOrEqual;
        }

        return allVideos
            .OrderByDescending(v => v.Height ?? 0)
            .ThenByDescending(v => v.Bitrate)
            .FirstOrDefault();
    }

    private static int? ParseHeightFromQuality(string quality)
    {
        var span = quality.AsSpan().Trim();
        var end = 0;
        while (end < span.Length && char.IsAsciiDigit(span[end])) end++;
        if (end > 0 && int.TryParse(span[..end], out var height)) return height;
        return null;
    }
}
