using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed class CommentsHandler(InnerTubeSession session) : IYouTubeCommentsHandler
{
    private readonly Lock _createParamsGate = new();
    private readonly Dictionary<string, string> _createCommentParamsByVideoId = new(StringComparer.Ordinal);

    public async Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(
        VideoId videoId,
        CommentSort sort,
        CancellationToken cancellationToken)
    {
        // Fetch /next to find comments section continuation token
        using var nextDoc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
            .ConfigureAwait(false);

        var nextRoot = nextDoc.RootElement;
        CheckIfCommentsDisabled(nextRoot);

        var initialCommentsToken = FindInitialCommentsToken(nextRoot);
        if (string.IsNullOrEmpty(initialCommentsToken))
            return ModelBinding.AttachPage(session.Owner, new Page<CommentThread, CommentThreadsContinuation>([], null));

        // Fetch comments section
        using var commentsDoc = await session.PostInnerTubeAsync(
            "next",
            writer => { writer.WriteString("continuation", initialCommentsToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var commentsRoot = commentsDoc.RootElement;
        CacheCreateCommentParams(videoId.Value, commentsRoot);

        // If Newest sort requested, check if sort menu has a specific continuation token for Newest
        if (sort != CommentSort.Newest) return ModelBinding.AttachPage(session.Owner, ParseCommentThreadsResponse(commentsRoot, videoId.Value, sort));

        var newestToken = FindSortContinuationToken(commentsRoot, "Newest");
        if (string.IsNullOrEmpty(newestToken))
            return ModelBinding.AttachPage(session.Owner, ParseCommentThreadsResponse(commentsRoot, videoId.Value, sort));
        using var newestDoc = await session.PostInnerTubeAsync(
            "next",
            writer => { writer.WriteString("continuation", newestToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseCommentThreadsResponse(newestDoc.RootElement, videoId.Value, sort));
    }

    public async Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(
        CommentThreadsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "next",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseCommentThreadsResponse(doc.RootElement, continuation.VideoId, continuation.Sort));
    }

    public async Task<Page<Comment, CommentRepliesContinuation>> GetRepliesPageAsync(
        CommentRepliesContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            continuation.Endpoint,
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParseCommentRepliesResponse(doc.RootElement, continuation.Target, continuation.Endpoint));
    }

    public Task<string> TranslateAsync(
        CommentId commentId,
        string text,
        string? targetLanguage,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        var dstLang = string.IsNullOrWhiteSpace(targetLanguage)
            ? session.Options.Language
            : targetLanguage.Trim();
        var action = BuildTranslateActionToken(commentId.Value, text, dstLang);
        return TranslateAsync(action, cancellationToken);
    }

    public Task<string> TranslateAsync(
        Comment comment,
        string? targetLanguage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comment);

        var serverAction = comment.Actions.Value.Translate;
        if (!string.IsNullOrWhiteSpace(serverAction) &&
            (string.IsNullOrWhiteSpace(targetLanguage) ||
             string.Equals(targetLanguage.Trim(), session.Options.Language, StringComparison.OrdinalIgnoreCase)))
        {
            return TranslateAsync(serverAction, cancellationToken);
        }

        return TranslateAsync(comment.Id, comment.Text, targetLanguage, cancellationToken);
    }

    private async Task<string> TranslateAsync(
        string translateAction,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(translateAction);

        using var doc = await session.PostInnerTubeAsync(
            "comment/perform_comment_action",
            writer =>
            {
                writer.WriteStartArray("actions");
                writer.WriteStringValue(translateAction);
                writer.WriteEndArray();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var translated = ParseTranslatedCommentText(doc.RootElement);
        return translated ?? throw new YouTubeProtocolException("Translated comment text was not returned by YouTube.");
    }

    public async Task PerformActionAsync(string action, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        using var doc = await session.PostInnerTubeAsync(
            "comment/perform_comment_action",
            writer =>
            {
                writer.WriteStartArray("actions");
                writer.WriteStringValue(action);
                writer.WriteEndArray();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<Comment> CreateCommentAsync(
        VideoId videoId,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        session.EnsureAuthenticated();

        var createCommentParams = await GetOrFetchCreateCommentParamsAsync(videoId, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(createCommentParams))
            throw new YouTubeProtocolException(
                "Comment creation parameters were not returned by YouTube for this video.");

        using var doc = await session.PostInnerTubeAsync(
            "comment/create_comment",
            writer =>
            {
                writer.WriteString("createCommentParams", createCommentParams);
                writer.WriteString("commentText", text);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.Attach(session.Owner, ParseCreatedComment(doc.RootElement, text));
    }

    public async Task<Comment> CreateReplyAsync(
        string replyAction,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replyAction);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            "comment/create_comment_reply",
            writer =>
            {
                writer.WriteString("createReplyParams", replyAction);
                writer.WriteString("commentText", text);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.Attach(session.Owner, ParseCreatedComment(doc.RootElement, text));
    }

    public async Task<Comment> UpdateCommentAsync(
        string updateAction,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(updateAction);
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            "comment/update_comment",
            writer =>
            {
                writer.WriteString("updateCommentParams", updateAction);
                writer.WriteString("commentText", text);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.Attach(session.Owner, ParseCreatedComment(doc.RootElement, text));
    }

    private async Task<string?> GetOrFetchCreateCommentParamsAsync(
        VideoId videoId,
        CancellationToken cancellationToken)
    {
        lock (_createParamsGate)
        {
            if (_createCommentParamsByVideoId.TryGetValue(videoId.Value, out var cached) &&
                !string.IsNullOrEmpty(cached))
                return cached;
        }

        using var nextDoc = await session.GetCachedVideoNextDocumentAsync(videoId, cancellationToken)
            .ConfigureAwait(false);
        var nextRoot = nextDoc.RootElement;
        CheckIfCommentsDisabled(nextRoot);

        var initialCommentsToken = FindInitialCommentsToken(nextRoot);
        if (string.IsNullOrEmpty(initialCommentsToken))
            return null;

        using var commentsDoc = await session.PostInnerTubeAsync(
            "next",
            writer => { writer.WriteString("continuation", initialCommentsToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return CacheCreateCommentParams(videoId.Value, commentsDoc.RootElement);
    }

    private string? CacheCreateCommentParams(string videoId, JsonElement root)
    {
        var createParams = ExtractCreateCommentParams(root);
        lock (_createParamsGate)
        {
            if (!string.IsNullOrEmpty(createParams))
                _createCommentParamsByVideoId[videoId] = createParams;
            else
                _createCommentParamsByVideoId.Remove(videoId);
        }

        return createParams;
    }

    internal static string? ExtractCreateCommentParams(JsonElement root)
    {
        if (!root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints) ||
            endpoints.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var ep in endpoints.EnumerateArray())
        {
            var cmd = ep.GetPropertyOrDefault("reloadContinuationItemsCommand");
            if (cmd.ValueKind != JsonValueKind.Object)
                cmd = ep.GetPropertyOrDefault("appendContinuationItemsAction");

            if (!cmd.TryGetProperty("continuationItems", out var items) ||
                items.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("commentsHeaderRenderer", out var chr))
                    continue;

                if (chr.TryGetProperty("createRenderer", out var createRenderer) &&
                    createRenderer.TryGetProperty("commentSimpleboxRenderer", out var simplebox) &&
                    simplebox.TryGetProperty("submitButton", out var submitButton) &&
                    submitButton.TryGetProperty("buttonRenderer", out var buttonRenderer) &&
                    buttonRenderer.TryGetProperty("serviceEndpoint", out var serviceEndpoint) &&
                    serviceEndpoint.TryGetProperty("createCommentEndpoint", out var createEndpoint) &&
                    createEndpoint.TryGetProperty("createCommentParams", out var paramsEl) &&
                    paramsEl.ValueKind == JsonValueKind.String)
                {
                    var value = paramsEl.GetString();
                    if (!string.IsNullOrEmpty(value))
                        return value;
                }
            }
        }

        return null;
    }

    internal static Comment ParseCreatedComment(JsonElement root, string submittedText)
    {
        var succeeded = false;
        if (root.TryGetProperty("actionResult", out var actionResult) &&
            actionResult.TryGetProperty("status", out var statusEl) &&
            statusEl.ValueKind == JsonValueKind.String)
        {
            var status = statusEl.GetString();
            if (!string.Equals(status, "STATUS_SUCCEEDED", StringComparison.OrdinalIgnoreCase))
                throw new YouTubeProtocolException($"YouTube rejected the comment (status: {status}).");

            succeeded = true;
        }

        var entityMap = BuildEntityMap(root);

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
        {
            foreach (var action in actions.EnumerateArray())
            {
                if (!action.TryGetProperty("createCommentAction", out var cca) &&
                    !action.TryGetProperty("createCommentReplyAction", out cca) &&
                    !action.TryGetProperty("updateCommentAction", out cca))
                    continue;

                if (!cca.TryGetProperty("contents", out var contents))
                    continue;

                if (contents.TryGetProperty("commentThreadRenderer", out var ctr))
                {
                    var thread = ParseCommentThread(ctr, entityMap);
                    if (thread is not null)
                        return thread.TopLevelComment;
                }

                if (contents.TryGetProperty("commentRenderer", out var cr))
                {
                    var comment = ParseCommentFromRenderer(cr);
                    if (comment is not null)
                        return comment;
                }

                if (contents.TryGetProperty("commentViewModel", out var cvm))
                {
                    var comment = ParseCommentFromViewModel(cvm, entityMap);
                    if (comment is not null)
                        return comment;
                }
            }
        }

        if (root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints) &&
            endpoints.ValueKind == JsonValueKind.Array)
        {
            foreach (var ep in endpoints.EnumerateArray())
            {
                var cmd = ep.GetPropertyOrDefault("reloadContinuationItemsCommand");
                if (cmd.ValueKind != JsonValueKind.Object)
                    cmd = ep.GetPropertyOrDefault("appendContinuationItemsAction");

                if (!cmd.TryGetProperty("continuationItems", out var items) ||
                    items.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("commentThreadRenderer", out var ctr))
                    {
                        var thread = ParseCommentThread(ctr, entityMap);
                        if (thread is not null)
                            return thread.TopLevelComment;
                    }
                    else if (item.TryGetProperty("commentRenderer", out var cr))
                    {
                        var comment = ParseCommentFromRenderer(cr);
                        if (comment is not null)
                            return comment;
                    }
                    else if (item.TryGetProperty("commentViewModel", out var cvm))
                    {
                        var comment = ParseCommentFromViewModel(cvm, entityMap);
                        if (comment is not null)
                            return comment;
                    }
                }
            }
        }

        foreach (var entity in entityMap.Values)
        {
            if (!entity.TryGetProperty("properties", out _))
                continue;

            var comment = ParseCommentFromEntityPayload(entity, default, entityMap);
            if (comment is not null)
                return comment;
        }

        if (succeeded)
        {
            return new Comment(
                new CommentId($"local-{Guid.NewGuid():N}"),
                new CommentAuthor(null, "You", null, null),
                submittedText,
                "Just now",
                DateTimeOffset.UtcNow,
                0,
                false,
                false,
                false);
        }

        throw new YouTubeProtocolException("YouTube did not return the created comment.");
    }

    internal static string BuildTranslateActionToken(string commentId, string text, string targetLanguage)
    {
        var textBytes = Encoding.UTF8.GetBytes(text);
        var commentIdBytes = Encoding.UTF8.GetBytes(commentId);
        var langBytes = Encoding.UTF8.GetBytes(targetLanguage);

        // Inner: f1 = { f1 = text }
        var innerInner = EncodeBytesField(1, textBytes);
        var inner = EncodeBytesField(1, innerInner);

        // Payload (f31): f2 = commentId, f3 = inner, f4 = targetLanguage, f5 = 0
        var payload = new List<byte>(commentIdBytes.Length + inner.Length + langBytes.Length + 16);
        AppendBytesField(payload, 2, commentIdBytes);
        AppendBytesField(payload, 3, inner);
        AppendBytesField(payload, 4, langBytes);
        AppendVarintField(payload, 5, 0);

        // Root: f1 = 22 (ACTION_TRANSLATE), f31 = payload
        var root = new List<byte>(payload.Count + 8);
        AppendVarintField(root, 1, 22);
        AppendBytesField(root, 31, [.. payload]);

        return Base64Url.EncodeToString([.. root]);
    }

    internal static string? ParseTranslatedCommentText(JsonElement root)
    {
        if (root.TryGetProperty("frameworkUpdates", out var fu) &&
            fu.TryGetProperty("entityBatchUpdate", out var ebu) &&
            ebu.TryGetProperty("mutations", out var mutations) &&
            mutations.ValueKind == JsonValueKind.Array)
            foreach (var mutation in mutations.EnumerateArray())
            {
                if (!mutation.TryGetProperty("payload", out var payload) ||
                    !payload.TryGetProperty("commentEntityPayload", out var cep))
                    continue;

                if (cep.TryGetProperty("translatedContent", out var translatedContent) &&
                    translatedContent.TryGetProperty("content", out var contentEl) &&
                    contentEl.ValueKind == JsonValueKind.String)
                {
                    var text = contentEl.GetString();
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }

        return null;
    }

    private static byte[] EncodeBytesField(int fieldNumber, byte[] value)
    {
        var buffer = new List<byte>(value.Length + 6);
        AppendBytesField(buffer, fieldNumber, value);
        return [.. buffer];
    }

    private static void AppendBytesField(List<byte> buffer, int fieldNumber, ReadOnlySpan<byte> value)
    {
        AppendVarint(buffer, (uint)((fieldNumber << 3) | 2));
        AppendVarint(buffer, (uint)value.Length);
        buffer.AddRange(value);
    }

    private static void AppendVarintField(List<byte> buffer, int fieldNumber, uint value)
    {
        AppendVarint(buffer, (uint)(fieldNumber << 3));
        AppendVarint(buffer, value);
    }

    private static void AppendVarint(List<byte> buffer, uint value)
    {
        while (value >= 0x80)
        {
            buffer.Add((byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }

        buffer.Add((byte)value);
    }

    private static void CheckIfCommentsDisabled(JsonElement root)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnWatchNextResults", out var watchNext) ||
            !watchNext.TryGetProperty("results", out var results) ||
            !results.TryGetProperty("results", out var innerResults) ||
            !innerResults.TryGetProperty("contents", out var resultItems) ||
            resultItems.ValueKind != JsonValueKind.Array) return;
        foreach (var item in resultItems.EnumerateArray())
            if (item.TryGetProperty("itemSectionRenderer", out var isr))
            {
                var targetId = isr.TryGetProperty("targetId", out var tid) ? tid.GetString() ?? "" : "";
                var secId = isr.TryGetProperty("sectionIdentifier", out var sid) ? sid.GetString() ?? "" : "";

                if (!targetId.Contains("comment", StringComparison.OrdinalIgnoreCase) &&
                    !secId.Contains("comment", StringComparison.OrdinalIgnoreCase)) continue;
                if (!isr.TryGetProperty("contents", out var isrContents) ||
                    isrContents.ValueKind != JsonValueKind.Array) continue;
                foreach (var c in isrContents.EnumerateArray())
                    if (c.TryGetProperty("messageRenderer", out var mr))
                    {
                        var text = mr.GetText();
                        if (text.Contains("turned off", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("disabled", StringComparison.OrdinalIgnoreCase))
                            throw new CommentsUnavailableException(text);
                    }
                    else if (c.TryGetProperty("commentsEntryPointRenderer", out var cepr))
                    {
                        var text = cepr.GetText("headerText");
                        if (text.Contains("turned off", StringComparison.OrdinalIgnoreCase) ||
                            text.Contains("disabled", StringComparison.OrdinalIgnoreCase))
                            throw new CommentsUnavailableException(text);
                    }
            }
    }

    private static string? FindInitialCommentsToken(JsonElement root)
    {
        if (!root.TryGetProperty("contents", out var contents) ||
            !contents.TryGetProperty("twoColumnWatchNextResults", out var watchNext) ||
            !watchNext.TryGetProperty("results", out var results) ||
            !results.TryGetProperty("results", out var innerResults) ||
            !innerResults.TryGetProperty("contents", out var resultItems) ||
            resultItems.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in resultItems.EnumerateArray())
            if (item.TryGetProperty("itemSectionRenderer", out var isr))
            {
                var targetId = isr.TryGetProperty("targetId", out var tid) ? tid.GetString() ?? "" : "";
                var secId = isr.TryGetProperty("sectionIdentifier", out var sid) ? sid.GetString() ?? "" : "";

                if (!targetId.Contains("comment", StringComparison.OrdinalIgnoreCase) &&
                    !secId.Contains("comment", StringComparison.OrdinalIgnoreCase)) continue;
                if (!isr.TryGetProperty("contents", out var isrContents) ||
                    isrContents.ValueKind != JsonValueKind.Array) continue;
                foreach (var c in isrContents.EnumerateArray())
                {
                    var (tok, _) = c.ExtractContinuation();
                    if (!string.IsNullOrEmpty(tok))
                        return tok;
                }
            }

        return null;
    }

    internal static string? FindSortContinuationToken(JsonElement root, string sortName)
    {
        if (!root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints) ||
            endpoints.ValueKind != JsonValueKind.Array) return null;
        foreach (var ep in endpoints.EnumerateArray())
        {
            var cmd = ep.GetPropertyOrDefault("reloadContinuationItemsCommand");
            if (cmd.ValueKind != JsonValueKind.Object)
                cmd = ep.GetPropertyOrDefault("appendContinuationItemsAction");

            if (!cmd.TryGetProperty("continuationItems", out var items) ||
                items.ValueKind != JsonValueKind.Array) continue;
            foreach (var item in items.EnumerateArray())
                if (item.TryGetProperty("commentsHeaderRenderer", out var chr) &&
                    chr.TryGetProperty("sortMenu", out var sortMenu) &&
                    sortMenu.TryGetProperty("sortFilterSubMenuRenderer", out var sfsr) &&
                    sfsr.TryGetProperty("subMenuItems", out var subItems) &&
                    subItems.ValueKind == JsonValueKind.Array)
                {
                    JsonElement? unselectedItem = null;
                    foreach (var subItem in subItems.EnumerateArray())
                    {
                        if (subItem.GetText("title").Contains(sortName, StringComparison.OrdinalIgnoreCase))
                        {
                            var token = ExtractSortMenuItemToken(subItem);
                            if (!string.IsNullOrEmpty(token))
                                return token;
                        }

                        var isSelected = subItem.TryGetProperty("selected", out var selected) &&
                                         selected.ValueKind == JsonValueKind.True;
                        if (!isSelected && unselectedItem is null)
                            unselectedItem = subItem;
                    }

                    if (unselectedItem is not { } fallback) continue;
                    var fallbackToken = ExtractSortMenuItemToken(fallback);
                    if (!string.IsNullOrEmpty(fallbackToken))
                        return fallbackToken;
                }
        }

        return null;
    }

    private static string? ExtractSortMenuItemToken(JsonElement subItem)
    {
        var (token, _) = subItem.ExtractContinuation();
        if (!string.IsNullOrEmpty(token))
            return token;

        if (!subItem.TryGetProperty("serviceEndpoint", out var serviceEndpoint))
            return null;
        var (serviceToken, _) = serviceEndpoint.ExtractContinuation();
        return string.IsNullOrEmpty(serviceToken) ? null : serviceToken;
    }

    internal static Page<CommentThread, CommentThreadsContinuation> ParseCommentThreadsResponse(
        JsonElement root,
        string? videoId,
        CommentSort sort)
    {
        var (threads, continuationToken, trackingParams) =
            ParseCommentThreadsCore(root, CommentRepliesContinuation.DefaultEndpoint);

        CommentThreadsContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new CommentThreadsContinuation(continuationToken, videoId, sort, trackingParams);

        return new Page<CommentThread, CommentThreadsContinuation>(threads, next);
    }

    internal static (List<CommentThread> Threads, string? ContinuationToken, string? TrackingParams) ParseCommentThreadsCore(
        JsonElement root,
        string repliesEndpoint)
    {
        var entityMap = BuildEntityMap(root);
        var threads = new List<CommentThread>();
        string? continuationToken = null;
        string? trackingParams = null;

        if (root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints) &&
            endpoints.ValueKind == JsonValueKind.Array)
            foreach (var ep in endpoints.EnumerateArray())
            {
                var cmd = ep.GetPropertyOrDefault("reloadContinuationItemsCommand");
                if (cmd.ValueKind != JsonValueKind.Object)
                    cmd = ep.GetPropertyOrDefault("appendContinuationItemsAction");

                if (!cmd.TryGetProperty("continuationItems", out var items) ||
                    items.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in items.EnumerateArray())
                {
                    var (tok, trk) = item.ExtractContinuation();
                    if (!string.IsNullOrEmpty(tok))
                    {
                        continuationToken = tok;
                        trackingParams = trk;
                        continue;
                    }

                    if (!item.TryGetProperty("commentThreadRenderer", out var ctr)) continue;
                    var thread = ParseCommentThread(ctr, entityMap, repliesEndpoint);
                    if (thread != null) threads.Add(thread);
                }
            }

        return (threads, continuationToken, trackingParams);
    }

    internal static Page<Comment, CommentRepliesContinuation> ParseCommentRepliesResponse(
        JsonElement root,
        string? target,
        string endpoint = CommentRepliesContinuation.DefaultEndpoint)
    {
        var entityMap = BuildEntityMap(root);
        var replies = new List<Comment>();
        string? continuationToken = null;
        string? trackingParams = null;
        string? nextEndpoint = null;

        if (root.TryGetProperty("onResponseReceivedEndpoints", out var endpoints) &&
            endpoints.ValueKind == JsonValueKind.Array)
            foreach (var ep in endpoints.EnumerateArray())
            {
                var cmd = ep.GetPropertyOrDefault("appendContinuationItemsAction");
                if (cmd.ValueKind != JsonValueKind.Object)
                    cmd = ep.GetPropertyOrDefault("reloadContinuationItemsCommand");

                if (!cmd.TryGetProperty("continuationItems", out var items) ||
                    items.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in items.EnumerateArray())
                {
                    var (tok, trk) = item.ExtractContinuation();
                    if (!string.IsNullOrEmpty(tok))
                    {
                        continuationToken = tok;
                        trackingParams = trk;
                        nextEndpoint = ExtractContinuationEndpoint(item) ?? endpoint;
                        continue;
                    }

                    if (item.TryGetProperty("commentThreadRenderer", out var nestedCtr))
                    {
                        var nestedThread = ParseCommentThread(nestedCtr, entityMap, endpoint);
                        if (nestedThread != null)
                            replies.Add(AttachThreadReplies(nestedThread));
                    }
                    else if (item.TryGetProperty("commentRenderer", out var cr))
                    {
                        var comment = ParseCommentFromRenderer(cr);
                        if (comment != null)
                            replies.Add(comment);
                    }
                    else if (item.TryGetProperty("commentViewModel", out var cvm))
                    {
                        var comment = ParseCommentFromViewModel(cvm, entityMap);
                        if (comment != null)
                            replies.Add(comment);
                    }
                }
            }

        CommentRepliesContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new CommentRepliesContinuation(continuationToken, target, trackingParams, nextEndpoint ?? endpoint);

        return new Page<Comment, CommentRepliesContinuation>(replies, next);
    }

    private static Comment AttachThreadReplies(CommentThread thread)
    {
        var count = thread.ReplyCount ?? (thread.Replies.Count > 0 ? thread.Replies.Count : null);
        return thread.TopLevelComment with
        {
            ReplyCount = count,
            Replies = thread.Replies,
            NextReplies = thread.NextReplies
        };
    }

    private static CommentThread? ParseCommentThread(
        JsonElement ctr,
        Dictionary<string, JsonElement> entityMap,
        string repliesEndpoint = CommentRepliesContinuation.DefaultEndpoint)
    {
        Comment? topLevel = null;

        if (ctr.TryGetProperty("comment", out var commentWrapper) &&
            commentWrapper.TryGetProperty("commentRenderer", out var cr))
            topLevel = ParseCommentFromRenderer(cr);
        else if (ctr.TryGetProperty("commentViewModel", out var cvmWrapper) &&
                 cvmWrapper.TryGetProperty("commentViewModel", out var cvm))
            topLevel = ParseCommentFromViewModel(cvm, entityMap);

        if (topLevel == null)
            return null;

        int? replyCount = null;
        if (ctr.TryGetProperty("replyCount", out var rc) && rc.TryGetInt32(out var rcVal)) replyCount = rcVal;

        var initialReplies = new List<Comment>();
        CommentRepliesContinuation? nextReplies = null;

        if (!ctr.TryGetProperty("replies", out var repliesWrapper) ||
            !repliesWrapper.TryGetProperty("commentRepliesRenderer", out var crr))
            return new CommentThread(topLevel, replyCount, initialReplies, nextReplies);

        if (replyCount is null && crr.TryGetProperty("viewReplies", out var viewReplies))
        {
            if (viewReplies.TryGetProperty("buttonRenderer", out var buttonRenderer) &&
                InnerTubeElement.ParseCount(buttonRenderer.GetText("text")) is { } parsedCount)
                replyCount = (int)Math.Clamp(parsedCount, 0, int.MaxValue);
            else if (viewReplies.TryGetProperty("buttonViewModel", out var buttonViewModel) &&
                     InnerTubeElement.ParseCount(buttonViewModel.GetText("title")) is { } parsedVmCount)
                replyCount = (int)Math.Clamp(parsedVmCount, 0, int.MaxValue);
        }

        if (crr.TryGetProperty("contents", out var replyContents) && replyContents.ValueKind == JsonValueKind.Array)
            ParseReplyContainerItems(replyContents, topLevel.Id.Value, entityMap, repliesEndpoint, initialReplies,
                ref nextReplies);

        if (crr.TryGetProperty("subThreads", out var subThreads) && subThreads.ValueKind == JsonValueKind.Array)
            ParseReplyContainerItems(subThreads, topLevel.Id.Value, entityMap, repliesEndpoint, initialReplies,
                ref nextReplies);

        return new CommentThread(topLevel, replyCount, initialReplies, nextReplies);
    }

    private static void ParseReplyContainerItems(
        JsonElement items,
        string parentCommentId,
        Dictionary<string, JsonElement> entityMap,
        string repliesEndpoint,
        List<Comment> initialReplies,
        ref CommentRepliesContinuation? nextReplies)
    {
        foreach (var rcItem in items.EnumerateArray())
        {
            var (tok, trk) = rcItem.ExtractContinuation();
            if (!string.IsNullOrEmpty(tok))
            {
                var replyEndpoint = ExtractContinuationEndpoint(rcItem) ?? repliesEndpoint;
                nextReplies = new CommentRepliesContinuation(tok, parentCommentId, trk, replyEndpoint);
            }
            else if (rcItem.TryGetProperty("commentThreadRenderer", out var nestedCtr))
            {
                var nestedThread = ParseCommentThread(nestedCtr, entityMap, repliesEndpoint);
                if (nestedThread != null)
                    initialReplies.Add(AttachThreadReplies(nestedThread));
            }
            else if (rcItem.TryGetProperty("commentRenderer", out var replyCr))
            {
                var rep = ParseCommentFromRenderer(replyCr);
                if (rep != null)
                    initialReplies.Add(rep);
            }
            else if (rcItem.TryGetProperty("commentViewModel", out var replyCvm))
            {
                var rep = ParseCommentFromViewModel(replyCvm, entityMap);
                if (rep != null)
                    initialReplies.Add(rep);
            }
        }
    }

    private static string? ExtractContinuationEndpoint(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        JsonElement endpoint;
        if (element.TryGetProperty("continuationItemRenderer", out var cir))
        {
            endpoint = cir.GetPropertyOrDefault("continuationEndpoint");
            if (endpoint.ValueKind != JsonValueKind.Object && cir.TryGetProperty("button", out var button))
            {
                if (button.TryGetProperty("buttonRenderer", out var br))
                {
                    endpoint = br.GetPropertyOrDefault("command");
                    if (endpoint.ValueKind != JsonValueKind.Object)
                        endpoint = br.GetPropertyOrDefault("serviceEndpoint");
                }
                else if (button.TryGetProperty("buttonViewModel", out var bvm) &&
                         bvm.TryGetProperty("onTap", out var onTap))
                {
                    endpoint = onTap.TryGetProperty("innertubeCommand", out var itc) ? itc : onTap;
                }
            }
        }
        else
        {
            endpoint = element.GetPropertyOrDefault("continuationEndpoint");
        }

        var apiUrl = endpoint
            .GetPropertyOrDefault("commandMetadata")
            .GetPropertyOrDefault("webCommandMetadata")
            .TryGetProperty("apiUrl", out var apiUrlEl) && apiUrlEl.ValueKind == JsonValueKind.String
            ? apiUrlEl.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(apiUrl))
            return null;

        if (apiUrl.EndsWith("/browse", StringComparison.OrdinalIgnoreCase))
            return CommentRepliesContinuation.BrowseEndpoint;

        if (apiUrl.EndsWith("/next", StringComparison.OrdinalIgnoreCase))
            return CommentRepliesContinuation.DefaultEndpoint;

        return null;
    }

    private static Comment? ParseCommentFromRenderer(JsonElement cr)
    {
        var commentIdStr = cr.TryGetProperty("commentId", out var cid) ? cid.GetString() : null;
        if (string.IsNullOrEmpty(commentIdStr) || !CommentId.TryParse(commentIdStr, out var commentId))
            return null;

        var authorName = cr.GetText("authorText");
        string? channelIdStr = null;
        if (cr.TryGetProperty("authorEndpoint", out var ep) &&
            ep.TryGetProperty("browseEndpoint", out var be) &&
            be.TryGetProperty("browseId", out var bid))
            channelIdStr = bid.GetString();

        var channelId = ChannelId.TryParse(channelIdStr, out var cidVal) ? cidVal : (ChannelId?)null;
        var avatars = cr.GetThumbnails("authorThumbnail");
        var avatar = avatars.Count > 0 ? avatars[0] : null;
        var author = new CommentAuthor(channelId, authorName,
            channelId != null ? new Uri($"https://www.youtube.com/channel/{channelId}") : null, avatar);

        var text = cr.GetText("contentText");
        var publishedText = cr.GetText("publishedTimeText");
        var publishedAt = InnerTubeElement.ParseRelativeDate(publishedText);

        var likeCount = cr.TryGetProperty("likeCount", out var lc) && lc.TryGetInt64(out var lcVal)
            ? lcVal
            : InnerTubeElement.ParseCount(cr.GetText("voteCount"));

        var isPinned = cr.TryGetProperty("pinnedCommentBadge", out _);
        var isHearted = cr.TryGetProperty("actionButtons", out var ab) &&
                        ab.TryGetProperty("commentActionButtonsRenderer", out var cabr) &&
                        cabr.TryGetProperty("creatorHeart", out _);
        var isEdited = text.Contains("(edited)", StringComparison.OrdinalIgnoreCase) || cr.GetText("publishedTimeText")
            .Contains("(edited)", StringComparison.OrdinalIgnoreCase);

        var isLiked = false;
        string? likeAction = null;
        string? unlikeAction = null;
        if (ab.ValueKind == JsonValueKind.Object &&
            ab.TryGetProperty("commentActionButtonsRenderer", out var actionCabr) &&
            actionCabr.TryGetProperty("likeButton", out var likeBtn) &&
            likeBtn.TryGetProperty("toggleButtonRenderer", out var tbr))
        {
            isLiked = tbr.TryGetProperty("isToggled", out var it) && it.ValueKind == JsonValueKind.True;
            likeAction = ExtractPerformCommentAction(tbr.GetPropertyOrDefault("defaultServiceEndpoint"));
            unlikeAction = ExtractPerformCommentAction(tbr.GetPropertyOrDefault("toggledServiceEndpoint"));
        }

        var (updateAction, deleteAction) = ExtractManagementActions(cr.GetPropertyOrDefault("actionMenu"));
        var replyAction = ab.ValueKind == JsonValueKind.Object ? ExtractCreateReplyParams(ab) : null;
        var isTranslationAvailable = cr.TryGetProperty("isTranslationAvailable", out var ita) &&
                                     ita.ValueKind == JsonValueKind.True;
        var translateAction = cr.TryGetProperty("translateButton", out var translateButton)
            ? ExtractTranslateButtonAction(translateButton)
            : null;

        return new Comment(
            commentId,
            author,
            text,
            publishedText,
            publishedAt,
            likeCount,
            isPinned,
            isHearted,
            isEdited,
            isLiked,
            new CommentActions(likeAction, unlikeAction, updateAction, deleteAction, replyAction, translateAction),
            isTranslationAvailable);
    }

    private static string? ExtractTranslateButtonAction(JsonElement translateButton)
    {
        if (translateButton.ValueKind != JsonValueKind.Object)
            return null;

        var direct = ExtractPerformCommentAction(translateButton);
        if (!string.IsNullOrEmpty(direct))
            return direct;

        if (translateButton.TryGetProperty("buttonRenderer", out var br))
            return ExtractPerformCommentAction(br.GetPropertyOrDefault("serviceEndpoint"))
                   ?? ExtractPerformCommentAction(br.GetPropertyOrDefault("command"));

        if (translateButton.TryGetProperty("toggleButtonRenderer", out var tbr))
            return ExtractPerformCommentAction(tbr.GetPropertyOrDefault("defaultServiceEndpoint"));

        return null;
    }

    private static string? ExtractPerformCommentAction(JsonElement endpoint)
    {
        if (endpoint.ValueKind != JsonValueKind.Object)
            return null;

        if (endpoint.TryGetProperty("performCommentActionEndpoint", out var pcae) &&
            pcae.TryGetProperty("action", out var actionEl) &&
            actionEl.ValueKind == JsonValueKind.String)
            return actionEl.GetString();

        if (endpoint.TryGetProperty("innertubeCommand", out var itc) &&
            itc.TryGetProperty("performCommentActionEndpoint", out var innerPcae) &&
            innerPcae.TryGetProperty("action", out var innerActionEl) &&
            innerActionEl.ValueKind == JsonValueKind.String)
            return innerActionEl.GetString();

        return null;
    }

    private static Comment? ParseCommentFromViewModel(JsonElement cvm, Dictionary<string, JsonElement> entityMap)
    {
        var commentIdStr = cvm.TryGetProperty("commentId", out var cid) ? cid.GetString() : null;
        var commentKey = cvm.TryGetProperty("commentKey", out var ck) ? ck.GetString() : null;

        JsonElement entity = default;
        if (!string.IsNullOrEmpty(commentKey) && entityMap.TryGetValue(commentKey, out var foundEntity))
            entity = foundEntity;

        if (entity.ValueKind != JsonValueKind.Object && !string.IsNullOrEmpty(commentIdStr))
            // Search entityMap for matching commentId
            foreach (var kvp in entityMap)
                if (kvp.Value.TryGetProperty("properties", out var props) &&
                    props.TryGetProperty("commentId", out var cIdProp) &&
                    commentIdStr.Equals(cIdProp.GetString(), StringComparison.Ordinal))
                {
                    entity = kvp.Value;
                    break;
                }

        if (entity.ValueKind == JsonValueKind.Object)
            return ParseCommentFromEntityPayload(entity, cvm, entityMap, commentIdStr);

        if (string.IsNullOrEmpty(commentIdStr) || !CommentId.TryParse(commentIdStr, out var fallbackId)) return null;
        {
            var author = new CommentAuthor(null, "User", null, null);
            return new Comment(
                fallbackId,
                author,
                string.Empty,
                string.Empty,
                null,
                null,
                false,
                false,
                false);
        }
    }

    private static Comment? ParseCommentFromEntityPayload(
        JsonElement entity,
        JsonElement cvm,
        Dictionary<string, JsonElement> entityMap,
        string? commentIdStr = null)
    {
        var props = entity.GetPropertyOrDefault("properties");
        if (string.IsNullOrEmpty(commentIdStr))
            commentIdStr = props.TryGetProperty("commentId", out var pCid) ? pCid.GetString() : null;

        if (string.IsNullOrEmpty(commentIdStr) || !CommentId.TryParse(commentIdStr, out var commentId))
            return null;

        var text = props.GetPropertyOrDefault("content").GetText("content");
        var publishedText = props.GetText("publishedTime");
        var publishedAt = InnerTubeElement.ParseRelativeDate(publishedText);

        var authorEl = entity.GetPropertyOrDefault("author");
        var authorName = authorEl.GetText("displayName");
        var channelIdStr = authorEl.TryGetProperty("channelId", out var chIdEl) ? chIdEl.GetString() : null;
        var channelId = ChannelId.TryParse(channelIdStr, out var cidVal) ? cidVal : (ChannelId?)null;

        Thumbnail? avatar = null;
        var avatarUrl = authorEl.TryGetProperty("avatarThumbnailUrl", out var avUrlEl) ? avUrlEl.GetString() : null;
        if (!string.IsNullOrEmpty(avatarUrl) && Uri.TryCreate(avatarUrl, UriKind.Absolute, out var avUri))
            avatar = new Thumbnail(avUri, 88, 88);

        var author = new CommentAuthor(channelId, authorName,
            channelId != null ? new Uri($"https://www.youtube.com/channel/{channelId}") : null, avatar);

        var toolbar = entity.GetPropertyOrDefault("toolbar");
        var likeText = toolbar.GetText("likeCountNotliked");
        var likeCount = InnerTubeElement.ParseCount(likeText);

        var hasViewModel = cvm.ValueKind == JsonValueKind.Object;
        var isPinned = hasViewModel && cvm.TryGetProperty("pinnedText", out var pt) && !string.IsNullOrEmpty(pt.GetString());
        var isHearted = toolbar.ValueKind == JsonValueKind.Object && toolbar.TryGetProperty("heartActiveTooltip", out _);
        var isEdited = text.Contains("(edited)", StringComparison.OrdinalIgnoreCase);

        var isLiked = false;
        var toolbarStateKey = hasViewModel && cvm.TryGetProperty("toolbarStateKey", out var tsk) ? tsk.GetString() : null;
        if (!string.IsNullOrEmpty(toolbarStateKey) &&
            entityMap.TryGetValue(toolbarStateKey, out var stateEntity) &&
            stateEntity.TryGetProperty("likeState", out var likeStateEl))
        {
            isLiked = string.Equals(likeStateEl.GetString(), "TOOLBAR_LIKE_STATE_LIKED", StringComparison.Ordinal);
        }

        string? likeAction = null;
        string? unlikeAction = null;
        var toolbarSurfaceKey = hasViewModel && cvm.TryGetProperty("toolbarSurfaceKey", out var tsurf)
            ? tsurf.GetString()
            : hasViewModel && cvm.TryGetProperty("surfaceKeys", out var sk1) &&
              sk1.TryGetProperty("toolbarSurfaceKey", out var tsurf2)
                ? tsurf2.GetString()
                : null;
        JsonElement toolbarSurfaceEntity = default;
        if (!string.IsNullOrEmpty(toolbarSurfaceKey) &&
            entityMap.TryGetValue(toolbarSurfaceKey, out toolbarSurfaceEntity))
        {
            likeAction = ExtractPerformCommentAction(toolbarSurfaceEntity.GetPropertyOrDefault("likeCommand"));
            unlikeAction = ExtractPerformCommentAction(toolbarSurfaceEntity.GetPropertyOrDefault("unlikeCommand"));
        }

        if (isLiked)
        {
            var likedText = toolbar.GetText("likeCountLiked");
            if (!string.IsNullOrEmpty(likedText) && InnerTubeElement.ParseCount(likedText) is { } likedCount)
                likeCount = likedCount;
        }

        string? updateAction = null;
        string? deleteAction = null;
        string? replyAction = null;
        var commentSurfaceKey = hasViewModel && cvm.TryGetProperty("commentSurfaceKey", out var csk)
            ? csk.GetString()
            : hasViewModel && cvm.TryGetProperty("surfaceKeys", out var sk2) &&
              sk2.TryGetProperty("commentSurfaceKey", out var csk2)
                ? csk2.GetString()
                : null;
        Thumbnail? gif = null;
        if (!string.IsNullOrEmpty(commentSurfaceKey) &&
            entityMap.TryGetValue(commentSurfaceKey, out var commentSurfaceEntity))
        {
            (updateAction, deleteAction) = ExtractManagementActions(commentSurfaceEntity);
            replyAction = ExtractCreateReplyParams(commentSurfaceEntity);
            gif = ParseCommentGif(commentSurfaceEntity);
        }

        if (toolbarSurfaceEntity.ValueKind == JsonValueKind.Object)
        {
            if (updateAction is null || deleteAction is null)
            {
                var (tu, td) = ExtractManagementActions(toolbarSurfaceEntity);
                updateAction ??= tu;
                deleteAction ??= td;
            }

            replyAction ??= ExtractCreateReplyParams(toolbarSurfaceEntity);
        }

        if (hasViewModel)
        {
            if (updateAction is null || deleteAction is null)
            {
                var (cu, cd) = ExtractManagementActions(cvm);
                updateAction ??= cu;
                deleteAction ??= cd;
            }

            replyAction ??= ExtractCreateReplyParams(cvm);
        }

        if (updateAction is null || deleteAction is null)
        {
            var (eu, ed) = ExtractManagementActions(entity);
            updateAction ??= eu;
            deleteAction ??= ed;
        }

        replyAction ??= ExtractCreateReplyParams(entity);

        var isTranslationAvailable = entity.TryGetProperty("isTranslationAvailable", out var ita) &&
                                     ita.ValueKind == JsonValueKind.True;
        string? translateAction = null;
        if (entity.TryGetProperty("translateData", out var translateData) &&
            translateData.ValueKind == JsonValueKind.Object &&
            translateData.TryGetProperty("translateComment", out var translateComment))
        {
            translateAction = ExtractPerformCommentAction(translateComment);
        }

        return new Comment(
            commentId,
            author,
            text,
            publishedText,
            publishedAt,
            likeCount,
            isPinned,
            isHearted,
            isEdited,
            isLiked,
            new CommentActions(likeAction, unlikeAction, updateAction, deleteAction, replyAction, translateAction),
            isTranslationAvailable)
        {
            Gif = gif
        };
    }

    private static Thumbnail? ParseCommentGif(JsonElement commentSurfaceEntity)
    {
        var attachment = commentSurfaceEntity.GetPropertyOrDefault("imageAttachmentViewModel")
            .GetPropertyOrDefault("commentImageAttachmentViewModel");
        var image = attachment.GetPropertyOrDefault("image");
        if (!string.Equals(
                image.GetText("imageFormatHint"),
                "IMAGE_FORMAT_ANIMATED_WEBP",
                StringComparison.Ordinal))
            return null;

        var sources = image.GetPropertyOrDefault("sources");
        if (sources.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var source in sources.EnumerateArray())
        {
            if (source.ValueKind != JsonValueKind.Object ||
                !source.TryGetProperty("url", out var urlElement) ||
                urlElement.ValueKind != JsonValueKind.String ||
                !Uri.TryCreate(urlElement.GetString(), UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                continue;

            var width = source.TryGetProperty("width", out var widthElement) &&
                        widthElement.TryGetInt32(out var sourceWidth)
                ? sourceWidth
                : attachment.GetPropertyOrDefault("width").TryGetInt32(out var attachmentWidth)
                    ? attachmentWidth
                    : 0;
            var height = source.TryGetProperty("height", out var heightElement) &&
                         heightElement.TryGetInt32(out var sourceHeight)
                ? sourceHeight
                : attachment.GetPropertyOrDefault("height").TryGetInt32(out var attachmentHeight)
                    ? attachmentHeight
                    : 0;

            return new Thumbnail(uri, width, height);
        }

        return null;
    }

    internal static string? ExtractCreateReplyParams(JsonElement element, int depth = 0)
    {
        if (depth > 24)
            return null;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var found = ExtractCreateReplyParams(item, depth + 1);
                if (!string.IsNullOrEmpty(found))
                    return found;
            }

            return null;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return null;

        if (element.TryGetProperty("createCommentReplyEndpoint", out var ccre) &&
            ccre.TryGetProperty("createReplyParams", out var crp) &&
            crp.ValueKind == JsonValueKind.String)
        {
            var value = crp.GetString();
            if (!string.IsNullOrEmpty(value))
                return value;
        }

        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                var found = ExtractCreateReplyParams(prop.Value, depth + 1);
                if (!string.IsNullOrEmpty(found))
                    return found;
            }
        }

        return null;
    }

    private static (string? UpdateAction, string? DeleteAction) ExtractManagementActions(JsonElement menuRoot)
    {
        if (menuRoot.ValueKind != JsonValueKind.Object)
            return (null, null);

        string? updateAction = null;
        string? deleteAction = null;
        ScanManagementActions(menuRoot, false, ref updateAction, ref deleteAction, 0);
        return (updateAction, deleteAction);
    }

    private static void ScanManagementActions(
        JsonElement element,
        bool inDeleteContext,
        ref string? updateAction,
        ref string? deleteAction,
        int depth)
    {
        if (depth > 40 || (updateAction is not null && deleteAction is not null))
            return;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                ScanManagementActions(item, inDeleteContext, ref updateAction, ref deleteAction, depth + 1);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (updateAction is null &&
            element.TryGetProperty("updateCommentEndpoint", out var uce) &&
            uce.TryGetProperty("updateCommentParams", out var ucp) &&
            ucp.ValueKind == JsonValueKind.String)
        {
            var value = ucp.GetString();
            if (!string.IsNullOrEmpty(value))
                updateAction = value;
        }

        var nextDeleteContext = inDeleteContext || IsDeleteMenuItem(element);

        if (deleteAction is null &&
            nextDeleteContext &&
            element.TryGetProperty("performCommentActionEndpoint", out var pcae) &&
            pcae.TryGetProperty("action", out var actionEl) &&
            actionEl.ValueKind == JsonValueKind.String)
        {
            var value = actionEl.GetString();
            if (!string.IsNullOrEmpty(value))
                deleteAction = value;
        }

        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                ScanManagementActions(prop.Value, nextDeleteContext, ref updateAction, ref deleteAction, depth + 1);
        }
    }

    private static bool IsDeleteMenuItem(JsonElement element)
    {
        if (element.TryGetProperty("text", out var textEl) &&
            string.Equals(textEl.GetText().Trim(), "Delete", StringComparison.OrdinalIgnoreCase))
            return true;

        if (element.TryGetProperty("title", out var titleEl) &&
            string.Equals(titleEl.GetText().Trim(), "Delete", StringComparison.OrdinalIgnoreCase))
            return true;

        if (element.TryGetProperty("icon", out var iconEl) &&
            iconEl.TryGetProperty("iconType", out var iconTypeEl) &&
            iconTypeEl.GetString() is { } iconType &&
            (string.Equals(iconType, "DELETE", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(iconType, "TRASH", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(iconType, "OUTLINE_TRASH", StringComparison.OrdinalIgnoreCase)))
            return true;

        if (element.TryGetProperty("leadingImage", out var leadingImage) &&
            leadingImage.TryGetProperty("sources", out var sources) &&
            sources.ValueKind == JsonValueKind.Array)
        {
            foreach (var source in sources.EnumerateArray())
            {
                if (source.TryGetProperty("clientResource", out var cr) &&
                    cr.TryGetProperty("imageName", out var imgNameEl) &&
                    imgNameEl.GetString() is { } imgName &&
                    (string.Equals(imgName, "DELETE", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(imgName, "TRASH", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(imgName, "OUTLINE_TRASH", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
        }

        return false;
    }

    private static Dictionary<string, JsonElement> BuildEntityMap(JsonElement root)
    {
        var map = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        if (!root.TryGetProperty("frameworkUpdates", out var fu) ||
            !fu.TryGetProperty("entityBatchUpdate", out var ebu) ||
            !ebu.TryGetProperty("mutations", out var mutations) ||
            mutations.ValueKind != JsonValueKind.Array) return map;
        foreach (var mutation in mutations.EnumerateArray())
        {
            var key = mutation.TryGetProperty("entityKey", out var ek) ? ek.GetString() : null;
            if (!mutation.TryGetProperty("payload", out var payload)) continue;
            if (payload.TryGetProperty("commentEntityPayload", out var cep))
            {
                var entityKey = cep.TryGetProperty("key", out var k) ? k.GetString() : key;
                if (!string.IsNullOrEmpty(entityKey)) map[entityKey] = cep;
            }
            else if (payload.TryGetProperty("commentSurfaceEntityPayload", out var csep))
            {
                var entityKey = csep.TryGetProperty("key", out var k) ? k.GetString() : key;
                if (!string.IsNullOrEmpty(entityKey)) map[entityKey] = csep;
            }
            else if (payload.TryGetProperty("engagementToolbarSurfaceEntityPayload", out var etsep))
            {
                var entityKey = etsep.TryGetProperty("key", out var k) ? k.GetString() : key;
                if (!string.IsNullOrEmpty(entityKey)) map[entityKey] = etsep;
            }
            else if (payload.TryGetProperty("engagementToolbarStateEntityPayload", out var etstate))
            {
                var entityKey = etstate.TryGetProperty("key", out var k) ? k.GetString() : key;
                if (!string.IsNullOrEmpty(entityKey)) map[entityKey] = etstate;
            }
        }

        return map;
    }
}