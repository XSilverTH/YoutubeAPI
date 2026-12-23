using System.Text.Json.Serialization;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Live;

/// <summary>
///     Selects the live chat filter view.
/// </summary>
public enum LiveChatMode
{
    /// <summary>YouTube's default Top Chat view (may hide potential spam or low-priority messages).</summary>
    TopChat,

    /// <summary>All messages visible in Live Chat.</summary>
    LiveChat
}

/// <summary>
///     Options configuring live chat streaming or live chat replay retrieval.
/// </summary>
public sealed record LiveChatOptions
{
    /// <summary>Gets or sets which chat view to read. Defaults to <see cref="LiveChatMode.TopChat" />.</summary>
    public LiveChatMode Mode { get; init; } = LiveChatMode.TopChat;

    /// <summary>
    ///     Optional playback offset to seek to when reading live chat replay for a completed live stream.
    ///     Ignored for active live streams.
    /// </summary>
    public TimeSpan? StartOffset { get; init; }

    /// <summary>Whether to emit moderation events (deleted messages, author message removals). Defaults to <c>true</c>.</summary>
    public bool IncludeModerationEvents { get; init; } = true;

    /// <summary>Whether to emit system/viewer-engagement notices. Defaults to <c>true</c>.</summary>
    public bool IncludeSystemNotices { get; init; } = true;

    /// <summary>Minimum delay between live chat polls. Defaults to 500ms.</summary>
    public TimeSpan? MinPollInterval { get; init; }

    /// <summary>Maximum delay between live chat polls. Defaults to 15 seconds.</summary>
    public TimeSpan? MaxPollInterval { get; init; }
}

/// <summary>
///     Represents an author badge displayed in YouTube live chat (owner, moderator, member, verified, etc.).
/// </summary>
public sealed record LiveChatBadge(
    string Label,
    string? IconType,
    IReadOnlyList<Thumbnail> Thumbnails,
    bool IsOwner,
    bool IsModerator,
    bool IsMember,
    bool IsVerified);

/// <summary>
///     Represents the author of a YouTube live chat item.
/// </summary>
public sealed record LiveChatAuthor(
    ChannelId? ChannelId,
    string Name,
    IReadOnlyList<Thumbnail> Thumbnails,
    IReadOnlyList<LiveChatBadge> Badges,
    bool IsOwner,
    bool IsModerator,
    bool IsMember,
    bool IsVerified);

/// <summary>
///     Represents a standard or custom channel emoji inside a live chat message.
/// </summary>
public sealed record LiveChatEmoji(
    string EmojiId,
    string? Shortcut,
    string? AccessibilityLabel,
    bool IsCustomEmoji,
    IReadOnlyList<Thumbnail> Thumbnails);

/// <summary>
///     Represents a single text or emoji segment within a rich live chat message.
/// </summary>
public sealed record LiveChatMessageRun(
    string? Text,
    LiveChatEmoji? Emoji = null);

/// <summary>
///     Represents color styling returned by YouTube for Super Chats and Super Stickers as <c>#AARRGGBB</c> hex strings.
/// </summary>
public sealed record LiveChatColors(
    string? HeaderBackground = null,
    string? HeaderText = null,
    string? BodyBackground = null,
    string? BodyText = null,
    string? AuthorNameText = null,
    string? TimestampText = null);

/// <summary>
///     Represents one option in a live chat poll.
/// </summary>
public sealed record LiveChatPollChoice(
    string Text,
    double? VoteRatio = null,
    string? VotePercentage = null,
    bool IsSelected = false);

/// <summary>
///     Base type for polymorphic events emitted by YouTube live chat and live chat replay.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(LiveChatTextMessage), "text")]
[JsonDerivedType(typeof(LiveChatSuperChat), "superChat")]
[JsonDerivedType(typeof(LiveChatSuperSticker), "superSticker")]
[JsonDerivedType(typeof(LiveChatMembership), "membership")]
[JsonDerivedType(typeof(LiveChatGiftMembership), "giftMembership")]
[JsonDerivedType(typeof(LiveChatPinnedMessage), "pinnedMessage")]
[JsonDerivedType(typeof(LiveChatBannerRemoved), "bannerRemoved")]
[JsonDerivedType(typeof(LiveChatMessageDeleted), "messageDeleted")]
[JsonDerivedType(typeof(LiveChatAuthorMessagesDeleted), "authorMessagesDeleted")]
[JsonDerivedType(typeof(LiveChatModeChanged), "modeChanged")]
[JsonDerivedType(typeof(LiveChatPollUpdate), "pollUpdate")]
[JsonDerivedType(typeof(LiveChatPollClosed), "pollClosed")]
[JsonDerivedType(typeof(LiveChatSystemNotice), "systemNotice")]
public abstract record LiveChatEvent(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset);

