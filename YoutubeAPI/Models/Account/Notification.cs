using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Account;

/// <summary>
///     Represents an item from the authenticated user's YouTube notification bell.
/// </summary>
/// <param name="Id">The unique notification identifier.</param>
/// <param name="Message">The human-readable notification message.</param>
/// <param name="SentText">The relative time label shown by YouTube (for example, "2 hours ago").</param>
/// <param name="SentAt">The approximate UTC timestamp derived from <paramref name="SentText" />, when parseable.</param>
/// <param name="IsRead">Whether YouTube currently marks this notification as read.</param>
/// <param name="ChannelAvatar">The sender or channel avatar thumbnail, when available.</param>
/// <param name="Thumbnails">Preview thumbnails associated with the notification (for example, the uploaded video's thumbnail).</param>
/// <param name="Target">The structured destination opened when clicking this notification, when available.</param>
/// <param name="SectionTitle">The optional section heading under which YouTube grouped this notification (for example, "Important" or "More notifications").</param>
/// <param name="CanMarkAsRead">Whether YouTube supplied an action to mark this notification as read.</param>
/// <param name="CanHide">Whether YouTube supplied an action to hide/dismiss this notification.</param>
/// <param name="CanMuteChannel">Whether YouTube supplied an action to turn off notifications from the sending channel.</param>
public sealed record Notification(
    NotificationId Id,
    string Message,
    string SentText,
    DateTimeOffset? SentAt,
    bool IsRead,
    Thumbnail? ChannelAvatar,
    IReadOnlyList<Thumbnail> Thumbnails,
    NotificationTarget? Target,
    string? SectionTitle = null,
    bool CanMarkAsRead = false,
    bool CanHide = false,
    bool CanMuteChannel = false)
{
    /// <summary>
    ///     Gets the destination URL for this notification, if available.
    /// </summary>
    [JsonIgnore]
    public Uri? Url => Target?.Url;

    [JsonIgnore]
    internal ModelState<NotificationActions> Actions { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }

    internal Notification(
        NotificationId id,
        string message,
        string sentText,
        DateTimeOffset? sentAt,
        bool isRead,
        Thumbnail? channelAvatar,
        IReadOnlyList<Thumbnail> thumbnails,
        NotificationTarget? target,
        string? sectionTitle,
        NotificationActions actions)
        : this(
            id,
            message,
            sentText,
            sentAt,
            isRead,
            channelAvatar,
            thumbnails,
            target,
            sectionTitle,
            actions.MarkAsRead is not null,
            actions.Hide is not null,
            actions.MuteChannel is not null)
    {
        Actions = new ModelState<NotificationActions>(actions);
    }

    /// <summary>
    ///     Marks this notification as read on YouTube. Requires authentication.
    /// </summary>
    public Task MarkAsReadAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Account.Notifications.MarkAsReadAsync(this, cancellationToken);

    /// <summary>
    ///     Hides (dismisses) this notification from the notification bell. Requires authentication.
    /// </summary>
    public Task HideAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Account.Notifications.HideAsync(this, cancellationToken);

    /// <summary>
    ///     Turns off notifications from the channel that sent this notification. Requires authentication.
    /// </summary>
    public Task MuteChannelAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Account.Notifications.MuteChannelAsync(this, cancellationToken);
}

internal enum NotificationActionKind
{
    RecordInteractions,
    ModifyChannelPreference,
    Feedback
}

internal sealed record NotificationAction(
    NotificationActionKind Kind,
    string Endpoint,
    string Payload,
    string? ChannelId = null,
    string? TrackingParams = null);

internal readonly record struct NotificationActions(
    NotificationAction? MarkAsRead,
    NotificationAction? Hide,
    NotificationAction? MuteChannel);
