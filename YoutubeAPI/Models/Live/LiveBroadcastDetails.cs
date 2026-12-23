using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Live;

/// <summary>
///     Describes the latency mode reported by YouTube for a live broadcast.
/// </summary>
public enum LiveLatencyMode
{
    /// <summary>Latency mode was not reported.</summary>
    Unknown,

    /// <summary>Normal live streaming latency.</summary>
    Normal,

    /// <summary>Low-latency live streaming.</summary>
    Low,

    /// <summary>Ultra-low-latency live streaming.</summary>
    UltraLow
}

/// <summary>
///     Represents live broadcast and premiere details for a video.
/// </summary>
/// <param name="State">The current broadcast lifecycle state.</param>
/// <param name="IsPremiere">Whether this broadcast is a YouTube Premiere rather than a regular live stream.</param>
/// <param name="ConcurrentViewers">The concurrent viewer count while live, or <c>null</c> if unavailable.</param>
/// <param name="ScheduledStartTime">The scheduled start time for an upcoming broadcast or premiere, if known.</param>
/// <param name="StartedAt">The actual broadcast start time, if reported by YouTube.</param>
/// <param name="EndedAt">The broadcast end time for a completed live stream, if reported by YouTube.</param>
/// <param name="IsDvrEnabled">Whether live DVR (rewinding within the live window) is enabled.</param>
/// <param name="MaxDvrDuration">The maximum DVR rewind window duration, if reported by YouTube.</param>
/// <param name="IsLowLatency">Whether the broadcast uses low-latency streaming.</param>
/// <param name="LatencyMode">The parsed latency mode for the broadcast.</param>
/// <param name="HasLiveChat">Whether live chat is available for this broadcast.</param>
/// <param name="HasLiveChatReplay">Whether live chat replay is available for this completed broadcast.</param>
/// <param name="HeartbeatInterval">YouTube's suggested poll/heartbeat interval while waiting for or monitoring the broadcast.</param>
/// <param name="OfflineMessage">Offline or countdown slate text supplied by YouTube for an upcoming or offline broadcast.</param>
public sealed record LiveBroadcastDetails(
    LiveBroadcastState State,
    bool IsPremiere = false,
    long? ConcurrentViewers = null,
    DateTimeOffset? ScheduledStartTime = null,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? EndedAt = null,
    bool IsDvrEnabled = false,
    TimeSpan? MaxDvrDuration = null,
    bool IsLowLatency = false,
    LiveLatencyMode LatencyMode = LiveLatencyMode.Unknown,
    bool HasLiveChat = false,
    bool HasLiveChatReplay = false,
    TimeSpan? HeartbeatInterval = null,
    string? OfflineMessage = null);

/// <summary>
///     A point-in-time snapshot of a live broadcast's availability and lifecycle state.
/// </summary>
public sealed record LiveStatusSnapshot(
    VideoId VideoId,
    LiveBroadcastState State,
    bool IsPremiere,
    DateTimeOffset? ScheduledStartTime,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    long? ConcurrentViewers,
    TimeSpan? SuggestedPollInterval,
    string? OfflineMessage,
    bool IsPlayable);

/// <summary>
///     A real-time metadata update emitted while watching an active live stream.
/// </summary>
public sealed record LiveMetadataUpdate(
    VideoId VideoId,
    long? ConcurrentViewers,
    string? ViewCountText,
    long? LikeCount,
    string? Title,
    string? Description,
    string? DateText,
    bool? IsLive,
    DateTimeOffset ObservedAt);

/// <summary>
///     Options controlling how <see cref="YoutubeAPI.Clients.ILiveClient.WaitUntilLiveAsync(VideoId, WaitUntilLiveOptions?, CancellationToken)" />
///     waits for an upcoming stream or premiere to go live.
/// </summary>
public sealed record WaitUntilLiveOptions
{
    /// <summary>
    ///     Maximum amount of time to wait before throwing <see cref="TimeoutException" />, or <c>null</c> to wait indefinitely.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    ///     Explicit polling interval override. When <c>null</c>, YouTube's suggested heartbeat interval is used
    ///     (bounded to a safe range).
    /// </summary>
    public TimeSpan? PollInterval { get; init; }

    /// <summary>
    ///     Optional progress sink invoked after each status check while waiting.
    /// </summary>
    public IProgress<LiveStatusSnapshot>? Progress { get; init; }
}
