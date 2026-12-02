using System.CommandLine;
using static YoutubeAPI.Cli.Commands.CommandRuntime;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Commands;

internal static class CommentCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var comments = new Command("comments", "Manage video comments.");
        var list = new Command("list", "List top-level comments for a video.");
        var listVideo = new Argument<string?>("video") { Arity = ArgumentArity.ZeroOrOne, Description = "Video ID or URL." };
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "top", Description = "Sort order: top, newest." };
        PaginationOptions.AddTo(list);
        list.Arguments.Add(listVideo);
        list.Options.Add(sort);
        SetNetworkAction(list, defs, async (parse, options, ct) =>
        {
            var videoRaw = parse.GetValue(listVideo);
            var pagination = PaginationOptions.Parse(parse);
            var sortRaw = parse.GetValue(sort) ?? "top";
            if (pagination.HasExplicitContinuation && parse.GetResult(sort) is { Implicit: false })
                throw new ArgumentException("--sort cannot be specified with --continuation.");
            var order = sortRaw.ToLowerInvariant() switch
            {
                "top" => CommentSort.Top,
                "newest" => CommentSort.Newest,
                _ => throw new ArgumentException($"Invalid sort '{sortRaw}'. Valid values: top, newest.")
            };
            VideoId? videoId = string.IsNullOrWhiteSpace(videoRaw) ? null : VideoId.Parse(videoRaw);
            if (videoId is null && !pagination.HasExplicitContinuation)
                throw new ArgumentException("Video ID is required unless --continuation is specified.");
            if (videoId is not null && pagination.HasExplicitContinuation)
                throw new ArgumentException("Video ID cannot be specified with --continuation.");
            var continuation = pagination.HasExplicitContinuation ? CommentThreadsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination,
                token => client.Videos.Comments.GetThreadsPageAsync(videoId!.Value, order, token),
                (cont, token) => client.Videos.Comments.GetThreadsPageAsync(cont, token), continuation,
                CliJsonContext.Default.PageEnvelopeCommentThread, CliJsonContext.Default.CommentThread,
                TableFormatter.RenderCommentThreads, cont => cont.Export(), ct);
            return 0;
        });
        comments.Subcommands.Add(list);

        var replies = new Command("replies", "List replies using a continuation or a comment ID.");
        var replyContinuation = new Argument<string?>("continuation") { Arity = ArgumentArity.ZeroOrOne, Description = "Replies continuation token." };
        var replyVideo = new Option<string?>("--video") { Description = "Video ID or URL." };
        var replyComment = new Option<string?>("--comment") { Description = "Top-level comment ID." };
        PaginationOptions.AddTo(replies);
        replies.Arguments.Add(replyContinuation); replies.Options.Add(replyVideo); replies.Options.Add(replyComment);
        SetNetworkAction(replies, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var positional = parse.GetValue(replyContinuation);
            var videoRaw = parse.GetValue(replyVideo);
            var commentRaw = parse.GetValue(replyComment);
            if ((videoRaw is null) != (commentRaw is null) ||
                (positional is not null && (pagination.HasExplicitContinuation || videoRaw is not null)) ||
                (pagination.HasExplicitContinuation && videoRaw is not null) ||
                (positional is null && !pagination.HasExplicitContinuation && videoRaw is null))
                throw new ArgumentException("Specify either a positional continuation, --continuation, or both --video and --comment.");
            var token = positional ?? (pagination.HasExplicitContinuation ? pagination.Continuation : null);
            var continuation = token is null ? null : CommentRepliesContinuation.Import(token);
            var video = videoRaw is null ? (VideoId?)null : VideoId.Parse(videoRaw);
            var comment = commentRaw is null ? (CommentId?)null : CommentId.Parse(commentRaw);
            using var client = CreateClient(options);
            async Task<Page<Comment, CommentRepliesContinuation>> FetchInitial(CancellationToken cancellationToken)
            {
                var thread = await FindThread(client, video!.Value, comment!.Value, cancellationToken);
                return new Page<Comment, CommentRepliesContinuation>(thread.Replies, thread.NextReplies);
            }
            await OutputFormatter.ExecuteCollectionAsync(options, pagination,
                continuation is null ? FetchInitial : cancellationToken => Task.FromException<Page<Comment, CommentRepliesContinuation>>(new InvalidOperationException("A continuation is required.")),
                (cont, cancellationToken) => client.Videos.Comments.GetRepliesPageAsync(cont, cancellationToken),
                continuation, CliJsonContext.Default.PageEnvelopeComment, CliJsonContext.Default.Comment,
                TableFormatter.RenderComments, cont => cont.Export(), ct);
            return 0;
        });
        comments.Subcommands.Add(replies);

        AddCreate(comments, defs);
        AddTranslate(comments, defs);
        AddTargetAction(comments, defs, TargetAction.Reply, "reply", "Reply to a comment.");
        AddTargetAction(comments, defs, TargetAction.Edit, "edit", "Edit a comment.");
        AddTargetAction(comments, defs, TargetAction.Delete, "delete", "Delete a comment.", true);
        AddTargetAction(comments, defs, TargetAction.Like, "like", "Like a comment.");
        AddTargetAction(comments, defs, TargetAction.Unlike, "unlike", "Remove a comment like.");
        return comments;
    }

    private static void AddCreate(Command root, OptionDefinitions defs)
    {
        var command = new Command("create", "Create a top-level comment.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var textArg = new Argument<string>("text") { Description = "Comment text." };
        command.Arguments.Add(videoArg); command.Arguments.Add(textArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var video = VideoId.Parse(parse.GetValue(videoArg)!);
            var text = RequireText(parse.GetValue(textArg)!);
            RequireCookies(options);
            using var client = CreateClient(options);
            var comment = await client.Videos.Comments.CreateAsync(video, text, ct);
            OutputFormatter.ExecuteSingle(options, comment, CliJsonContext.Default.Comment,
                (item, writer) => TableFormatter.RenderComments(new[] { item }, null, writer));
            return 0;
        });
        root.Subcommands.Add(command);
    }

    private static void AddTranslate(Command root, OptionDefinitions defs)
    {
        var command = new Command("translate", "Translate comment text.");
        var idArg = new Argument<string>("comment-id") { Description = "Comment ID." };
        var textArg = new Argument<string>("text") { Description = "Comment text." };
        var language = new Option<string?>("--to") { Description = "Target language." };
        command.Arguments.Add(idArg); command.Arguments.Add(textArg); command.Options.Add(language);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = CommentId.Parse(parse.GetValue(idArg)!);
            var text = RequireText(parse.GetValue(textArg)!);
            using var client = CreateClient(options);
            var translated = new TranslateResult(id, await client.Videos.Comments.TranslateAsync(id, text, parse.GetValue(language), ct));
            OutputFormatter.ExecuteSingle(options, translated, CliJsonContext.Default.TranslateResult,
                (item, writer) => writer.WriteLine(item.Text));
            return 0;
        });
        root.Subcommands.Add(command);
    }

    private enum TargetAction { Reply, Edit, Delete, Like, Unlike }

    private static void AddTargetAction(Command root, OptionDefinitions defs, TargetAction action, string name, string description, bool confirm = false)
    {
        var command = new Command(name, description);
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var idArg = new Argument<string>("comment-id") { Description = "Comment ID." };
        Argument<string>? textArg = action is TargetAction.Reply or TargetAction.Edit
            ? new Argument<string>("text") { Description = "Comment text." } : null;
        command.Arguments.Add(videoArg); command.Arguments.Add(idArg);
        if (textArg is not null) command.Arguments.Add(textArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var video = VideoId.Parse(parse.GetValue(videoArg)!);
            var id = CommentId.Parse(parse.GetValue(idArg)!);
            var text = textArg is null ? null : RequireText(parse.GetValue(textArg)!);
            RequireCookies(options);
            using var client = CreateClient(options);
            var comment = await ResolveComment(client, video, id, ct);
            Comment? updated = null;
            switch (action)
            {
                case TargetAction.Reply:
                    if (!comment.CanReply) throw new PermissionDeniedException($"Comment '{id}' cannot be replied to.");
                    updated = await client.Videos.Comments.ReplyAsync(comment, text!, ct);
                    break;
                case TargetAction.Edit:
                    if (!comment.CanEdit) throw new PermissionDeniedException($"Comment '{id}' cannot be edited.");
                    updated = await client.Videos.Comments.EditAsync(comment, text!, ct);
                    break;
                case TargetAction.Delete:
                    if (!comment.CanDelete) throw new PermissionDeniedException($"Comment '{id}' cannot be deleted.");
                    await client.Videos.Comments.DeleteAsync(comment, ct);
                    break;
                case TargetAction.Like:
                    if (!comment.CanLike) throw new PermissionDeniedException($"Comment '{id}' cannot be liked.");
                    if (!comment.IsLiked) await client.Videos.Comments.LikeAsync(comment, ct);
                    break;
                case TargetAction.Unlike:
                    if (!comment.CanLike) throw new PermissionDeniedException($"Comment '{id}' cannot be unliked.");
                    if (comment.IsLiked) await client.Videos.Comments.UnlikeAsync(comment, ct);
                    break;
            }
            if (updated is not null)
                OutputFormatter.ExecuteSingle(options, updated, CliJsonContext.Default.Comment,
                    (item, writer) => TableFormatter.RenderComments(new[] { item }, null, writer));
            else
            {
                var result = new CommentActionResult(name, id);
                OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.CommentActionResult,
                    (_, writer) => writer.WriteLine(ActionMessage(action, id)));
            }
            return 0;
        }, confirm ? parse => $"Delete comment {CommentId.Parse(parse.GetValue(idArg)!)} from video {VideoId.Parse(parse.GetValue(videoArg)!)}?" : null);
        root.Subcommands.Add(command);
    }

    private static string RequireText(string text) => string.IsNullOrWhiteSpace(text)
        ? throw new ArgumentException("Comment text cannot be empty.") : text;

    private static void RequireCookies(GlobalOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.CookiesPath))
            throw new AuthenticationRequiredException("Comment mutations require authenticated cookies.");
    }

    private static string ActionMessage(TargetAction action, CommentId id) => action switch
    {
        TargetAction.Delete => $"Deleted comment {id}.",
        TargetAction.Like => $"Liked comment {id}.",
        TargetAction.Unlike => $"Removed your like from comment {id}.",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static async Task<Comment> ResolveComment(YouTubeClient client, VideoId video, CommentId id, CancellationToken ct)
    {
        const int totalLimit = 40;
        const int threadPageLimit = totalLimit / 2;
        var dottedParentEnd = id.Value.IndexOf('.');
        var parentId = dottedParentEnd > 0 ? id.Value[..dottedParentEnd] : null;
        var replyContinuations = new List<CommentRepliesContinuation>();
        CommentThreadsContinuation? continuation = null;
        var threadPages = 0;
        while (threadPages < threadPageLimit)
        {
            ct.ThrowIfCancellationRequested();
            threadPages++;
            var page = continuation is null
                ? await client.Videos.Comments.GetThreadsPageAsync(video, CommentSort.Top, ct)
                : await client.Videos.Comments.GetThreadsPageAsync(continuation, ct);
            foreach (var thread in page.Items)
            {
                if (thread.TopLevelComment.Id == id) return thread.TopLevelComment;
                foreach (var reply in thread.Replies) if (reply.Id == id) return reply;
                if (thread.NextReplies is not null &&
                    (parentId is null || thread.TopLevelComment.Id.Value == parentId))
                    replyContinuations.Add(thread.NextReplies);
            }
            continuation = page.Next;
            if (continuation is null) break;
        }

        var remaining = totalLimit - threadPages;
        foreach (var candidate in replyContinuations)
        {
            var next = candidate;
            while (next is not null && remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                remaining--;
                var replyPage = await client.Videos.Comments.GetRepliesPageAsync(next, ct);
                foreach (var reply in replyPage.Items) if (reply.Id == id) return reply;
                next = replyPage.Next;
            }
            if (remaining == 0) break;
        }
        throw NotFound(video, id);
    }

    private static async Task<CommentThread> FindThread(YouTubeClient client, VideoId video, CommentId id, CancellationToken ct)
    {
        var budget = 40;
        CommentThreadsContinuation? continuation = null;
        while (budget > 0)
        {
            ct.ThrowIfCancellationRequested();
            budget--;
            var page = continuation is null
                ? await client.Videos.Comments.GetThreadsPageAsync(video, CommentSort.Top, ct)
                : await client.Videos.Comments.GetThreadsPageAsync(continuation, ct);
            var match = page.Items.FirstOrDefault(thread => thread.TopLevelComment.Id == id);
            if (match is not null) return match;
            continuation = page.Next;
            if (continuation is null) break;
        }
        throw NotFound(video, id);
    }

    private static ResourceNotFoundException NotFound(VideoId video, CommentId id) =>
        new($"Comment '{id}' was not found on video '{video}' within the lookup limit.");

}
