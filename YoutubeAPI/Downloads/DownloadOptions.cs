using YoutubeAPI.Models.Live;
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
    /// <summary>Optional settings controlling live stream recording, wait-for-live, DVR start, and live chat archiving.</summary>
    public LiveDownloadOptions? Live { get; init; }
}

/// <summary>
///     Options controlling live broadcast recording and live chat / live chat replay archiving during downloads.
/// </summary>
public sealed record LiveDownloadOptions
{
    /// <summary>When <c>true</c> and DVR is available, start recording from the earliest available DVR segment rather than the live edge.</summary>
    public bool FromStart { get; init; }

    /// <summary>When <c>true</c> and the broadcast is upcoming, wait until it starts before recording.</summary>
    public bool WaitForLive { get; init; }

    /// <summary>Optional maximum time to wait for an upcoming broadcast to start.</summary>
    public TimeSpan? WaitTimeout { get; init; }

    /// <summary>Optional maximum media duration to record before cleanly finalizing the output.</summary>
    public TimeSpan? MaxDuration { get; init; }

    /// <summary>When <c>true</c>, archives live chat (during a live recording) or live chat replay (for a completed live stream) to a <c>.live_chat.ndjson</c> sidecar.</summary>
    public bool WriteLiveChat { get; init; }

    /// <summary>Selects the live chat filter view when <see cref="WriteLiveChat" /> is enabled. Defaults to <see cref="LiveChatMode.LiveChat" />.</summary>
    public LiveChatMode LiveChatMode { get; init; } = LiveChatMode.LiveChat;
}

public enum DownloadState
{
    Pending,
    Resolving,
    WaitingForLive,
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
    int? ActiveItag = null,
    TimeSpan? RecordedDuration = null);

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
