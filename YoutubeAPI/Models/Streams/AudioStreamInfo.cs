namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents an adaptive audio-only stream.
/// </summary>
public sealed record AudioStreamInfo(
    int Itag,
    string Url,
    string Container,
    string MimeType,
    long Bitrate,
    long? ContentLength,
    string? Codecs,
    string? AudioCodec,
    int? AudioSampleRate,
    int? AudioChannels,
    string? AudioQuality,
    bool IsDefault = true,
    string? AudioLanguage = null) : IAudioStreamInfo;
