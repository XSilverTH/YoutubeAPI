namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents an adaptive video-only stream.
/// </summary>
public sealed record VideoStreamInfo(
    int Itag,
    string Url,
    string Container,
    string MimeType,
    long Bitrate,
    long? ContentLength,
    string? Codecs,
    int? Width,
    int? Height,
    int? Framerate,
    string? QualityLabel,
    string? VideoCodec) : IVideoStreamInfo;
