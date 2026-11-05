namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents metadata and direct URL for a YouTube media stream.
/// </summary>
public interface IStreamInfo
{
    /// <summary>YouTube format identifier (itag).</summary>
    int Itag { get; }

    /// <summary>Direct stream URL.</summary>
    string Url { get; }

    /// <summary>Media container format (e.g. "mp4", "webm").</summary>
    string Container { get; }

    /// <summary>MIME type string (e.g. "video/mp4; codecs=\"avc1.640028\"").</summary>
    string MimeType { get; }

    /// <summary>Stream bitrate in bits per second.</summary>
    long Bitrate { get; }

    /// <summary>Total content length in bytes if known.</summary>
    long? ContentLength { get; }

    /// <summary>Codec specification string.</summary>
    string? Codecs { get; }
}
