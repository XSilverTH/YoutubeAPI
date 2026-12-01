namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents a muxed YouTube stream containing both video and audio.
/// </summary>
public sealed record MuxedStreamInfo(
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
    string? VideoCodec,
    string? AudioCodec,
    int? AudioSampleRate,
    int? AudioChannels,
    string? AudioQuality,
    bool IsDefault = true,
    string? AudioLanguage = null) : IVideoStreamInfo, IAudioStreamInfo;
