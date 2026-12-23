using YoutubeAPI.Exceptions;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

/// <summary>
///     Provides operations for reading and acting on the authenticated user's YouTube notification bell.
/// </summary>
public interface INotificationsClient
{
    /// <summary>
    ///     Gets the current unread notification badge count displayed on the YouTube notification bell,
    ///     without opening the notification menu or clearing the badge. Requires authentication.
    /// </summary>
    Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Retrieves the first page of notifications from the authenticated user's notification bell.
    ///     Requires authentication.
    /// </summary>
    Task<Page<Notification, NotificationsContinuation>> GetPageAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Retrieves the next page of notifications using a previously returned continuation token.
    ///     Requires authentication.
    /// </summary>
    Task<Page<Notification, NotificationsContinuation>> GetPageAsync(
        NotificationsContinuation continuation,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Streams notifications from the authenticated user's notification bell across pages.
    ///     Requires authentication.
    /// </summary>
    IAsyncEnumerable<Notification> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Marks the given notification as read on YouTube. Requires authentication.
    /// </summary>
    Task MarkAsReadAsync(Notification notification, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and marks it as read on YouTube. Requires authentication.
    /// </summary>
    Task MarkAsReadAsync(NotificationId notificationId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and marks it as read on YouTube. Requires authentication.
    /// </summary>
    Task MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Hides (dismisses) the given notification from the notification bell. Requires authentication.
    /// </summary>
    Task HideAsync(Notification notification, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and hides (dismisses) it from the notification bell.
    ///     Requires authentication.
    /// </summary>
    Task HideAsync(NotificationId notificationId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and hides (dismisses) it from the notification bell.
    ///     Requires authentication.
    /// </summary>
    Task HideAsync(string notificationId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Turns off notifications from the channel that sent the given notification. Requires authentication.
    /// </summary>
    Task MuteChannelAsync(Notification notification, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and turns off notifications from its sending channel.
    ///     Requires authentication.
    /// </summary>
    Task MuteChannelAsync(NotificationId notificationId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the notification with the given identifier and turns off notifications from its sending channel.
    ///     Requires authentication.
    /// </summary>
    Task MuteChannelAsync(string notificationId, CancellationToken cancellationToken = default);
}

/// <summary>
///     Provides operations for reading and acting on the authenticated user's YouTube notification bell.
/// </summary>
public sealed class YouTubeNotificationsClient : INotificationsClient
{
    private const int MaxLookupPages = 20;
    private readonly IYouTubeNotificationsHandler _handler;
    private readonly InnerTubeSession _session;

    internal YouTubeNotificationsClient(IYouTubeNotificationsHandler handler, InnerTubeSession session)
    {
        _handler = handler;
        _session = session;
    }

    /// <inheritdoc />
    public Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default) =>
        _handler.GetUnreadCountAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Page<Notification, NotificationsContinuation>> GetPageAsync(CancellationToken cancellationToken = default) =>
        _handler.GetPageAsync(cancellationToken);

    /// <inheritdoc />
    public Task<Page<Notification, NotificationsContinuation>> GetPageAsync(
        NotificationsContinuation continuation,
        CancellationToken cancellationToken = default) =>
        _handler.GetPageAsync(continuation, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<Notification> GetAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<Notification, NotificationsContinuation>(GetPageAsync, GetPageAsync, cancellationToken);

    /// <inheritdoc />
    public Task MarkAsReadAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _session.EnsureAuthenticated();
        var action = notification.Actions.Value.MarkAsRead
            ?? throw new InvalidOperationException("This notification does not support marking as read.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    /// <inheritdoc />
    public async Task MarkAsReadAsync(NotificationId notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await FindNotificationAsync(notificationId, cancellationToken).ConfigureAwait(false);
        await MarkAsReadAsync(notification, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task MarkAsReadAsync(string notificationId, CancellationToken cancellationToken = default) =>
        MarkAsReadAsync(NotificationId.Parse(notificationId), cancellationToken);

    /// <inheritdoc />
    public Task HideAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _session.EnsureAuthenticated();
        var action = notification.Actions.Value.Hide
            ?? throw new InvalidOperationException("This notification does not support hiding.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    /// <inheritdoc />
    public async Task HideAsync(NotificationId notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await FindNotificationAsync(notificationId, cancellationToken).ConfigureAwait(false);
        await HideAsync(notification, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task HideAsync(string notificationId, CancellationToken cancellationToken = default) =>
        HideAsync(NotificationId.Parse(notificationId), cancellationToken);

    /// <inheritdoc />
    public Task MuteChannelAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        _session.EnsureAuthenticated();
        var action = notification.Actions.Value.MuteChannel
            ?? throw new InvalidOperationException("This notification does not support muting its channel.");
        return _handler.PerformActionAsync(action, cancellationToken);
    }

    /// <inheritdoc />
    public async Task MuteChannelAsync(NotificationId notificationId, CancellationToken cancellationToken = default)
    {
        var notification = await FindNotificationAsync(notificationId, cancellationToken).ConfigureAwait(false);
        await MuteChannelAsync(notification, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task MuteChannelAsync(string notificationId, CancellationToken cancellationToken = default) =>
        MuteChannelAsync(NotificationId.Parse(notificationId), cancellationToken);

    private async Task<Notification> FindNotificationAsync(
        NotificationId notificationId,
        CancellationToken cancellationToken)
    {
        _session.EnsureAuthenticated();

        var page = await GetPageAsync(cancellationToken).ConfigureAwait(false);
        for (var pageIndex = 0; pageIndex < MaxLookupPages; pageIndex++)
        {
            foreach (var item in page.Items)
            {
                if (item.Id == notificationId)
                    return item;
            }

            if (page.Next is null)
                break;

            page = await GetPageAsync(page.Next, cancellationToken).ConfigureAwait(false);
        }

        throw new ResourceNotFoundException($"Notification '{notificationId.Value}' was not found.");
    }
}
