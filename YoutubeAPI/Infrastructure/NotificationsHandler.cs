using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed class NotificationsHandler(InnerTubeSession session) : IYouTubeNotificationsHandler
{
    private const string GetUnseenCountEndpoint = "notification/get_unseen_count";
    private const string GetNotificationMenuEndpoint = "notification/get_notification_menu";
    private const string RecordInteractionsEndpoint = "notification/record_interactions";
    private const string ModifyChannelPreferenceEndpoint = "notification/modify_channel_preference";
    private const string FeedbackEndpoint = "feedback";

    public async Task<int> GetUnreadCountAsync(CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            GetUnseenCountEndpoint,
            static _ => { },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        RejectIfLoggedOut(doc.RootElement, "notifications unread count");
        return ParseUnreadCount(doc.RootElement);
    }

    public async Task<Page<Notification, NotificationsContinuation>> GetPageAsync(CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var profileTask = session.GetActiveProfileIdAsync(cancellationToken);
        try
        {
            using var doc = await session.PostInnerTubeAsync(
                GetNotificationMenuEndpoint,
                static writer =>
                {
                    writer.WriteString("notificationsMenuRequestType", "NOTIFICATIONS_MENU_REQUEST_TYPE_INBOX");
                },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            RejectIfLoggedOut(doc.RootElement, "notifications menu");
            var profileId = await profileTask.ConfigureAwait(false);
            return ModelBinding.AttachPage(session.Owner, ParseNotificationsResponse(doc.RootElement, profileId));
        }
        catch
        {
            ObserveFaultedTask(profileTask);
            throw;
        }
    }

    public async Task<Page<Notification, NotificationsContinuation>> GetPageAsync(
        NotificationsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        await ValidateContinuationProfileAsync(continuation.ProfileId, cancellationToken).ConfigureAwait(false);

        using var doc = await session.PostInnerTubeAsync(
            GetNotificationMenuEndpoint,
            writer =>
            {
                writer.WriteString("ctoken", continuation.Token);
                WriteClickTracking(writer, continuation.TrackingParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        RejectIfLoggedOut(doc.RootElement, "notifications continuation");
        return ModelBinding.AttachPage(session.Owner, ParseNotificationsResponse(doc.RootElement, continuation.ProfileId));
    }

    public async Task PerformActionAsync(NotificationAction action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            action.Endpoint,
            writer =>
            {
                switch (action.Kind)
                {
                    case NotificationActionKind.RecordInteractions:
                        writer.WriteString("serializedRecordNotificationInteractionsRequest", action.Payload);
                        break;
                    case NotificationActionKind.ModifyChannelPreference:
                        writer.WriteString("params", action.Payload);
                        if (!string.IsNullOrWhiteSpace(action.ChannelId))
                            writer.WriteString("channelId", action.ChannelId);
                        break;
                    case NotificationActionKind.Feedback:
                        writer.WriteStartArray("feedbackTokens");
                        writer.WriteStringValue(action.Payload);
                        writer.WriteEndArray();
                        break;
                    default:
                        throw new YouTubeProtocolException($"Unsupported notification action kind '{action.Kind}'.");
                }

                WriteClickTracking(writer, action.TrackingParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        RejectIfLoggedOut(doc.RootElement, "notification action");

        if (action.Kind == NotificationActionKind.Feedback)
            ValidateFeedbackResponse(doc.RootElement);
    }

    internal static int ParseUnreadCount(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new YouTubeProtocolException("Unexpected response format from YouTube notifications unread count endpoint.");

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (action.ValueKind != JsonValueKind.Object)
                    continue;

                if (action.TryGetProperty("updateNotificationsUnseenCountAction", out var updateAction) &&
                    updateAction.ValueKind == JsonValueKind.Object)
                {
                    if (TryReadCount(updateAction, "unseenCount", out var actionCount))
                        return actionCount;

                    if (TryReadCountText(updateAction, "unseenCountText", out var textCount))
                        return textCount;

                    return 0;
                }
            }
        }

        if (TryReadCount(root, "unseenCount", out var rootCount))
            return rootCount;

        if (TryReadCountText(root, "unseenCountText", out var rootTextCount))
            return rootTextCount;

        if (root.TryGetProperty("responseContext", out _))
            return 0;

        throw new YouTubeProtocolException("YouTube did not return a recognizable notifications unread count.");
    }

    internal static Page<Notification, NotificationsContinuation> ParseNotificationsResponse(
        JsonElement root,
        string? profileId)
    {
        var items = new List<Notification>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectNotifications(root, items, null, ref continuationToken, ref trackingParams);

        NotificationsContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new NotificationsContinuation(continuationToken, profileId, trackingParams);

        return new Page<Notification, NotificationsContinuation>(items, next);
    }

    private static void CollectNotifications(
        JsonElement element,
        List<Notification> items,
        string? currentSectionTitle,
        ref string? continuationToken,
        ref string? trackingParams)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectNotifications(item, items, currentSectionTitle, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok) && string.IsNullOrEmpty(continuationToken))
        {
            continuationToken = tok;
            trackingParams = trk;
        }

        if (element.TryGetProperty("notificationRenderer", out var nr))
        {
            var notification = ParseNotificationRenderer(nr, currentSectionTitle);
            if (notification is not null)
                items.Add(notification);
            return;
        }

        if (element.TryGetProperty("multiPageMenuNotificationSectionRenderer", out var mpmnsr))
        {
            var sectionTitle = ExtractSectionTitle(mpmnsr) ?? currentSectionTitle;
            if (mpmnsr.TryGetProperty("items", out var sectionItems))
                CollectNotifications(sectionItems, items, sectionTitle, ref continuationToken, ref trackingParams);
            if (mpmnsr.TryGetProperty("contents", out var sectionContents))
                CollectNotifications(sectionContents, items, sectionTitle, ref continuationToken, ref trackingParams);
            if (mpmnsr.TryGetProperty("continuations", out var sectionConts))
                CollectNotifications(sectionConts, items, sectionTitle, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.TryGetProperty("notificationSectionRenderer", out var nsr))
        {
            var sectionTitle = ExtractSectionTitle(nsr) ?? currentSectionTitle;
            if (nsr.TryGetProperty("items", out var sectionItems))
                CollectNotifications(sectionItems, items, sectionTitle, ref continuationToken, ref trackingParams);
            if (nsr.TryGetProperty("contents", out var sectionContents))
                CollectNotifications(sectionContents, items, sectionTitle, ref continuationToken, ref trackingParams);
            if (nsr.TryGetProperty("continuations", out var sectionConts))
                CollectNotifications(sectionConts, items, sectionTitle, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.TryGetProperty("actions", out var actions))
            CollectNotifications(actions, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("openPopupAction", out var openPopup))
            CollectNotifications(openPopup, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("popup", out var popup))
            CollectNotifications(popup, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("multiPageMenuRenderer", out var mpmr))
            CollectNotifications(mpmr, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("sections", out var sections))
            CollectNotifications(sections, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("contents", out var contents))
            CollectNotifications(contents, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("items", out var listItems))
            CollectNotifications(listItems, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuations", out var continuations))
            CollectNotifications(continuations, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
            CollectNotifications(isr, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("onResponseReceivedActions", out var onRespActions))
            CollectNotifications(onRespActions, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectNotifications(acia, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var rcic))
            CollectNotifications(rcic, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectNotifications(ci, items, currentSectionTitle, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationContents", out var cc))
            CollectNotifications(cc, items, currentSectionTitle, ref continuationToken, ref trackingParams);
    }

    private static string? ExtractSectionTitle(JsonElement sectionElement)
    {
        var title = sectionElement.GetText("notificationSectionTitle");
        if (string.IsNullOrWhiteSpace(title))
            title = sectionElement.GetText("title");
        if (string.IsNullOrWhiteSpace(title))
            title = sectionElement.GetText("header");

        return string.IsNullOrWhiteSpace(title) ? null : title.Trim();
    }

    private static Notification? ParseNotificationRenderer(JsonElement nr, string? sectionTitle)
    {
        if (nr.ValueKind != JsonValueKind.Object)
            return null;

        var rawId = nr.TryGetProperty("notificationId", out var idEl) && idEl.ValueKind == JsonValueKind.String
            ? idEl.GetString()
            : null;
        if (!NotificationId.TryParse(rawId, out var id))
            return null;

        var message = nr.GetText("shortMessage");
        if (string.IsNullOrWhiteSpace(message))
            message = nr.GetText("text");
        if (string.IsNullOrWhiteSpace(message))
            message = nr.GetText("title");

        var sentText = nr.GetText("sentTimeText");
        if (string.IsNullOrWhiteSpace(sentText))
            sentText = nr.GetText("timeStatusText");
        if (string.IsNullOrWhiteSpace(sentText))
            sentText = nr.GetText("publishedTimeText");

        var sentAt = InnerTubeElement.ParseRelativeDate(sentText);

        var isRead = nr.TryGetProperty("read", out var readEl) &&
                     readEl.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                     readEl.GetBoolean();

        Thumbnail? channelAvatar = null;
        if (nr.TryGetProperty("thumbnail", out var avatarEl))
        {
            var avatars = avatarEl.GetThumbnails(string.Empty);
            if (avatars.Count > 0)
                channelAvatar = avatars[0];
        }

        IReadOnlyList<Thumbnail> thumbnails = [];
        if (nr.TryGetProperty("videoThumbnail", out var videoThumbEl))
            thumbnails = videoThumbEl.GetThumbnails(string.Empty);
        else if (nr.TryGetProperty("contentThumbnail", out var contentThumbEl))
            thumbnails = contentThumbEl.GetThumbnails(string.Empty);

        NotificationTarget? target = null;
        if (nr.TryGetProperty("navigationEndpoint", out var navEndpoint))
            target = ParseTarget(navEndpoint);

        var actions = ParseActions(nr);

        return new Notification(
            id,
            message,
            sentText,
            sentAt,
            isRead,
            channelAvatar,
            thumbnails,
            target,
            sectionTitle,
            actions);
    }

    private static NotificationTarget? ParseTarget(JsonElement endpoint)
    {
        if (endpoint.ValueKind != JsonValueKind.Object)
            return null;

        var webUrl = ExtractWebCommandUrl(endpoint);
        var linkedCommentId = ExtractLinkedCommentId(webUrl);

        if (endpoint.TryGetProperty("watchEndpoint", out var watchEp) && watchEp.ValueKind == JsonValueKind.Object)
        {
            var videoIdStr = watchEp.TryGetProperty("videoId", out var vidEl) && vidEl.ValueKind == JsonValueKind.String
                ? vidEl.GetString()
                : null;
            var playlistIdStr = watchEp.TryGetProperty("playlistId", out var plEl) && plEl.ValueKind == JsonValueKind.String
                ? plEl.GetString()
                : null;

            if (VideoId.TryParse(videoIdStr, out var videoId))
            {
                TimeSpan? start = null;
                if (watchEp.TryGetProperty("startTimeSeconds", out var startEl))
                    start = ParseSeconds(startEl);

                var url = webUrl ?? new Uri($"https://www.youtube.com/watch?v={videoId.Value}");
                return new VideoNotificationTarget(videoId, start, linkedCommentId) { Url = url };
            }

            if (PlaylistId.TryParse(playlistIdStr, out var watchPlaylistId))
            {
                var url = webUrl ?? new Uri($"https://www.youtube.com/playlist?list={watchPlaylistId.Value}");
                return new PlaylistNotificationTarget(watchPlaylistId) { Url = url };
            }
        }

        if (endpoint.TryGetProperty("reelWatchEndpoint", out var reelEp) && reelEp.ValueKind == JsonValueKind.Object)
        {
            var videoIdStr = reelEp.TryGetProperty("videoId", out var vidEl) && vidEl.ValueKind == JsonValueKind.String
                ? vidEl.GetString()
                : null;
            if (VideoId.TryParse(videoIdStr, out var videoId))
            {
                var url = webUrl ?? new Uri($"https://www.youtube.com/shorts/{videoId.Value}");
                return new VideoNotificationTarget(videoId, null, linkedCommentId) { Url = url };
            }
        }

        if (endpoint.TryGetProperty("browseEndpoint", out var browseEp) && browseEp.ValueKind == JsonValueKind.Object)
        {
            var canonicalUrl = browseEp.TryGetProperty("canonicalBaseUrl", out var cbuEl) &&
                               cbuEl.ValueKind == JsonValueKind.String
                ? ToAbsoluteYouTubeUri(cbuEl.GetString())
                : null;
            var effectiveUrl = webUrl ?? canonicalUrl;
            linkedCommentId ??= ExtractLinkedCommentId(effectiveUrl);

            if (effectiveUrl is not null && PostId.TryParse(effectiveUrl.AbsoluteUri, out var postId))
                return new PostNotificationTarget(postId, linkedCommentId) { Url = effectiveUrl };

            var browseId = browseEp.TryGetProperty("browseId", out var bidEl) && bidEl.ValueKind == JsonValueKind.String
                ? bidEl.GetString()
                : null;

            if (!string.IsNullOrWhiteSpace(browseId))
            {
                if (browseId.StartsWith("VL", StringComparison.Ordinal) &&
                    PlaylistId.TryParse(browseId[2..], out var playlistId))
                {
                    var url = effectiveUrl ?? new Uri($"https://www.youtube.com/playlist?list={playlistId.Value}");
                    return new PlaylistNotificationTarget(playlistId) { Url = url };
                }

                if (ChannelId.TryParse(browseId, out var channelId))
                {
                    var url = effectiveUrl ?? new Uri($"https://www.youtube.com/channel/{channelId.Value}");
                    return new ChannelNotificationTarget(channelId) { Url = url };
                }
            }

            if (effectiveUrl is not null)
                return new UrlNotificationTarget(effectiveUrl);
        }

        if (endpoint.TryGetProperty("urlEndpoint", out var urlEp) &&
            urlEp.ValueKind == JsonValueKind.Object &&
            urlEp.TryGetProperty("url", out var rawUrlEl) &&
            rawUrlEl.ValueKind == JsonValueKind.String &&
            ToAbsoluteYouTubeUri(rawUrlEl.GetString()) is { } targetUri)
            return new UrlNotificationTarget(targetUri);

        if (endpoint.TryGetProperty("commandExecutorCommand", out var executor) &&
            executor.TryGetProperty("commands", out var commands) &&
            commands.ValueKind == JsonValueKind.Array)
        {
            foreach (var cmd in commands.EnumerateArray())
            {
                var nested = ParseTarget(cmd);
                if (nested is not null)
                    return nested;
            }
        }

        return webUrl is not null ? new UrlNotificationTarget(webUrl) : null;
    }

    private static NotificationActions ParseActions(JsonElement nr)
    {
        NotificationAction? markAsRead = null;
        if (nr.TryGetProperty("recordClickEndpoint", out var recordClick))
            markAsRead = ExtractNotificationAction(recordClick);

        if (markAsRead is null && nr.TryGetProperty("markAsReadEndpoint", out var markReadEp))
            markAsRead = ExtractNotificationAction(markReadEp);

        if (markAsRead is null && nr.TryGetProperty("navigationEndpoint", out var navEp))
            markAsRead = ExtractNotificationAction(navEp);

        NotificationAction? hide = null;
        NotificationAction? muteChannel = null;

        if (nr.TryGetProperty("contextualMenu", out var contextualMenu))
            CollectContextualMenuActions(contextualMenu, ref hide, ref muteChannel);

        return new NotificationActions(markAsRead, hide, muteChannel);
    }

    private static void CollectContextualMenuActions(
        JsonElement element,
        ref NotificationAction? hide,
        ref NotificationAction? muteChannel)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectContextualMenuActions(item, ref hide, ref muteChannel);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (element.TryGetProperty("menuServiceItemRenderer", out var msir))
        {
            ClassifyMenuItem(msir, ref hide, ref muteChannel);
            return;
        }

        if (element.TryGetProperty("menuNavigationItemRenderer", out var mnir))
        {
            ClassifyMenuItem(mnir, ref hide, ref muteChannel);
            return;
        }

        if (element.TryGetProperty("listItemViewModel", out var livm))
        {
            ClassifyMenuItem(livm, ref hide, ref muteChannel);
            return;
        }

        foreach (var propName in new[] { "menuRenderer", "menuPopupRenderer", "items", "contents", "listItems" })
        {
            if (element.TryGetProperty(propName, out var child))
                CollectContextualMenuActions(child, ref hide, ref muteChannel);
        }
    }

    private static void ClassifyMenuItem(
        JsonElement item,
        ref NotificationAction? hide,
        ref NotificationAction? muteChannel)
    {
        var action = ExtractNotificationAction(item);
        if (action is null)
            return;

        var iconType = item.GetPropertyOrDefault("icon").TryGetProperty("iconType", out var iconEl) &&
                       iconEl.ValueKind == JsonValueKind.String
            ? iconEl.GetString()
            : null;
        var label = item.GetText("text");
        if (string.IsNullOrWhiteSpace(label))
            label = item.GetText("title");

        if (muteChannel is null && IsMuteChannelMenuItem(action, iconType, label))
        {
            muteChannel = action;
            return;
        }

        if (hide is null && IsHideMenuItem(iconType, label))
            hide = action;
    }

    private static bool IsHideMenuItem(string? iconType, string label)
    {
        if (!string.IsNullOrWhiteSpace(iconType) &&
            (iconType.Equals("EYE_OFF", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("NOT_INTERESTED", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("REMOVE_CIRCLE_OUTLINE", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("HIDE", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("DELETE", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("CLOSE", StringComparison.OrdinalIgnoreCase)))
            return true;

        return label.Contains("hide", StringComparison.OrdinalIgnoreCase) ||
               label.Contains("dismiss", StringComparison.OrdinalIgnoreCase) ||
               label.Contains("remove", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMuteChannelMenuItem(NotificationAction action, string? iconType, string label)
    {
        if (action.Kind == NotificationActionKind.ModifyChannelPreference)
            return true;

        if (!string.IsNullOrWhiteSpace(iconType) &&
            (iconType.Equals("NOTIFICATIONS_OFF", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("MUTE", StringComparison.OrdinalIgnoreCase) ||
             iconType.Equals("BLOCK", StringComparison.OrdinalIgnoreCase)))
            return true;

        return label.Contains("turn off", StringComparison.OrdinalIgnoreCase) ||
               label.Contains("mute", StringComparison.OrdinalIgnoreCase);
    }

    private static NotificationAction? ExtractNotificationAction(JsonElement element, int depth = 0)
    {
        if (depth > 8 || element.ValueKind != JsonValueKind.Object)
            return null;

        var trackingParams = element.TryGetProperty("clickTrackingParams", out var ctp) &&
                             ctp.ValueKind == JsonValueKind.String
            ? ctp.GetString()
            : element.TryGetProperty("trackingParams", out var tp) && tp.ValueKind == JsonValueKind.String
                ? tp.GetString()
                : null;

        if (element.TryGetProperty("recordNotificationInteractionsEndpoint", out var rnie) &&
            rnie.ValueKind == JsonValueKind.Object &&
            rnie.TryGetProperty("serializedInteractionsRequest", out var sir) &&
            sir.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(sir.GetString()))
        {
            var endpoint = ExtractEndpointPath(element, RecordInteractionsEndpoint);
            return new NotificationAction(
                NotificationActionKind.RecordInteractions,
                endpoint,
                sir.GetString()!,
                TrackingParams: trackingParams);
        }

        if (element.TryGetProperty("modifyChannelNotificationPreferenceEndpoint", out var mcnpe) &&
            mcnpe.ValueKind == JsonValueKind.Object &&
            mcnpe.TryGetProperty("params", out var prefParams) &&
            prefParams.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(prefParams.GetString()))
        {
            var endpoint = ExtractEndpointPath(element, ModifyChannelPreferenceEndpoint);
            var channelId = mcnpe.TryGetProperty("channelId", out var chEl) && chEl.ValueKind == JsonValueKind.String
                ? chEl.GetString()
                : null;
            return new NotificationAction(
                NotificationActionKind.ModifyChannelPreference,
                endpoint,
                prefParams.GetString()!,
                channelId,
                trackingParams);
        }

        if (element.TryGetProperty("feedbackEndpoint", out var fe) &&
            fe.ValueKind == JsonValueKind.Object &&
            fe.TryGetProperty("feedbackToken", out var ft) &&
            ft.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(ft.GetString()))
        {
            var endpoint = ExtractEndpointPath(element, FeedbackEndpoint);
            return new NotificationAction(
                NotificationActionKind.Feedback,
                endpoint,
                ft.GetString()!,
                TrackingParams: trackingParams);
        }

        if (element.TryGetProperty("commandExecutorCommand", out var executor) &&
            executor.TryGetProperty("commands", out var commands) &&
            commands.ValueKind == JsonValueKind.Array)
        {
            foreach (var command in commands.EnumerateArray())
            {
                var nested = ExtractNotificationAction(command, depth + 1);
                if (nested is not null)
                    return nested;
            }
        }

        foreach (var prop in new[] { "serviceEndpoint", "navigationEndpoint", "onTap", "innertubeCommand", "commandContext", "rendererContext" })
        {
            if (element.TryGetProperty(prop, out var child))
            {
                var nested = ExtractNotificationAction(child, depth + 1);
                if (nested is not null)
                    return nested;
            }
        }

        return null;
    }

    private static string ExtractEndpointPath(JsonElement container, string defaultEndpoint)
    {
        var apiUrl = container.GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata")
            .GetPropertyOrDefault("apiUrl");

        if (apiUrl.ValueKind == JsonValueKind.String && apiUrl.GetString() is { } raw && !string.IsNullOrWhiteSpace(raw))
        {
            if (raw.StartsWith("/youtubei/v1/", StringComparison.OrdinalIgnoreCase))
                return raw["/youtubei/v1/".Length..].TrimStart('/');
            if (raw.StartsWith('/'))
                return raw.TrimStart('/');
        }

        return defaultEndpoint;
    }

    private static Uri? ExtractWebCommandUrl(JsonElement endpoint)
    {
        var urlEl = endpoint.GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata")
            .GetPropertyOrDefault("url");

        return urlEl.ValueKind == JsonValueKind.String
            ? ToAbsoluteYouTubeUri(urlEl.GetString())
            : null;
    }

    private static Uri? ToAbsoluteYouTubeUri(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return null;

        var trimmed = rawUrl.Trim();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
            trimmed = "https:" + trimmed;
        else if (trimmed.StartsWith('/'))
            trimmed = "https://www.youtube.com" + trimmed;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ? uri : null;
    }

    private static CommentId? ExtractLinkedCommentId(Uri? uri)
    {
        if (uri is null || string.IsNullOrEmpty(uri.Query))
            return null;

        var query = YouTubeUrlParser.ParseQueryString(uri.Query);
        return query.TryGetValue("lc", out var lc) && CommentId.TryParse(lc, out var commentId)
            ? commentId
            : null;
    }

    private static TimeSpan? ParseSeconds(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) &&
            double.IsFinite(number) && number >= 0)
            return TimeSpan.FromSeconds(number);

        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
            double.IsFinite(parsed) && parsed >= 0)
            return TimeSpan.FromSeconds(parsed);

        return null;
    }

    private static bool TryReadCount(JsonElement container, string propertyName, out int count)
    {
        count = 0;
        if (!container.TryGetProperty(propertyName, out var prop))
            return false;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var num) && num >= 0)
        {
            count = num;
            return true;
        }

        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= 0)
        {
            count = parsed;
            return true;
        }

        return false;
    }

    private static bool TryReadCountText(JsonElement container, string propertyName, out int count)
    {
        count = 0;
        if (!container.TryGetProperty(propertyName, out var prop))
            return false;

        var text = prop.GetText(string.Empty).Trim().TrimEnd('+');
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0)
        {
            count = parsed;
            return true;
        }

        return false;
    }

    private static void WriteClickTracking(Utf8JsonWriter writer, string? trackingParams)
    {
        if (string.IsNullOrEmpty(trackingParams))
            return;

        writer.WriteStartObject("clickTracking");
        writer.WriteString("clickTrackingParams", trackingParams);
        writer.WriteEndObject();
    }

    private static void ValidateFeedbackResponse(JsonElement root)
    {
        var processed = false;
        if (root.TryGetProperty("feedbackResponses", out var responses) && responses.ValueKind == JsonValueKind.Array)
        {
            foreach (var resp in responses.EnumerateArray())
            {
                if (resp.TryGetProperty("isProcessed", out var ip) && ip.ValueKind == JsonValueKind.True &&
                    ip.GetBoolean())
                    processed = true;
                else
                    throw new YouTubeRequestException("YouTube reported notification feedback was not processed.",
                        FeedbackEndpoint);
            }
        }

        if (!processed)
            throw new YouTubeRequestException("YouTube did not confirm notification feedback processing.",
                FeedbackEndpoint);
    }

    private void RejectIfLoggedOut(JsonElement root, string operation)
    {
        if (!InnerTubeSession.HasExplicitLoggedOut(root))
            return;

        session.InvalidateProfile();
        throw new AuthenticationExpiredException(
            $"YouTube explicitly reported the account as logged out while requesting {operation}.");
    }

    private async Task ValidateContinuationProfileAsync(
        string? continuationProfileId,
        CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        if (string.IsNullOrEmpty(continuationProfileId))
            return;

        var currentProfileId = await session.GetActiveProfileIdAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(currentProfileId) &&
            !string.Equals(continuationProfileId, currentProfileId, StringComparison.Ordinal))
            throw new PermissionDeniedException("Continuation token was issued for a different account profile.");
    }

    private static void ObserveFaultedTask(Task task)
    {
        if (!task.IsCompleted)
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
    }
}
