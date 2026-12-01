namespace YoutubeAPI.Models.Streams;

/// <summary>
///     Represents metadata for an audio stream.
/// </summary>
public interface IAudioStreamInfo : IStreamInfo
{
    /// <summary>Audio codec identifier (e.g. "opus", "mp4a").</summary>
    string? AudioCodec { get; }

    /// <summary>Audio sample rate in Hz (e.g. 48000, 44100).</summary>
    int? AudioSampleRate { get; }

    /// <summary>Number of audio channels (e.g. 2 for stereo).</summary>
    int? AudioChannels { get; }

    /// <summary>Audio quality label (e.g. "AUDIO_QUALITY_MEDIUM").</summary>
    string? AudioQuality { get; }

    /// <summary>Whether this is the default/original audio track.</summary>
    bool IsDefault => true;

    /// <summary>Audio track language or identifier if multi-language tracks are present.</summary>
    string? AudioLanguage => null;
}
