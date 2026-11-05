namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents metadata for a video stream.
/// </summary>
public interface IVideoStreamInfo : IStreamInfo
{
    /// <summary>Video width in pixels.</summary>
    int? Width { get; }

    /// <summary>Video height in pixels.</summary>
    int? Height { get; }

    /// <summary>Video framerate in frames per second.</summary>
    int? Framerate { get; }

    /// <summary>Human-readable quality label (e.g. "1080p", "720p60").</summary>
    string? QualityLabel { get; }

    /// <summary>Video codec identifier (e.g. "avc1", "vp9", "av01").</summary>
    string? VideoCodec { get; }
}
