using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed record LiveChatBootstrap(
    string InitialContinuation,
    bool IsReplay,
    string? TopChatContinuation,
    string? LiveChatContinuation);

internal sealed record LiveChatPollResult(
    IReadOnlyList<LiveChatEvent> Events,
    string? NextContinuation,
    TimeSpan? Timeout,
    bool IsReplay,
    string? TopChatContinuation,
    string? LiveChatContinuation,
    string? SendMessageParams);

internal static partial class LiveChatParser
{
    [GeneratedRegex(@"(\d+)\s+.*gift", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GiftCountLeadingRegex();

    [GeneratedRegex(@"gifted\s+(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GiftCountMiddleRegex();

    public static LiveChatBootstrap? ParseBootstrapFromNext(JsonElement root)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnWatchNextResults", out var watchNext) ||
            !watchNext.TryGetProperty("conversationBar", out var conversationBar) ||
            !conversationBar.TryGetProperty("liveChatRenderer", out var lcr) ||
            lcr.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var isReplay = lcr.TryGetProperty("isReplay", out var replayEl) && replayEl.ValueKind == JsonValueKind.True;
        var initialContinuation = ExtractFirstContinuation(lcr);
        var (topCont, liveCont) = ExtractViewSelectorContinuations(lcr);
        initialContinuation ??= topCont ?? liveCont;

        return string.IsNullOrWhiteSpace(initialContinuation)
            ? null
            : new LiveChatBootstrap(initialContinuation, isReplay, topCont, liveCont);
    }

    public static LiveChatPollResult ParsePollResponse(JsonElement root, bool isReplayRequest)
    {
        var events = new List<LiveChatEvent>();
        string? nextContinuation = null;
        TimeSpan? timeout = null;
        string? topChatCont = null;
        string? liveChatCont = null;
        string? sendParams = null;
        var isReplay = isReplayRequest;

        if (!root.TryGetProperty("continuationContents", out var cc) ||
            !cc.TryGetProperty("liveChatContinuation", out var lcc) ||
            lcc.ValueKind != JsonValueKind.Object)
        {
            return new LiveChatPollResult(events, null, null, isReplay, null, null, null);
        }

        (topChatCont, liveChatCont) = ExtractViewSelectorContinuations(lcc);
        sendParams = ExtractSendMessageParams(lcc);

        if (lcc.TryGetProperty("continuations", out var continuations) &&
            continuations.ValueKind == JsonValueKind.Array)
        {
            foreach (var cont in continuations.EnumerateArray())
            {
                if (cont.TryGetProperty("invalidationContinuationData", out var inv))
                {
                    nextContinuation = GetString(inv, "continuation");
                    timeout = ParseTimeoutMs(inv);
                    break;
                }

                if (cont.TryGetProperty("timedContinuationData", out var timed))
                {
                    nextContinuation = GetString(timed, "continuation");
                    timeout = ParseTimeoutMs(timed);
                    break;
                }

                if (cont.TryGetProperty("liveChatReplayContinuationData", out var replay))
                {
                    isReplay = true;
                    nextContinuation = GetString(replay, "continuation");
                    timeout = ParseTimeoutMs(replay);
                    break;
                }

                if (cont.TryGetProperty("reloadContinuationData", out var reload))
                {
                    nextContinuation ??= GetString(reload, "continuation");
                }
            }
        }

        if (lcc.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
                ParseAction(action, videoOffset: null, events);
        }

        return new LiveChatPollResult(events, nextContinuation, timeout, isReplay, topChatCont, liveChatCont, sendParams);
    }

    public static LiveChatTextMessage? ParseSendMessageResponse(JsonElement root)
    {
        if (!root.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            return null;

        var events = new List<LiveChatEvent>();
        foreach (var action in actions.EnumerateArray())
            ParseAction(action, videoOffset: null, events);

        foreach (var evt in events)
        {
            if (evt is LiveChatTextMessage text)
                return text;
        }

        return null;
    }

    private static void ParseAction(JsonElement action, TimeSpan? videoOffset, List<LiveChatEvent> output)
    {
        if (action.ValueKind != JsonValueKind.Object)
            return;

        if (action.TryGetProperty("replayChatItemAction", out var replayAction))
        {
            var offset = ParseOffsetMs(replayAction, "videoOffsetTimeMsec") ?? videoOffset;
            if (replayAction.TryGetProperty("actions", out var innerActions) &&
                innerActions.ValueKind == JsonValueKind.Array)
            {
                foreach (var inner in innerActions.EnumerateArray())
                    ParseAction(inner, offset, output);
            }
            return;
        }

        if (action.TryGetProperty("addChatItemAction", out var addItem) &&
            addItem.TryGetProperty("item", out var item))
        {
            var evt = ParseChatItem(item, videoOffset);
            if (evt is not null)
                output.Add(evt);
            return;
        }

        if (action.TryGetProperty("addBannerToLiveChatCommand", out var addBanner) &&
            addBanner.TryGetProperty("bannerRenderer", out var bannerWrapper) &&
            bannerWrapper.TryGetProperty("liveChatBannerRenderer", out var banner))
        {
            var bannerId = GetString(banner, "actionId");
            var headerText = banner.TryGetProperty("header", out var hdr) &&
                             hdr.TryGetProperty("liveChatBannerHeaderRenderer", out var lcbhr)
                ? lcbhr.GetText("text")
                : null;
            LiveChatEvent? content = null;
            if (banner.TryGetProperty("contents", out var contents))
                content = ParseChatItem(contents, videoOffset);

            output.Add(new LiveChatPinnedMessage(
                content?.Id ?? bannerId,
                content?.Timestamp,
                videoOffset ?? content?.VideoOffset,
                bannerId,
                string.IsNullOrWhiteSpace(headerText) ? null : headerText,
                content));
            return;
        }

        if (action.TryGetProperty("removeBannerForLiveChatCommand", out var removeBanner))
        {
            var targetId = GetString(removeBanner, "targetActionId");
            if (!string.IsNullOrWhiteSpace(targetId))
                output.Add(new LiveChatBannerRemoved(null, null, videoOffset, targetId));
            return;
        }

        if (action.TryGetProperty("markChatItemAsDeletedAction", out var markDeleted))
        {
            var targetId = GetString(markDeleted, "targetItemId");
            if (!string.IsNullOrWhiteSpace(targetId))
            {
                var deletedText = markDeleted.GetText("deletedStateMessage");
                output.Add(new LiveChatMessageDeleted(
                    null, null, videoOffset, targetId,
                    string.IsNullOrWhiteSpace(deletedText) ? null : deletedText));
            }
            return;
        }

        if (action.TryGetProperty("removeChatItemAction", out var removeItem))
        {
            var targetId = GetString(removeItem, "targetItemId");
            if (!string.IsNullOrWhiteSpace(targetId))
                output.Add(new LiveChatMessageDeleted(null, null, videoOffset, targetId, null));
            return;
        }

        if (action.TryGetProperty("markChatItemsByAuthorAsDeletedAction", out var markAuthor) ||
            action.TryGetProperty("removeChatItemByAuthorAction", out markAuthor))
        {
            var rawChannelId = GetString(markAuthor, "externalChannelId");
            ChannelId? channelId = ChannelId.TryParse(rawChannelId, out var parsed) ? parsed : null;
            if (channelId.HasValue || !string.IsNullOrWhiteSpace(rawChannelId))
                output.Add(new LiveChatAuthorMessagesDeleted(null, null, videoOffset, channelId, rawChannelId));
            return;
        }

        if (action.TryGetProperty("replaceChatItemAction", out var replaceAction) &&
            replaceAction.TryGetProperty("replacementItem", out var replacement))
        {
            var evt = ParseChatItem(replacement, videoOffset);
            if (evt is not null)
                output.Add(evt);
            return;
        }

        if (action.TryGetProperty("showLiveChatActionPanelAction", out var showPanel) &&
            showPanel.TryGetProperty("panelToShow", out var panelToShow) &&
            panelToShow.TryGetProperty("liveChatActionPanelRenderer", out var panelRenderer) &&
            panelRenderer.TryGetProperty("contents", out var panelContents) &&
            panelContents.TryGetProperty("pollRenderer", out var pollRenderer))
        {
            var poll = ParsePollRenderer(pollRenderer, GetString(panelRenderer, "id"), videoOffset, isClosed: false);
            if (poll is not null)
                output.Add(poll);
            return;
        }

        if (action.TryGetProperty("updateLiveChatPollAction", out var updatePoll) &&
            updatePoll.TryGetProperty("pollToUpdate", out var pollToUpdate) &&
            pollToUpdate.TryGetProperty("pollRenderer", out var updatedPollRenderer))
        {
            var poll = ParsePollRenderer(updatedPollRenderer, null, videoOffset, isClosed: false);
            if (poll is not null)
                output.Add(poll);
            return;
        }

        if (action.TryGetProperty("closeLiveChatActionPanelAction", out var closePanel))
        {
            var targetId = GetString(closePanel, "targetPanelId");
            output.Add(new LiveChatPollClosed(null, null, videoOffset, targetId));
        }
    }

    private static LiveChatEvent? ParseChatItem(JsonElement item, TimeSpan? videoOffset)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;

        if (item.TryGetProperty("liveChatTextMessageRenderer", out var textRenderer))
        {
            var id = GetString(textRenderer, "id");
            var ts = ParseTimestampUsec(textRenderer);
            var author = ParseAuthor(textRenderer);
            var (message, runs) = ParseRichMessage(textRenderer.GetPropertyOrDefault("message"));
            return new LiveChatTextMessage(id, ts, videoOffset, author, message, runs);
        }

        if (item.TryGetProperty("liveChatPaidMessageRenderer", out var paidRenderer))
        {
            var id = GetString(paidRenderer, "id");
            var ts = ParseTimestampUsec(paidRenderer);
            var author = ParseAuthor(paidRenderer);
            var (message, runs) = ParseRichMessage(paidRenderer.GetPropertyOrDefault("message"));
            var amountText = paidRenderer.GetText("purchaseAmountText");
            var (amount, currency) = ParseAmount(amountText);
            var colors = new LiveChatColors(
                HeaderBackground: FormatColor(paidRenderer, "headerBackgroundColor"),
                HeaderText: FormatColor(paidRenderer, "headerTextColor"),
                BodyBackground: FormatColor(paidRenderer, "bodyBackgroundColor"),
                BodyText: FormatColor(paidRenderer, "bodyTextColor"),
                AuthorNameText: FormatColor(paidRenderer, "authorNameTextColor"),
                TimestampText: FormatColor(paidRenderer, "timestampColor"));

            return new LiveChatSuperChat(id, ts, videoOffset, author, message, runs, amountText, amount, currency, colors);
        }

        if (item.TryGetProperty("liveChatPaidStickerRenderer", out var stickerRenderer))
        {
            var id = GetString(stickerRenderer, "id");
            var ts = ParseTimestampUsec(stickerRenderer);
            var author = ParseAuthor(stickerRenderer);
            var amountText = stickerRenderer.GetText("purchaseAmountText");
            var (amount, currency) = ParseAmount(amountText);
            var stickerThumbs = stickerRenderer.GetThumbnails("sticker");
            var stickerLabel = stickerRenderer.GetPropertyOrDefault("sticker")
                .GetPropertyOrDefault("accessibility")
                .GetPropertyOrDefault("accessibilityData")
                .GetText("label");
            var colors = new LiveChatColors(
                HeaderBackground: FormatColor(stickerRenderer, "moneyChipBackgroundColor"),
                HeaderText: FormatColor(stickerRenderer, "moneyChipTextColor"),
                BodyBackground: FormatColor(stickerRenderer, "backgroundColor"),
                AuthorNameText: FormatColor(stickerRenderer, "authorNameTextColor"));

            return new LiveChatSuperSticker(
                id, ts, videoOffset, author, amountText, amount, currency, stickerThumbs,
                string.IsNullOrWhiteSpace(stickerLabel) ? null : stickerLabel, colors);
        }

        if (item.TryGetProperty("liveChatMembershipItemRenderer", out var memberRenderer))
        {
            var id = GetString(memberRenderer, "id");
            var ts = ParseTimestampUsec(memberRenderer);
            var author = ParseAuthor(memberRenderer);
            var headerPrimary = memberRenderer.GetText("headerPrimaryText");
            var headerSub = memberRenderer.GetText("headerSubtext");
            var (message, runs) = memberRenderer.TryGetProperty("message", out var msgEl)
                ? ParseRichMessage(msgEl)
                : (string.Empty, (IReadOnlyList<LiveChatMessageRun>)[]);
            var isMilestone = !string.IsNullOrWhiteSpace(headerPrimary) || runs.Count > 0;
            var headerText = !string.IsNullOrWhiteSpace(headerPrimary) ? headerPrimary : headerSub;
            var subtext = !string.IsNullOrWhiteSpace(headerPrimary) && !string.IsNullOrWhiteSpace(headerSub)
                ? headerSub
                : null;

            return new LiveChatMembership(
                id, ts, videoOffset, author,
                string.IsNullOrWhiteSpace(headerText) ? null : headerText,
                subtext,
                string.IsNullOrWhiteSpace(message) ? null : message,
                runs,
                isMilestone);
        }

        if (item.TryGetProperty("liveChatSponsorshipsGiftPurchaseAnnouncementRenderer", out var giftPurchase))
        {
            var id = GetString(giftPurchase, "id");
            var ts = ParseTimestampUsec(giftPurchase);
            var headerRenderer = giftPurchase.GetPropertyOrDefault("header")
                .GetPropertyOrDefault("liveChatSponsorshipsHeaderRenderer");
            var author = ParseAuthor(headerRenderer.ValueKind == JsonValueKind.Object ? headerRenderer : giftPurchase);
            if (author.ChannelId is null &&
                ChannelId.TryParse(GetString(giftPurchase, "authorExternalChannelId"), out var chId))
            {
                author = author with { ChannelId = chId };
            }
            var headerText = headerRenderer.GetText("primaryText");
            var giftCount = TryParseGiftCount(headerText);
            return new LiveChatGiftMembership(id, ts, videoOffset, author, headerText, IsPurchaseAnnouncement: true, giftCount);
        }

        if (item.TryGetProperty("liveChatSponsorshipsGiftRedemptionAnnouncementRenderer", out var giftRedeem))
        {
            var id = GetString(giftRedeem, "id");
            var ts = ParseTimestampUsec(giftRedeem);
            var author = ParseAuthor(giftRedeem);
            var (text, _) = ParseRichMessage(giftRedeem.GetPropertyOrDefault("message"));
            return new LiveChatGiftMembership(id, ts, videoOffset, author, text, IsPurchaseAnnouncement: false, GiftCount: 1);
        }

        if (item.TryGetProperty("liveChatModeChangeMessageRenderer", out var modeChange))
        {
            var id = GetString(modeChange, "id");
            var ts = ParseTimestampUsec(modeChange);
            var text = modeChange.GetText("text");
            var subtext = modeChange.GetText("subtext");
            return new LiveChatModeChanged(id, ts, videoOffset, text, string.IsNullOrWhiteSpace(subtext) ? null : subtext);
        }

        if (item.TryGetProperty("liveChatViewerEngagementMessageRenderer", out var engagement))
        {
            var id = GetString(engagement, "id");
            var ts = ParseTimestampUsec(engagement);
            var (text, _) = ParseRichMessage(engagement.GetPropertyOrDefault("message"));
            if (!string.IsNullOrWhiteSpace(text))
                return new LiveChatSystemNotice(id, ts, videoOffset, text);
        }

        return null;
    }

    private static LiveChatPollUpdate? ParsePollRenderer(
        JsonElement pollRenderer,
        string? panelId,
        TimeSpan? videoOffset,
        bool isClosed)
    {
        var header = pollRenderer.GetPropertyOrDefault("header").GetPropertyOrDefault("pollHeaderRenderer");
        var question = header.GetText("pollQuestion");
        var metadataText = header.GetText("metadataText");
        var pollId = GetString(pollRenderer, "liveChatPollId") ?? panelId;

        var choices = new List<LiveChatPollChoice>();
        if (pollRenderer.TryGetProperty("choices", out var choicesEl) && choicesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var choice in choicesEl.EnumerateArray())
            {
                var text = choice.GetText("text");
                double? ratio = choice.TryGetProperty("voteRatio", out var vrEl) && vrEl.ValueKind == JsonValueKind.Number &&
                                vrEl.TryGetDouble(out var r)
                    ? r
                    : null;
                var pct = choice.GetText("votePercentage");
                var selected = choice.TryGetProperty("selected", out var selEl) && selEl.ValueKind == JsonValueKind.True;
                choices.Add(new LiveChatPollChoice(text, ratio, string.IsNullOrWhiteSpace(pct) ? null : pct, selected));
            }
        }

        if (string.IsNullOrWhiteSpace(question) && choices.Count == 0)
            return null;

        return new LiveChatPollUpdate(
            pollId,
            null,
            videoOffset,
            pollId,
            question,
            string.IsNullOrWhiteSpace(metadataText) ? null : metadataText,
            choices,
            isClosed);
    }

    private static LiveChatAuthor ParseAuthor(JsonElement renderer)
    {
        var rawChannelId = GetString(renderer, "authorExternalChannelId");
        ChannelId? channelId = ChannelId.TryParse(rawChannelId, out var parsedId) ? parsedId : null;
        var name = renderer.GetText("authorName");
        var thumbnails = renderer.GetThumbnails("authorPhoto");

        var badges = new List<LiveChatBadge>();
        var isOwner = false;
        var isModerator = false;
        var isMember = false;
        var isVerified = false;

        if (renderer.TryGetProperty("authorBadges", out var badgesEl) && badgesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in badgesEl.EnumerateArray())
            {
                if (!b.TryGetProperty("liveChatAuthorBadgeRenderer", out var badge))
                    continue;

                var label = GetString(badge, "tooltip")
                            ?? badge.GetPropertyOrDefault("accessibility").GetPropertyOrDefault("accessibilityData").GetText("label");
                var iconType = badge.TryGetProperty("icon", out var iconEl) ? GetString(iconEl, "iconType") : null;
                var customThumbs = badge.GetThumbnails("customThumbnail");

                var bOwner = string.Equals(iconType, "OWNER", StringComparison.OrdinalIgnoreCase);
                var bMod = string.Equals(iconType, "MODERATOR", StringComparison.OrdinalIgnoreCase);
                var bVerified = string.Equals(iconType, "VERIFIED", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(iconType, "CHECK_CIRCLE_THICK", StringComparison.OrdinalIgnoreCase);
                var bMember = customThumbs.Count > 0 ||
                              (label?.Contains("Member", StringComparison.OrdinalIgnoreCase) == true);

                isOwner |= bOwner;
                isModerator |= bMod;
                isMember |= bMember;
                isVerified |= bVerified;

                badges.Add(new LiveChatBadge(label ?? iconType ?? string.Empty, iconType, customThumbs, bOwner, bMod, bMember, bVerified));
            }
        }

        return new LiveChatAuthor(channelId, name, thumbnails, badges, isOwner, isModerator, isMember, isVerified);
    }

    internal static (string Message, IReadOnlyList<LiveChatMessageRun> Runs) ParseRichMessage(JsonElement messageElement)
    {
        if (messageElement.ValueKind == JsonValueKind.Undefined || messageElement.ValueKind == JsonValueKind.Null)
            return (string.Empty, []);

        if (messageElement.ValueKind == JsonValueKind.String)
        {
            var text = messageElement.GetString() ?? string.Empty;
            return (text, string.IsNullOrEmpty(text) ? [] : [new LiveChatMessageRun(text)]);
        }

        if (messageElement.TryGetProperty("simpleText", out var simple) && simple.ValueKind == JsonValueKind.String)
        {
            var text = simple.GetString() ?? string.Empty;
            return (text, string.IsNullOrEmpty(text) ? [] : [new LiveChatMessageRun(text)]);
        }

        if (!messageElement.TryGetProperty("runs", out var runsEl) || runsEl.ValueKind != JsonValueKind.Array)
            return (string.Empty, []);

        var runs = new List<LiveChatMessageRun>();
        var sb = new StringBuilder();

        foreach (var run in runsEl.EnumerateArray())
        {
            if (run.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
            {
                var text = textEl.GetString() ?? string.Empty;
                sb.Append(text);
                runs.Add(new LiveChatMessageRun(text));
            }
            else if (run.TryGetProperty("emoji", out var emojiEl) && emojiEl.ValueKind == JsonValueKind.Object)
            {
                var emojiId = GetString(emojiEl, "emojiId") ?? string.Empty;
                string? shortcut = null;
                if (emojiEl.TryGetProperty("shortcuts", out var shortcuts) &&
                    shortcuts.ValueKind == JsonValueKind.Array &&
                    shortcuts.GetArrayLength() > 0)
                {
                    shortcut = shortcuts[0].GetString();
                }

                var isCustom = emojiEl.TryGetProperty("isCustomEmoji", out var customEl) &&
                               customEl.ValueKind == JsonValueKind.True;
                var label = emojiEl.GetPropertyOrDefault("image")
                    .GetPropertyOrDefault("accessibility")
                    .GetPropertyOrDefault("accessibilityData")
                    .GetText("label");
                var thumbs = emojiEl.GetThumbnails("image");

                var display = isCustom
                    ? shortcut ?? label ?? emojiId
                    : !string.IsNullOrEmpty(emojiId) ? emojiId : shortcut ?? label ?? string.Empty;

                sb.Append(display);
                runs.Add(new LiveChatMessageRun(null, new LiveChatEmoji(
                    emojiId,
                    shortcut,
                    string.IsNullOrWhiteSpace(label) ? null : label,
                    isCustom,
                    thumbs)));
            }
        }

        return (sb.ToString(), runs);
    }

    private static string? ExtractFirstContinuation(JsonElement container)
    {
        if (!container.TryGetProperty("continuations", out var conts) || conts.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var c in conts.EnumerateArray())
        {
            foreach (var key in new[] { "reloadContinuationData", "invalidationContinuationData", "timedContinuationData", "liveChatReplayContinuationData" })
            {
                if (c.TryGetProperty(key, out var data) &&
                    GetString(data, "continuation") is { } token &&
                    !string.IsNullOrWhiteSpace(token))
                {
                    return token;
                }
            }
        }

        return null;
    }

    private static (string? TopChat, string? LiveChat) ExtractViewSelectorContinuations(JsonElement container)
    {
        string? top = null;
        string? live = null;

        if (!container.TryGetProperty("header", out var header) ||
            !header.TryGetProperty("liveChatHeaderRenderer", out var lchr) ||
            !lchr.TryGetProperty("viewSelector", out var vs) ||
            !vs.TryGetProperty("sortFilterSubMenuRenderer", out var subMenu) ||
            !subMenu.TryGetProperty("subMenuItems", out var items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var title = item.GetText("title");
            var token = item.TryGetProperty("continuation", out var cont) &&
                        cont.TryGetProperty("reloadContinuationData", out var reload)
                ? GetString(reload, "continuation")
                : null;

            if (!string.IsNullOrWhiteSpace(token))
            {
                if (title.Contains("Top", StringComparison.OrdinalIgnoreCase))
                    top ??= token;
                else if (title.Contains("Live", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("All", StringComparison.OrdinalIgnoreCase))
                    live ??= token;
                else if (index == 0)
                    top ??= token;
                else if (index == 1)
                    live ??= token;
            }

            index++;
        }

        return (top, live);
    }

    private static string? ExtractSendMessageParams(JsonElement lcc)
    {
        if (!lcc.TryGetProperty("actionPanel", out var panel) ||
            !panel.TryGetProperty("liveChatMessageInputRenderer", out var input) ||
            !input.TryGetProperty("sendButton", out var sendBtn) ||
            !sendBtn.TryGetProperty("buttonRenderer", out var btn) ||
            !btn.TryGetProperty("serviceEndpoint", out var endpoint) ||
            !endpoint.TryGetProperty("sendLiveChatMessageEndpoint", out var sendEp))
        {
            return null;
        }

        return GetString(sendEp, "params");
    }

    private static DateTimeOffset? ParseTimestampUsec(JsonElement element)
    {
        if (!element.TryGetProperty("timestampUsec", out var prop))
            return null;

        long usec;
        if (prop.ValueKind == JsonValueKind.String)
        {
            if (!long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out usec))
                return null;
        }
        else if (prop.ValueKind == JsonValueKind.Number)
        {
            if (!prop.TryGetInt64(out usec))
                return null;
        }
        else
        {
            return null;
        }

        if (usec <= 0)
            return null;

        return DateTimeOffset.FromUnixTimeMilliseconds(usec / 1000);
    }

    private static TimeSpan? ParseOffsetMs(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
            return null;

        long ms;
        if (prop.ValueKind == JsonValueKind.String)
        {
            if (!long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ms))
                return null;
        }
        else if (prop.ValueKind == JsonValueKind.Number)
        {
            if (!prop.TryGetInt64(out ms))
                return null;
        }
        else
        {
            return null;
        }

        return ms >= 0 ? TimeSpan.FromMilliseconds(ms) : null;
    }

    private static TimeSpan? ParseTimeoutMs(JsonElement element)
    {
        if (!element.TryGetProperty("timeoutMs", out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var ms) && ms > 0)
            return TimeSpan.FromMilliseconds(ms);
        if (prop.ValueKind == JsonValueKind.String &&
            long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
            return TimeSpan.FromMilliseconds(parsed);

        return null;
    }

    private static string? FormatColor(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Number)
            return null;

        if (prop.TryGetUInt32(out var argb))
            return string.Create(CultureInfo.InvariantCulture, $"#{argb:X8}");
        if (prop.TryGetInt64(out var signed))
            return string.Create(CultureInfo.InvariantCulture, $"#{(uint)signed:X8}");

        return null;
    }

    internal static (decimal? Amount, string? Currency) ParseAmount(string? amountText)
    {
        if (string.IsNullOrWhiteSpace(amountText))
            return (null, null);

        var trimmed = amountText.Trim();
        var numStart = -1;
        var numEnd = -1;
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (char.IsAsciiDigit(trimmed[i]))
            {
                if (numStart < 0) numStart = i;
                numEnd = i;
            }
        }

        if (numStart < 0)
            return (null, trimmed);

        var numberSpan = trimmed[numStart..(numEnd + 1)];
        var normalized = numberSpan.Replace(",", string.Empty, StringComparison.Ordinal);
        decimal? amount = decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var val)
            ? val
            : null;

        var prefix = trimmed[..numStart].Trim();
        var suffix = trimmed[(numEnd + 1)..].Trim();
        var currency = !string.IsNullOrEmpty(prefix) ? prefix : !string.IsNullOrEmpty(suffix) ? suffix : null;
        return (amount, currency);
    }

    private static int? TryParseGiftCount(string? headerText)
    {
        if (string.IsNullOrWhiteSpace(headerText))
            return null;

        var m1 = GiftCountMiddleRegex().Match(headerText);
        if (m1.Success && int.TryParse(m1.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c1))
            return c1;

        var m2 = GiftCountLeadingRegex().Match(headerText);
        if (m2.Success && int.TryParse(m2.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c2))
            return c2;

        return null;
    }

    private static string? GetString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
}
