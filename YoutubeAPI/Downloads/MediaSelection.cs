using YoutubeAPI.Models.Streams;

namespace YoutubeAPI.Downloads;

internal sealed record MediaSelection(IReadOnlyList<IStreamInfo> Streams, string Extension, bool NeedsFfmpeg)
{
    /// <summary>Height caps are strict; if none match, selection throws rather than silently exceeding the cap.</summary>
    internal static MediaSelection Select(StreamManifest manifest, DownloadOptions options, bool ffmpegAvailable)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(options);
        var format = NormalizeAudioFormat(options.AudioFormat);
        if (format is not null && options.Mode != DownloadMode.AudioOnly)
            throw new ArgumentException("AudioFormat requires AudioOnly mode.", nameof(options));
        if (options.EmbedSubtitles && format is ("mp3" or "opus" or "flac"))
            throw new ArgumentException("This audio format cannot embed subtitles. Write them as sidecars instead.", nameof(options));
        if (options.EmbedThumbnail && format == "opus")
            throw new ArgumentException("Opus thumbnail embedding is not supported. Write the thumbnail as a sidecar instead.", nameof(options));
        if (options.Mode == DownloadMode.AudioOnly)
        {
            var selectedAudio = manifest.AudioOnlyStreams.Where(s => options.AudioFilter?.Invoke(s) != false)
                .OrderByDescending(s => s.IsDefault).ThenByDescending(s => s.Bitrate).FirstOrDefault();
            if (selectedAudio is not null)
            {
                var needs = format is not null && !IsNativeFormat(selectedAudio, format) || options.EmbedThumbnail || options.EmbedSubtitles;
                if (needs && !ffmpegAvailable) throw MissingFfmpeg();
                var extension = format ?? AudioExtension(selectedAudio);
                if ((options.EmbedThumbnail || options.EmbedSubtitles) && extension == "webm") extension = "mkv";
                return new([selectedAudio], extension, needs);
            }
            if (options.AllowMuxedFallback && manifest.MuxedStreams.Where(s => options.AudioFilter?.Invoke(s) != false)
                    .OrderByDescending(s => s.Bitrate).FirstOrDefault() is { } audioFallbackMuxed)
            {
                if (!ffmpegAvailable) throw MissingFfmpeg();
                var extension = format ?? AudioExtension(audioFallbackMuxed);
                if ((options.EmbedThumbnail || options.EmbedSubtitles) && extension == "webm") extension = "mkv";
                return new([audioFallbackMuxed], extension, true);
            }
            throw new InvalidOperationException("No audio stream matches the requested filters.");
        }

        var processing = RequiresPostprocessing(options);
        var videos = manifest.GetAllVideoStreams().Where(s => options.VideoFilter?.Invoke(s) != false)
            .Where(s => options.MaxHeight is null || s.Height <= options.MaxHeight)
            .OrderByDescending(s => s.Height ?? 0).ThenByDescending(s => s.Framerate ?? 0)
            // Prefer efficient codecs only after display quality; bitrate is meaningful only within a codec family.
            .ThenBy(s => CodecRank(s.VideoCodec ?? s.Codecs ?? s.MimeType))
            .ThenByDescending(s => s.Bitrate).ToArray();
        if (videos.Length == 0)
            throw new InvalidOperationException(options.MaxHeight is null
                ? "No video stream matches the requested filters."
                : $"No video stream matches the requested filters at or below {options.MaxHeight}p.");

        var muxed = videos.OfType<MuxedStreamInfo>().Where(s => options.AudioFilter?.Invoke(s) != false)
            .OrderByDescending(s => s.Height ?? 0).ThenByDescending(s => s.Framerate ?? 0)
            .ThenBy(s => CodecRank(s.VideoCodec ?? s.Codecs ?? s.MimeType))
            .ThenByDescending(s => s.Bitrate).FirstOrDefault();
        if (options.PreferMuxed && muxed is not null && (!processing || ffmpegAvailable))
            return new([muxed], options.EmbedThumbnail ? "mkv" : muxed.Container, processing);

        var video = videos.OfType<VideoStreamInfo>().FirstOrDefault();
        var audio = manifest.AudioOnlyStreams.Where(s => options.AudioFilter?.Invoke(s) != false)
            .OrderByDescending(s => s.IsDefault).ThenByDescending(s => s.Bitrate).FirstOrDefault();
        if (video is not null && audio is not null && ffmpegAvailable)
            return new([video, audio], CompatibleContainer(video, audio, options), true);
        if (options.AllowMuxedFallback && muxed is not null && ffmpegAvailable)
            return new([muxed], options.EmbedThumbnail ? "mkv" : muxed.Container, processing);
        if (options.AllowMuxedFallback && muxed is not null && !processing)
            return new([muxed], muxed.Container, false);
        if ((video is not null && audio is not null || processing) && !ffmpegAvailable) throw MissingFfmpeg();
        throw new InvalidOperationException("No compatible video/audio stream selection is available. Allow muxed fallback or adjust the stream filters.");
    }

    private static bool RequiresPostprocessing(DownloadOptions options) =>
        options.Mode == DownloadMode.AudioOnly && options.AudioFormat is not null
        || options.EmbedSubtitles || options.EmbedThumbnail;

    private static int CodecRank(string? codec)
    {
        if (codec is null) return 4;
        if (codec.Contains("av01", StringComparison.OrdinalIgnoreCase)) return 0;
        if (codec.Contains("vp09", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("vp9", StringComparison.OrdinalIgnoreCase)) return 1;
        if (codec.Contains("avc1", StringComparison.OrdinalIgnoreCase)
            || codec.Contains("avc", StringComparison.OrdinalIgnoreCase)) return 2;
        return 3;
    }

    private static InvalidOperationException MissingFfmpeg() =>
        new("This selection requires ffmpeg. Set --ffmpeg-path, DownloadOptions.FfmpegPath, or YTAPI_FFMPEG_PATH, or install ffmpeg on PATH; otherwise use a native format and allow muxed fallback.");

    private static string CompatibleContainer(VideoStreamInfo video, AudioStreamInfo audio, DownloadOptions options)
    {
        var v = video.Container.ToLowerInvariant();
        var a = audio.Container.ToLowerInvariant();
        if (options.EmbedThumbnail || v != a && options.EmbedSubtitles) return "mkv";
        if (v == "mp4" && a == "mp4") return "mp4";
        if (v == "webm" && a == "webm") return "webm";
        return "mkv";
    }

    internal static string? NormalizeAudioFormat(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return null;
        var normalized = format.Trim().TrimStart('.').ToLowerInvariant();
        return normalized is "mp3" or "m4a" or "opus" or "flac" ? normalized : throw new ArgumentException("AudioFormat must be mp3, m4a, opus, or flac.", nameof(format));
    }

    private static string AudioExtension(IAudioStreamInfo stream) =>

        stream.Container.Equals("mp4", StringComparison.OrdinalIgnoreCase) ? "m4a" : stream.Container;

    private static bool IsNativeFormat(AudioStreamInfo stream, string format) => format switch
    {
        "m4a" => stream.Container.Equals("mp4", StringComparison.OrdinalIgnoreCase),
        "opus" => stream.AudioCodec?.Contains("opus", StringComparison.OrdinalIgnoreCase) == true
            && stream.Container.Equals("ogg", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