/// <summary>A standard text/emoji message posted in live chat.</summary>
public sealed record LiveChatTextMessage(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    LiveChatAuthor Author,
    string Message,
    IReadOnlyList<LiveChatMessageRun> Runs)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>A paid Super Chat message.</summary>
public sealed record LiveChatSuperChat(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    LiveChatAuthor Author,
    string Message,
    IReadOnlyList<LiveChatMessageRun> Runs,
    string AmountText,
    decimal? Amount,
    string? Currency,
    LiveChatColors Colors)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>A paid Super Sticker message.</summary>
public sealed record LiveChatSuperSticker(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    LiveChatAuthor Author,
    string AmountText,
    decimal? Amount,
    string? Currency,
    IReadOnlyList<Thumbnail> StickerThumbnails,
    string? StickerAccessibilityLabel,
    LiveChatColors Colors)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>A new channel membership or membership milestone message.</summary>
public sealed record LiveChatMembership(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    LiveChatAuthor Author,
    string? HeaderText,
    string? Subtext,
    string? Message,
    IReadOnlyList<LiveChatMessageRun> Runs,
    bool IsMilestone)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>A gifted channel membership purchase or redemption announcement.</summary>
public sealed record LiveChatGiftMembership(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    LiveChatAuthor Author,
    string HeaderText,
    bool IsPurchaseAnnouncement,
    int? GiftCount)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>A message pinned to the top of live chat.</summary>
public sealed record LiveChatPinnedMessage(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string? BannerId,
    string? HeaderText,
    LiveChatEvent? Content)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Indicates that a previously pinned live chat banner was removed.</summary>
public sealed record LiveChatBannerRemoved(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string TargetBannerId)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Indicates that a specific chat message was deleted or retracted.</summary>
public sealed record LiveChatMessageDeleted(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string TargetMessageId,
    string? DeletedStateText)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Indicates that messages by a specific author were removed (timeout/ban).</summary>
public sealed record LiveChatAuthorMessagesDeleted(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    ChannelId? TargetChannelId,
    string? RawChannelId)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Indicates a live chat room mode change (slow mode, members-only, subscribers-only, etc.).</summary>
public sealed record LiveChatModeChanged(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string Text,
    string? Subtext)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Represents a live chat poll creation or vote-count update.</summary>
public sealed record LiveChatPollUpdate(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string? PollId,
    string Question,
    string? MetadataText,
    IReadOnlyList<LiveChatPollChoice> Choices,
    bool IsClosed)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>Indicates that a live chat poll or action panel was closed.</summary>
public sealed record LiveChatPollClosed(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string? TargetPanelId)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>An informational or viewer-engagement notice shown by YouTube in live chat.</summary>
public sealed record LiveChatSystemNotice(
    string? Id,
    DateTimeOffset? Timestamp,
    TimeSpan? VideoOffset,
    string Text)
    : LiveChatEvent(Id, Timestamp, VideoOffset);

/// <summary>
///     A connected live chat or live chat replay session for reading events and (when authenticated on an active broadcast)
///     sending messages without re-initializing chat metadata on every call.
/// </summary>
public sealed class LiveChatSession : IDisposable
{
    private readonly Func<CancellationToken, IAsyncEnumerable<LiveChatEvent>> _readEvents;
    private readonly Func<string, CancellationToken, Task<LiveChatTextMessage?>> _sendMessage;
    private bool _disposed;

    internal LiveChatSession(
        VideoId videoId,
        LiveChatMode mode,
        bool isReplay,
        bool canSendMessages,
        Func<CancellationToken, IAsyncEnumerable<LiveChatEvent>> readEvents,
        Func<string, CancellationToken, Task<LiveChatTextMessage?>> sendMessage)
    {
        VideoId = videoId;
        Mode = mode;
        IsReplay = isReplay;
        CanSendMessages = canSendMessages;
        _readEvents = readEvents;
        _sendMessage = sendMessage;
    }

    /// <summary>Gets the video identifier this chat session belongs to.</summary>
    public VideoId VideoId { get; }

    /// <summary>Gets the active chat view mode.</summary>
    public LiveChatMode Mode { get; }

    /// <summary>Gets whether this session reads live chat replay for a completed broadcast.</summary>
    public bool IsReplay { get; }

    /// <summary>Gets whether the current authenticated session has permission and parameters to send chat messages.</summary>
    public bool CanSendMessages { get; }

    /// <summary>Streams live chat or replay events until the stream ends or <paramref name="cancellationToken" /> is canceled.</summary>
    public IAsyncEnumerable<LiveChatEvent> ReadEventsAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _readEvents(cancellationToken);
    }

    /// <summary>Sends a text message into this active live chat session (requires authentication).</summary>
    public Task<LiveChatTextMessage?> SendMessageAsync(string message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _sendMessage(message, cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
    }
}
