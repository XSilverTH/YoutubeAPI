using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed class PostsHandler(InnerTubeSession session) : IYouTubePostsHandler
{
    private const string ChannelPostsTabParams = "EgVwb3N0c_IGBAoCSgA%3D";
    private const string PostDetailBrowseId = "FEpost_detail";
    private const string FallbackChannelId = "UC0000000000000000000000";

    private readonly Lock _createParamsGate = new();
    private readonly Dictionary<string, string> _createCommentParamsByPostId = new(StringComparer.Ordinal);

    public async Task<Post> GetAsync(PostId postId, CancellationToken cancellationToken)
    {
        var detailParams = await ResolvePostDetailParamsAsync(postId, cancellationToken).ConfigureAwait(false);
        using var doc = await FetchPostDetailDocumentAsync(detailParams, cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        var post = ParseStandalonePost(root, detailParams);
        if (post is null)
        {
            var unavailableMessage = FindUnavailableMessage(root);
            if (!string.IsNullOrEmpty(unavailableMessage))
                throw new ResourceUnavailableException(unavailableMessage);

            throw new ResourceNotFoundException($"Post '{postId.Value}' was not found.");
        }

        CachePostDetailParams(post);
        return ModelBinding.Attach(session.Owner, post);
    }

    public async Task<Page<Post, ChannelPostsContinuation>> GetChannelPostsPageAsync(
        ChannelReference channel,
        CancellationToken cancellationToken)
    {
        var resolvedChannelId = await session.ResolveChannelIdAsync(channel, cancellationToken).ConfigureAwait(false);
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", resolvedChannelId.Value);
                writer.WriteString("params", ChannelPostsTabParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var page = ParseChannelPostsResponse(doc.RootElement, resolvedChannelId.Value);
        CachePageDetailParams(page.Items);
        return ModelBinding.AttachPage(session.Owner, page);
    }

    public async Task<Page<Post, ChannelPostsContinuation>> GetChannelPostsPageAsync(
        ChannelPostsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var page = ParseChannelPostsResponse(doc.RootElement, continuation.Channel);
        CachePageDetailParams(page.Items);
        return ModelBinding.AttachPage(session.Owner, page);
    }

    public async Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostId postId,
        CommentSort sort,
        CancellationToken cancellationToken)
    {
        var detailParams = await ResolvePostDetailParamsAsync(postId, cancellationToken).ConfigureAwait(false);
        using var detailDoc = await FetchPostDetailDocumentAsync(detailParams, cancellationToken).ConfigureAwait(false);
        var detailRoot = detailDoc.RootElement;

        CheckIfPostCommentsDisabled(detailRoot);
        var initialToken = FindInitialPostCommentsToken(detailRoot);
        if (string.IsNullOrEmpty(initialToken))
            return ModelBinding.AttachPage(session.Owner,
                new Page<CommentThread, PostCommentThreadsContinuation>([], null));

        using var commentsDoc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", initialToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var commentsRoot = commentsDoc.RootElement;
        CacheCreateCommentParams(postId.Value, commentsRoot);

        if (sort != CommentSort.Newest)
            return ModelBinding.AttachPage(session.Owner, ParsePostCommentThreadsResponse(commentsRoot, postId.Value, sort));

        var newestToken = CommentsHandler.FindSortContinuationToken(commentsRoot, "Newest");
        if (string.IsNullOrEmpty(newestToken))
            return ModelBinding.AttachPage(session.Owner, ParsePostCommentThreadsResponse(commentsRoot, postId.Value, sort));

        using var newestDoc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", newestToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParsePostCommentThreadsResponse(newestDoc.RootElement, postId.Value, sort));
    }

    public async Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostCommentThreadsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner,
            ParsePostCommentThreadsResponse(doc.RootElement, continuation.PostId, continuation.Sort));
    }

    public async Task<Comment> CreateCommentAsync(
        PostId postId,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        session.EnsureAuthenticated();

        var createCommentParams = await GetOrFetchCreateCommentParamsAsync(postId, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(createCommentParams))
            throw new YouTubeProtocolException(
                "Comment creation parameters were not returned by YouTube for this post.");

        using var doc = await session.PostInnerTubeAsync(
            "comment/create_comment",
            writer =>
            {
                writer.WriteString("createCommentParams", createCommentParams);
                writer.WriteString("commentText", text);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.Attach(session.Owner, CommentsHandler.ParseCreatedComment(doc.RootElement, text));
    }

    public async Task PerformActionAsync(string action, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            "comment/perform_comment_action",
            writer =>
            {
                writer.WriteStartArray("actions");
                writer.WriteStringValue(action);
                writer.WriteEndArray();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (doc.RootElement.TryGetProperty("actionResult", out var actionResult) &&
            actionResult.TryGetProperty("status", out var statusEl) &&
            statusEl.ValueKind == JsonValueKind.String)
        {
            var status = statusEl.GetString();
            if (!string.IsNullOrEmpty(status) &&
                !string.Equals(status, "STATUS_SUCCEEDED", StringComparison.OrdinalIgnoreCase))
                throw new YouTubeProtocolException($"YouTube rejected the post action (status: {status}).");
        }
    }

    private Task<string> ResolvePostDetailParamsAsync(PostId postId, CancellationToken cancellationToken)
    {
        return session.GetOrResolvePostDetailParamsAsync(
            postId,
            async () =>
            {
                using var doc = await session.PostInnerTubeAsync(
                    "navigation/resolve_url",
                    writer => { writer.WriteString("url", $"https://www.youtube.com/post/{postId.Value}"); },
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                var browseEndpoint = doc.RootElement
                    .GetPropertyOrDefault("endpoint")
                    .GetPropertyOrDefault("browseEndpoint");

                var browseId = browseEndpoint.TryGetProperty("browseId", out var bidEl) &&
                               bidEl.ValueKind == JsonValueKind.String
                    ? bidEl.GetString()
                    : null;
                var detailParams = browseEndpoint.TryGetProperty("params", out var paramsEl) &&
                                   paramsEl.ValueKind == JsonValueKind.String
                    ? paramsEl.GetString()
                    : null;

                if (!string.Equals(browseId, PostDetailBrowseId, StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(detailParams))
                    throw new ResourceNotFoundException($"Post '{postId.Value}' was not found.");

                return detailParams;
            },
            cancellationToken);
    }

    private Task<JsonDocument> FetchPostDetailDocumentAsync(string detailParams, CancellationToken cancellationToken)
    {
        return session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", PostDetailBrowseId);
                writer.WriteString("params", detailParams);
            },
            cancellationToken: cancellationToken);
    }

    private async Task<string?> GetOrFetchCreateCommentParamsAsync(
        PostId postId,
        CancellationToken cancellationToken)
    {
        lock (_createParamsGate)
        {
            if (_createCommentParamsByPostId.TryGetValue(postId.Value, out var cached) &&
                !string.IsNullOrEmpty(cached))
                return cached;
        }

        var detailParams = await ResolvePostDetailParamsAsync(postId, cancellationToken).ConfigureAwait(false);
        using var detailDoc = await FetchPostDetailDocumentAsync(detailParams, cancellationToken).ConfigureAwait(false);
        var detailRoot = detailDoc.RootElement;

        CheckIfPostCommentsDisabled(detailRoot);
        var initialToken = FindInitialPostCommentsToken(detailRoot);
        if (string.IsNullOrEmpty(initialToken))
            return null;

        using var commentsDoc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", initialToken); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return CacheCreateCommentParams(postId.Value, commentsDoc.RootElement);
    }

    private string? CacheCreateCommentParams(string postId, JsonElement root)
    {
        var createParams = CommentsHandler.ExtractCreateCommentParams(root);
        lock (_createParamsGate)
        {
            if (!string.IsNullOrEmpty(createParams))
                _createCommentParamsByPostId[postId] = createParams;
            else
                _createCommentParamsByPostId.Remove(postId);
        }

        return createParams;
    }

    private void CachePageDetailParams(IReadOnlyList<Post> posts)
    {
        foreach (var post in posts)
            CachePostDetailParams(post);
    }

    internal void CachePostDetailParams(Post post)
    {
        if (!string.IsNullOrWhiteSpace(post.DetailParams.Value))
            session.TryCachePostDetailParams(post.Id, post.DetailParams.Value);

        if (post.Attachment is SharedPostAttachment shared)
            CachePostDetailParams(shared.OriginalPost);
    }

    internal static Post? ParseStandalonePost(JsonElement root, string? fallbackDetailParams = null)
    {
        var posts = new List<Post>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectPosts(root, posts, ref continuationToken, ref trackingParams, includeShelves: false);
        if (posts.Count == 0)
            return null;

        var post = posts[0];
        if (string.IsNullOrWhiteSpace(post.DetailParams.Value) && !string.IsNullOrWhiteSpace(fallbackDetailParams))
            post = post with { DetailParams = new ModelState<string?>(fallbackDetailParams) };

        return post;
    }

    internal static Page<Post, ChannelPostsContinuation> ParseChannelPostsResponse(
        JsonElement root,
        string? channelRef)
    {
        var items = new List<Post>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectPosts(root, items, ref continuationToken, ref trackingParams, includeShelves: false);

        if (ChannelId.TryParse(channelRef, out var fallbackId))
        {
            var fallbackChannel = new ChannelSummary(
                fallbackId,
                fallbackId.Value,
                null,
                new Uri($"https://www.youtube.com/channel/{fallbackId}"),
                [],
                false,
                null);

            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Author.Id.Value == FallbackChannelId)
                    items[i] = items[i] with { Author = fallbackChannel };
            }
        }

        var next = !string.IsNullOrEmpty(continuationToken)
            ? new ChannelPostsContinuation(continuationToken, channelRef, trackingParams)
            : null;

        return new Page<Post, ChannelPostsContinuation>(items, next);
    }

    internal static Page<CommentThread, PostCommentThreadsContinuation> ParsePostCommentThreadsResponse(
        JsonElement root,
        string? postId,
        CommentSort sort)
    {
        var (threads, continuationToken, trackingParams) =
            CommentsHandler.ParseCommentThreadsCore(root, CommentRepliesContinuation.BrowseEndpoint);

        var next = !string.IsNullOrEmpty(continuationToken)
            ? new PostCommentThreadsContinuation(continuationToken, postId, sort, trackingParams)
            : null;

        return new Page<CommentThread, PostCommentThreadsContinuation>(threads, next);
    }

    internal static void CheckIfPostCommentsDisabled(JsonElement root)
    {
        foreach (var isr in EnumeratePostCommentSections(root))
        {
            if (!isr.TryGetProperty("contents", out var contents) || contents.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in contents.EnumerateArray())
            {
                if (item.TryGetProperty("messageRenderer", out var mr))
                {
                    var text = mr.GetText();
                    if (text.Contains("turned off", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("disabled", StringComparison.OrdinalIgnoreCase))
                        throw new CommentsUnavailableException(text);
                }
                else if (item.TryGetProperty("commentsEntryPointRenderer", out var cepr))
                {
                    var text = cepr.GetText("headerText");
                    if (text.Contains("turned off", StringComparison.OrdinalIgnoreCase) ||
                        text.Contains("disabled", StringComparison.OrdinalIgnoreCase))
                        throw new CommentsUnavailableException(text);
                }
            }
        }
    }

    internal static string? FindInitialPostCommentsToken(JsonElement root)
    {
        foreach (var isr in EnumeratePostCommentSections(root))
        {
            if (!isr.TryGetProperty("contents", out var contents) || contents.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in contents.EnumerateArray())
            {
                var (tok, _) = item.ExtractContinuation();
                if (!string.IsNullOrEmpty(tok))
                    return tok;
            }
        }

        return null;
    }

    private static List<JsonElement> EnumeratePostCommentSections(JsonElement root)
    {
        var sections = new List<JsonElement>();
        CollectCommentSections(root, sections);
        return sections;
    }

    private static void CollectCommentSections(JsonElement element, List<JsonElement> sections)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectCommentSections(item, sections);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (element.TryGetProperty("itemSectionRenderer", out var isr))
        {
            var targetId = isr.TryGetProperty("targetId", out var tid) ? tid.GetString() ?? "" : "";
            var secId = isr.TryGetProperty("sectionIdentifier", out var sid) ? sid.GetString() ?? "" : "";

            if (targetId.Contains("comment", StringComparison.OrdinalIgnoreCase) ||
                secId.Contains("comment", StringComparison.OrdinalIgnoreCase))
            {
                sections.Add(isr);
                return;
            }
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectCommentSections(contents, sections);
        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr))
            CollectCommentSections(tcbrr, sections);
        if (element.TryGetProperty("tabs", out var tabs))
            CollectCommentSections(tabs, sections);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectCommentSections(tc, sections);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectCommentSections(slr, sections);
    }

    private static string? FindUnavailableMessage(JsonElement root)
    {
        if (root.TryGetProperty("alerts", out var alerts) && alerts.ValueKind == JsonValueKind.Array)
        {
            foreach (var alert in alerts.EnumerateArray())
            {
                if (alert.TryGetProperty("alertRenderer", out var ar))
                {
                    var text = ar.GetText("text");
                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }
            }
        }

        return null;
    }

    private static void CollectPosts(
        JsonElement element,
        List<Post> items,
        ref string? continuationToken,
        ref string? trackingParams,
        bool includeShelves)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectPosts(item, items, ref continuationToken, ref trackingParams, includeShelves);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok))
        {
            continuationToken = tok;
            trackingParams = trk;
            return;
        }

        var parsed = TryParsePostContainer(element);
        if (parsed is not null)
        {
            items.Add(parsed);
            return;
        }

        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr) &&
            tcbrr.TryGetProperty("tabs", out var tabs) &&
            tabs.ValueKind == JsonValueKind.Array)
        {
            var hasSelectedTab = false;
            foreach (var tab in tabs.EnumerateArray())
            {
                if (tab.TryGetProperty("tabRenderer", out var selectedTr) &&
                    selectedTr.TryGetProperty("selected", out var sel) &&
                    sel.ValueKind == JsonValueKind.True)
                {
                    hasSelectedTab = true;
                    if (selectedTr.TryGetProperty("content", out var selectedContent))
                        CollectPosts(selectedContent, items, ref continuationToken, ref trackingParams, includeShelves);
                }
            }

            if (!hasSelectedTab)
            {
                foreach (var tab in tabs.EnumerateArray())
                {
                    if (tab.TryGetProperty("tabRenderer", out var fallbackTr) &&
                        fallbackTr.TryGetProperty("content", out var fallbackContent))
                        CollectPosts(fallbackContent, items, ref continuationToken, ref trackingParams, includeShelves);
                }
            }

            return;
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectPosts(contents, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("items", out var listItems))
            CollectPosts(listItems, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("richItemRenderer", out var rir) && rir.TryGetProperty("content", out var rc))
            CollectPosts(rc, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectPosts(tc, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("richGridRenderer", out var rgr))
            CollectPosts(rgr, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectPosts(slr, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
        {
            var targetId = isr.TryGetProperty("targetId", out var tid) ? tid.GetString() ?? "" : "";
            var secId = isr.TryGetProperty("sectionIdentifier", out var sid) ? sid.GetString() ?? "" : "";
            if (!targetId.Contains("comment", StringComparison.OrdinalIgnoreCase) &&
                !secId.Contains("comment", StringComparison.OrdinalIgnoreCase))
                CollectPosts(isr, items, ref continuationToken, ref trackingParams, includeShelves);
        }

        if (includeShelves)
        {
            string? ignoredTok = null;
            string? ignoredTrk = null;
            if (element.TryGetProperty("richSectionRenderer", out var rsr) && rsr.TryGetProperty("content", out var rsc))
                CollectPosts(rsc, items, ref ignoredTok, ref ignoredTrk, includeShelves);
            if (element.TryGetProperty("richShelfRenderer", out var rshr) && rshr.TryGetProperty("contents", out var rshc))
                CollectPosts(rshc, items, ref ignoredTok, ref ignoredTrk, includeShelves);
            if (element.TryGetProperty("shelfRenderer", out var sr) && sr.TryGetProperty("content", out var sc))
                CollectPosts(sc, items, ref ignoredTok, ref ignoredTrk, includeShelves);
            if (element.TryGetProperty("horizontalListRenderer", out var hlr) && hlr.TryGetProperty("items", out var hli))
                CollectPosts(hli, items, ref ignoredTok, ref ignoredTrk, includeShelves);
        }

        if (element.TryGetProperty("onResponseReceivedActions", out var actions))
            CollectPosts(actions, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("onResponseReceivedEndpoints", out var endpoints))
            CollectPosts(endpoints, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectPosts(acia, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var rcic))
            CollectPosts(rcic, items, ref continuationToken, ref trackingParams, includeShelves);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectPosts(ci, items, ref continuationToken, ref trackingParams, includeShelves);
    }

    internal static Post? TryParsePostContainer(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        if (element.TryGetProperty("backstagePostThreadRenderer", out var thread) &&
            thread.TryGetProperty("post", out var innerPost))
            return TryParsePostContainer(innerPost);

        if (element.TryGetProperty("backstagePostRenderer", out var bpr))
            return ParseBackstagePost(bpr);

        if (element.TryGetProperty("postRenderer", out var pr))
            return ParseBackstagePost(pr);

        if (element.TryGetProperty("sharedPostRenderer", out var spr))
            return ParseSharedPost(spr);

        return null;
    }

    internal static Post? ParseBackstagePost(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var postIdStr = element.TryGetProperty("postId", out var pidEl) ? pidEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(postIdStr) || !PostId.TryParse(postIdStr, out var postId))
            return null;

        var authorName = GetOptionalText(element, "authorText");
        if (string.IsNullOrWhiteSpace(authorName))
            authorName = "Unknown";

        var authorEndpoint = element.GetPropertyOrDefault("authorEndpoint");
        var (authorChannelId, authorHandle) = ExtractAuthorIdentity(authorEndpoint, element.GetPropertyOrDefault("authorText"), element);
        var authorThumbnails = element.GetThumbnails("authorThumbnail");
        var isVerified = element.IsVerified();

        var author = new ChannelSummary(
            authorChannelId,
            authorName,
            authorHandle,
            new Uri($"https://www.youtube.com/channel/{authorChannelId}"),
            authorThumbnails,
            isVerified,
            null);

        var text = GetOptionalText(element, "contentText") ?? string.Empty;
        var textRuns = ParseTextRuns(element.GetPropertyOrDefault("contentText"));

        var publishedText = GetOptionalText(element, "publishedTimeText") ?? string.Empty;
        var publishedAt = InnerTubeElement.ParseRelativeDate(publishedText);
        var isEdited = publishedText.Contains("(edited)", StringComparison.OrdinalIgnoreCase);
        var isMembersOnly = element.TryGetProperty("sponsorsOnlyBadge", out _);

        var likeCount = ParseVoteCount(element);
        long? commentCount = null;
        var isLiked = false;
        var isDisliked = false;
        string? likeAction = null;
        string? unlikeAction = null;
        string? dislikeAction = null;
        string? undislikeAction = null;

        if (element.TryGetProperty("voteStatus", out var voteStatusEl) && voteStatusEl.ValueKind == JsonValueKind.String)
        {
            var voteStatus = voteStatusEl.GetString();
            if (string.Equals(voteStatus, "LIKE", StringComparison.OrdinalIgnoreCase))
                isLiked = true;
            else if (string.Equals(voteStatus, "DISLIKE", StringComparison.OrdinalIgnoreCase))
                isDisliked = true;
        }

        if (element.TryGetProperty("actionButtons", out var ab) &&
            ab.TryGetProperty("commentActionButtonsRenderer", out var cabr))
        {
            if (cabr.TryGetProperty("likeButton", out var likeBtn) &&
                likeBtn.TryGetProperty("toggleButtonRenderer", out var likeTbr))
            {
                if (likeTbr.TryGetProperty("isToggled", out var it) && it.ValueKind == JsonValueKind.True)
                    isLiked = true;

                likeAction = ExtractPerformCommentAction(likeTbr.GetPropertyOrDefault("defaultServiceEndpoint"));
                unlikeAction = ExtractPerformCommentAction(likeTbr.GetPropertyOrDefault("toggledServiceEndpoint"));
            }

            if (cabr.TryGetProperty("dislikeButton", out var dislikeBtn) &&
                dislikeBtn.TryGetProperty("toggleButtonRenderer", out var dislikeTbr))
            {
                if (dislikeTbr.TryGetProperty("isToggled", out var it) && it.ValueKind == JsonValueKind.True)
                    isDisliked = true;

                dislikeAction = ExtractPerformCommentAction(dislikeTbr.GetPropertyOrDefault("defaultServiceEndpoint"));
                undislikeAction = ExtractPerformCommentAction(dislikeTbr.GetPropertyOrDefault("toggledServiceEndpoint"));
            }

            if (cabr.TryGetProperty("replyButton", out var replyBtn) &&
                replyBtn.TryGetProperty("buttonRenderer", out var replyBr))
            {
                var replyText = GetOptionalText(replyBr, "text");
                commentCount = InnerTubeElement.ParseCount(replyText);
            }
        }

        var detailParams = ExtractPostDetailParams(element);
        var attachment = element.TryGetProperty("backstageAttachment", out var attachmentEl)
            ? ParseAttachment(attachmentEl)
            : null;

        return new Post(
            postId,
            author,
            postId.ToUri(),
            text,
            publishedText,
            publishedAt,
            likeCount,
            commentCount,
            isEdited,
            isMembersOnly,
            attachment,
            isLiked,
            isDisliked,
            new PostActions(likeAction, unlikeAction, dislikeAction, undislikeAction),
            detailParams)
        {
            TextRuns = textRuns
        };
    }

    internal static Post? ParseSharedPost(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        var postIdStr = element.TryGetProperty("postId", out var pidEl) ? pidEl.GetString() : null;
        if (string.IsNullOrWhiteSpace(postIdStr) || !PostId.TryParse(postIdStr, out var postId))
            return null;

        var authorName = GetOptionalText(element, "displayName");
        if (string.IsNullOrWhiteSpace(authorName))
            authorName = "Unknown";

        var authorEndpoint = element.GetPropertyOrDefault("endpoint");
        var (authorChannelId, authorHandle) = ExtractAuthorIdentity(authorEndpoint, element.GetPropertyOrDefault("displayName"), element);
        var authorThumbnails = element.GetThumbnails("thumbnail");
        var isVerified = element.IsVerified();

        var author = new ChannelSummary(
            authorChannelId,
            authorName,
            authorHandle,
            new Uri($"https://www.youtube.com/channel/{authorChannelId}"),
            authorThumbnails,
            isVerified,
            null);

        var text = GetOptionalText(element, "content") ?? string.Empty;
        var textRuns = ParseTextRuns(element.GetPropertyOrDefault("content"));

        var publishedText = GetOptionalText(element, "publishedTimeText") ?? string.Empty;
        var publishedAt = InnerTubeElement.ParseRelativeDate(publishedText);
        var isEdited = publishedText.Contains("(edited)", StringComparison.OrdinalIgnoreCase);
        var isMembersOnly = element.TryGetProperty("sponsorsOnlyBadge", out _);

        PostAttachment? attachment = null;
        if (element.TryGetProperty("originalPost", out var originalPostEl))
        {
            var originalPost = TryParsePostContainer(originalPostEl);
            if (originalPost is not null)
                attachment = new SharedPostAttachment(originalPost);
        }

        var detailParams = ExtractPostDetailParams(element);

        return new Post(
            postId,
            author,
            postId.ToUri(),
            text,
            publishedText,
            publishedAt,
            null,
            null,
            isEdited,
            isMembersOnly,
            attachment,
            false,
            false,
            default,
            detailParams)
        {
            TextRuns = textRuns
        };
    }

    internal static PostAttachment? ParseAttachment(JsonElement backstageAttachment)
    {
        if (backstageAttachment.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var prop in backstageAttachment.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
                continue;

            switch (prop.Name)
            {
                case "backstageImageRenderer":
                    return ParseImageAttachment(prop.Value);

                case "postMultiImageRenderer":
                    return ParseMultiImageAttachment(prop.Value);

                case "pollRenderer":
                    return ParsePollAttachment(prop.Value);

                case "quizRenderer":
                    return ParseQuizAttachment(prop.Value);

                case "videoRenderer":
                {
                    var video = SearchHandler.ParseVideoSummary(prop.Value);
                    if (video is not null)
                        return new VideoPostAttachment(video);
                    break;
                }

                case "playlistRenderer":
                {
                    var playlist = SearchHandler.ParsePlaylistSummary(prop.Value);
                    if (playlist is not null)
                        return new PlaylistPostAttachment(playlist);
                    break;
                }

                default:
                    return new UnknownPostAttachment(prop.Name);
            }
        }

        return null;
    }

    private static ImagePostAttachment ParseImageAttachment(JsonElement renderer)
    {
        var images = renderer.GetThumbnails("image");
        if (images.Count == 0)
            images = renderer.GetThumbnails();

        return new ImagePostAttachment(images);
    }

    private static MultiImagePostAttachment ParseMultiImageAttachment(JsonElement renderer)
    {
        var gallery = new List<IReadOnlyList<Thumbnail>>();
        if (renderer.TryGetProperty("images", out var imagesEl) && imagesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in imagesEl.EnumerateArray())
            {
                var target = item.TryGetProperty("backstageImageRenderer", out var bir) ? bir : item;
                var thumbnails = target.GetThumbnails("image");
                if (thumbnails.Count == 0)
                    thumbnails = target.GetThumbnails();

                if (thumbnails.Count > 0)
                    gallery.Add(thumbnails);
            }
        }

        return new MultiImagePostAttachment(gallery);
    }

    private static PollPostAttachment ParsePollAttachment(JsonElement poll)
    {
        var pollType = poll.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
            ? typeEl.GetString()
            : null;
        var isImagePoll = string.Equals(pollType, "POLL_TYPE_IMAGE", StringComparison.OrdinalIgnoreCase);

        var totalVotesText = GetOptionalText(poll, "totalVotes");
        var totalVotes = InnerTubeElement.ParseCount(totalVotesText);

        var choices = new List<PollChoice>();
        if (poll.TryGetProperty("choices", out var choicesEl) && choicesEl.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var choiceEl in choicesEl.EnumerateArray())
            {
                var text = GetOptionalText(choiceEl, "text") ?? string.Empty;
                var images = choiceEl.TryGetProperty("image", out var imgEl)
                    ? imgEl.GetThumbnails()
                    : [];
                if (images.Count > 0)
                    isImagePoll = true;

                var isSelected = choiceEl.TryGetProperty("selected", out var selEl) &&
                                 selEl.ValueKind == JsonValueKind.True;

                var voteRatio = ExtractVoteRatio(choiceEl, isSelected);
                var votePercentage = ExtractVotePercentage(choiceEl, isSelected);

                var selectAction = ExtractChoiceSelectAction(choiceEl);
                var deselectAction = ExtractPerformCommentAction(choiceEl.GetPropertyOrDefault("deselectServiceEndpoint"));

                choices.Add(new PollChoice(
                    index++,
                    text,
                    images,
                    isSelected,
                    voteRatio,
                    votePercentage,
                    new PollChoiceActions(selectAction, deselectAction)));
            }
        }

        return new PollPostAttachment(isImagePoll, totalVotes, totalVotesText, choices);
    }

    private static QuizPostAttachment ParseQuizAttachment(JsonElement quiz)
    {
        var totalVotesText = GetOptionalText(quiz, "totalVotes");
        var totalVotes = InnerTubeElement.ParseCount(totalVotesText);

        var choices = new List<QuizChoice>();
        if (quiz.TryGetProperty("choices", out var choicesEl) && choicesEl.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var choiceEl in choicesEl.EnumerateArray())
            {
                var text = GetOptionalText(choiceEl, "text") ?? string.Empty;
                bool? isCorrect = choiceEl.TryGetProperty("isCorrect", out var correctEl) &&
                                  correctEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? correctEl.GetBoolean()
                    : null;
                var explanation = GetOptionalText(choiceEl, "explanation");
                var isSelected = choiceEl.TryGetProperty("selected", out var selEl) &&
                                 selEl.ValueKind == JsonValueKind.True;

                var voteRatio = ExtractVoteRatio(choiceEl, isSelected);
                var votePercentage = ExtractVotePercentage(choiceEl, isSelected);

                var selectAction = ExtractChoiceSelectAction(choiceEl);
                var deselectAction = ExtractPerformCommentAction(choiceEl.GetPropertyOrDefault("deselectServiceEndpoint"));

                choices.Add(new QuizChoice(
                    index++,
                    text,
                    isCorrect,
                    explanation,
                    isSelected,
                    voteRatio,
                    votePercentage,
                    new PollChoiceActions(selectAction, deselectAction)));
            }
        }

        return new QuizPostAttachment(totalVotes, totalVotesText, choices);
    }

    private static double? ExtractVoteRatio(JsonElement choice, bool isSelected)
    {
        if (isSelected)
        {
            if (TryGetDouble(choice, "voteRatioIfSelected", out var selectedRatio))
                return selectedRatio;
            if (TryGetDouble(choice, "voteRatio", out var directRatio))
                return directRatio;
            return null;
        }

        if (TryGetDouble(choice, "voteRatio", out var ratio))
            return ratio;
        if (TryGetDouble(choice, "voteRatioIfNotSelected", out var notSelectedRatio))
            return notSelectedRatio;
        return null;
    }

    private static string? ExtractVotePercentage(JsonElement choice, bool isSelected)
    {
        if (isSelected)
            return GetOptionalText(choice, "votePercentageIfSelected")
                   ?? GetOptionalText(choice, "votePercentage");

        return GetOptionalText(choice, "votePercentage")
               ?? GetOptionalText(choice, "votePercentageIfNotSelected");
    }

    private static string? GetOptionalText(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var prop))
            return null;

        return NullIfWhiteSpace(prop.GetText(string.Empty));
    }

    private static bool TryGetDouble(JsonElement element, string propertyName, out double value)
    {
        if (element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetDouble(out value))
            return true;

        value = default;
        return false;
    }

    private static string? ExtractChoiceSelectAction(JsonElement choice)
    {
        var select = ExtractPerformCommentAction(choice.GetPropertyOrDefault("selectServiceEndpoint"));
        if (!string.IsNullOrWhiteSpace(select))
            return select;

        return ExtractPerformCommentAction(choice.GetPropertyOrDefault("serviceEndpoint"));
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

    private static (ChannelId ChannelId, string? Handle) ExtractAuthorIdentity(
        JsonElement authorEndpoint,
        JsonElement authorText,
        JsonElement container)
    {
        string? channelIdStr = null;
        string? handle = null;

        TryReadBrowseEndpoint(authorEndpoint, ref channelIdStr, ref handle);

        if (authorText.ValueKind == JsonValueKind.Object &&
            authorText.TryGetProperty("runs", out var runs) &&
            runs.ValueKind == JsonValueKind.Array)
        {
            foreach (var run in runs.EnumerateArray())
            {
                TryReadBrowseEndpoint(run.GetPropertyOrDefault("navigationEndpoint"), ref channelIdStr, ref handle);
                if (!string.IsNullOrWhiteSpace(channelIdStr) && !string.IsNullOrWhiteSpace(handle))
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(channelIdStr))
            channelIdStr = container.FindBrowseId();

        var channelId = ChannelId.TryParse(channelIdStr, out var parsed)
            ? parsed
            : new ChannelId(FallbackChannelId);

        return (channelId, handle);
    }

    private static void TryReadBrowseEndpoint(JsonElement endpoint, ref string? channelId, ref string? handle)
    {
        if (endpoint.ValueKind != JsonValueKind.Object ||
            !endpoint.TryGetProperty("browseEndpoint", out var be) ||
            be.ValueKind != JsonValueKind.Object)
            return;

        if (string.IsNullOrWhiteSpace(channelId) &&
            be.TryGetProperty("browseId", out var bid) &&
            bid.ValueKind == JsonValueKind.String &&
            ChannelId.TryParse(bid.GetString(), out var parsedId))
            channelId = parsedId.Value;

        if (string.IsNullOrWhiteSpace(handle) &&
            be.TryGetProperty("canonicalBaseUrl", out var cbu) &&
            cbu.ValueKind == JsonValueKind.String)
        {
            var raw = cbu.GetString()?.Trim();
            if (!string.IsNullOrEmpty(raw))
            {
                if (raw.StartsWith("/@", StringComparison.Ordinal))
                    handle = raw[1..];
                else if (raw.StartsWith('@'))
                    handle = raw;
            }
        }
    }

    private static long? ParseVoteCount(JsonElement element)
    {
        if (!element.TryGetProperty("voteCount", out var voteCountEl))
            return null;

        var text = voteCountEl.GetText();
        return InnerTubeElement.ParseCount(text);
    }

    private static string? ExtractPostDetailParams(JsonElement element)
    {
        // 1. Direct navigationEndpoint (postRenderer, sharedPostRenderer)
        if (TryExtractDetailParamsFromEndpoint(element.GetPropertyOrDefault("navigationEndpoint")) is { } directParams)
            return directParams;

        // 2. publishedTimeText.runs[].navigationEndpoint
        if (element.TryGetProperty("publishedTimeText", out var published) &&
            published.TryGetProperty("runs", out var runs) &&
            runs.ValueKind == JsonValueKind.Array)
        {
            foreach (var run in runs.EnumerateArray())
            {
                if (TryExtractDetailParamsFromEndpoint(run.GetPropertyOrDefault("navigationEndpoint")) is { } runParams)
                    return runParams;
            }
        }

        // 3. actionButtons.commentActionButtonsRenderer.replyButton.buttonRenderer.navigationEndpoint
        var replyEndpoint = element
            .GetPropertyOrDefault("actionButtons")
            .GetPropertyOrDefault("commentActionButtonsRenderer")
            .GetPropertyOrDefault("replyButton")
            .GetPropertyOrDefault("buttonRenderer")
            .GetPropertyOrDefault("navigationEndpoint");
        if (TryExtractDetailParamsFromEndpoint(replyEndpoint) is { } replyParams)
            return replyParams;

        // 4. voteButton.buttonRenderer.navigationEndpoint
        var voteEndpoint = element
            .GetPropertyOrDefault("voteButton")
            .GetPropertyOrDefault("buttonRenderer")
            .GetPropertyOrDefault("navigationEndpoint");
        if (TryExtractDetailParamsFromEndpoint(voteEndpoint) is { } voteParams)
            return voteParams;

        return null;
    }

    private static string? TryExtractDetailParamsFromEndpoint(JsonElement endpoint)
    {
        if (endpoint.ValueKind != JsonValueKind.Object ||
            !endpoint.TryGetProperty("browseEndpoint", out var be) ||
            be.ValueKind != JsonValueKind.Object)
            return null;

        if (!be.TryGetProperty("browseId", out var bidEl) ||
            !string.Equals(bidEl.GetString(), PostDetailBrowseId, StringComparison.Ordinal))
            return null;

        if (!be.TryGetProperty("params", out var paramsEl) ||
            paramsEl.ValueKind != JsonValueKind.String)
            return null;

        var value = paramsEl.GetString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static List<PostTextRun> ParseTextRuns(JsonElement contentElement)
    {
        if (contentElement.ValueKind != JsonValueKind.Object ||
            !contentElement.TryGetProperty("runs", out var runsEl) ||
            runsEl.ValueKind != JsonValueKind.Array)
            return [];

        var results = new List<PostTextRun>();
        foreach (var run in runsEl.EnumerateArray())
        {
            var text = run.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String
                ? textEl.GetString() ?? string.Empty
                : string.Empty;

            Uri? url = null;
            ChannelId? channelId = null;
            VideoId? videoId = null;
            var isHashtag = false;

            if (run.TryGetProperty("navigationEndpoint", out var nav) && nav.ValueKind == JsonValueKind.Object)
            {
                if (nav.TryGetProperty("watchEndpoint", out var watch) &&
                    watch.TryGetProperty("videoId", out var vidEl) &&
                    VideoId.TryParse(vidEl.GetString(), out var parsedVideoId))
                {
                    videoId = parsedVideoId;
                    url = new Uri($"https://www.youtube.com/watch?v={parsedVideoId.Value}");
                }
                else if (nav.TryGetProperty("browseEndpoint", out var browse))
                {
                    var browseId = browse.TryGetProperty("browseId", out var bidEl) ? bidEl.GetString() : null;
                    var canonicalUrl = browse.TryGetProperty("canonicalBaseUrl", out var cbuEl) ? cbuEl.GetString() : null;

                    if (ChannelId.TryParse(browseId, out var parsedChannelId))
                    {
                        channelId = parsedChannelId;
                        url = new Uri($"https://www.youtube.com/channel/{parsedChannelId.Value}");
                    }
                    else if (string.Equals(browseId, "FEhashtag", StringComparison.OrdinalIgnoreCase) ||
                             (!string.IsNullOrEmpty(canonicalUrl) &&
                              canonicalUrl.StartsWith("/hashtag/", StringComparison.OrdinalIgnoreCase)) ||
                             text.StartsWith('#'))
                    {
                        isHashtag = true;
                        if (!string.IsNullOrWhiteSpace(canonicalUrl) &&
                            Uri.TryCreate("https://www.youtube.com" + canonicalUrl, UriKind.Absolute, out var hashtagUri))
                            url = hashtagUri;
                    }
                }
                else if (nav.TryGetProperty("urlEndpoint", out var urlEp) &&
                         urlEp.TryGetProperty("url", out var rawUrlEl) &&
                         rawUrlEl.ValueKind == JsonValueKind.String)
                {
                    url = UnwrapExternalUrl(rawUrlEl.GetString());
                }
            }

            results.Add(new PostTextRun(text, url, channelId, videoId, isHashtag));
        }

        return results;
    }

    private static Uri? UnwrapExternalUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return null;

        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            return null;

        if (YouTubeUrlParser.IsValidYouTubeHost(uri.Host) &&
            uri.AbsolutePath.Equals("/redirect", StringComparison.OrdinalIgnoreCase))
        {
            var query = YouTubeUrlParser.ParseQueryString(uri.Query);
            if ((query.TryGetValue("q", out var target) || query.TryGetValue("url", out target)) &&
                Uri.TryCreate(target, UriKind.Absolute, out var unwrapped) &&
                (unwrapped.Scheme == Uri.UriSchemeHttp || unwrapped.Scheme == Uri.UriSchemeHttps))
                return unwrapped;
        }

        return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
