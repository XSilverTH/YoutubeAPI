using YoutubeAPI.Models.Streams;

namespace YoutubeAPI.Downloads;

public enum DownloadMode
{
    Combined,
    AudioOnly
}

public enum DownloadConflictPolicy
{
    Overwrite,
    Skip,
    Rename
}

public sealed record DownloadOptions
{
    public DownloadMode Mode { get; init; } = DownloadMode.Combined;
    public int? MaxHeight { get; init; }
    public string? AudioFormat { get; init; }
    public bool PreferMuxed { get; init; }
    public bool AllowMuxedFallback { get; init; } = true;
    public Func<IVideoStreamInfo, bool>? VideoFilter { get; init; }
    public Func<IAudioStreamInfo, bool>? AudioFilter { get; init; }
    public string? FfmpegPath { get; init; }
    public string OutputTemplate { get; init; } = "%(title)s [%(id)s].%(ext)s";
    public DownloadConflictPolicy ConflictPolicy { get; init; } = DownloadConflictPolicy.Rename;
    public IReadOnlyList<string>? SubtitleLanguages { get; init; }
    public bool WriteThumbnail { get; init; }
    public bool WriteStoryboards { get; init; }
    public bool WriteMetadata { get; init; }
    public bool EmbedSubtitles { get; init; }
    public bool EmbedThumbnail { get; init; }
    public int MaxRetries { get; init; } = 2;
    public bool KeepPartialOnInterruption { get; init; } = true;
}

public enum DownloadState
{
    Pending,
    Resolving,
    Downloading,
    Muxing,
    PostProcessing,
    Paused,
    Completed,
    Failed,
    Cancelled
}

public sealed record DownloadProgress(
    YoutubeAPI.Models.ValueTypes.VideoId VideoId,
    DownloadState State,
    long BytesDownloaded = 0,
    long? TotalBytes = null,
    double BytesPerSecond = 0,
    TimeSpan? Eta = null,
    int? ActiveItag = null);

public sealed record DownloadResult(
    YoutubeAPI.Models.ValueTypes.VideoId VideoId,
    string Path,
    bool Skipped,
    IReadOnlyList<string> Sidecars);

public sealed record DownloadBatchOptions
{
    public int Concurrency { get; init; } = 2;
    public bool FailFast { get; init; }
}
