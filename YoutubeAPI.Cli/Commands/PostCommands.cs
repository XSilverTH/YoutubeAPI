using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Commands;

using static CommandRuntime;

internal static class PostCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var post = new Command("post", "Post metadata, comments, reactions, polls, and quizzes.");

        var info = new Command("info", "Retrieve details for a YouTube post.");
        var infoArg = new Argument<string>("post") { Description = "Post ID or URL." };
        info.Arguments.Add(infoArg);
        SetNetworkAction(info, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(infoArg)!);
            using var client = CreateClient(globals);
            var item = await client.Posts.GetAsync(postId, ct);
            OutputFormatter.ExecuteSingle(globals, item, CliJsonContext.Default.Post, TableFormatter.RenderPost);
            return 0;
        });
        post.Subcommands.Add(info);

        var comments = new Command("comments", "List top-level comments on a post.");
        var commentsArg = new Argument<string?>("post") { Arity = ArgumentArity.ZeroOrOne, Description = "Post ID or URL." };
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "top", Description = "Sort order: top, newest." };
        comments.Arguments.Add(commentsArg);
        comments.Options.Add(sort);
        PaginationOptions.AddTo(comments);
        SetNetworkAction(comments, defs, async (parse, globals, ct) =>
        {
            var rawPost = parse.GetValue(commentsArg);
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

            PostId? postId = string.IsNullOrWhiteSpace(rawPost) ? null : PostId.Parse(rawPost);
            if (postId is null && !pagination.HasExplicitContinuation)
                throw new ArgumentException("Post ID or URL is required unless --continuation is specified.");
            if (postId is not null && pagination.HasExplicitContinuation)
                throw new ArgumentException("Post ID or URL cannot be specified with --continuation.");

            var continuation = pagination.HasExplicitContinuation
                ? PostCommentThreadsContinuation.Import(pagination.Continuation!)
                : null;

            using var client = CreateClient(globals);
            await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
                token => client.Posts.GetCommentsPageAsync(postId!.Value, order, token),
                (cont, token) => client.Posts.GetCommentsPageAsync(cont, token),
                continuation,
                CliJsonContext.Default.PageEnvelopeCommentThread,
                CliJsonContext.Default.CommentThread,
                TableFormatter.RenderCommentThreads,
                cont => cont.Export(),
                ct);
            return 0;
        });
        post.Subcommands.Add(comments);

        var comment = new Command("comment", "Create a top-level comment on a post.");
        var commentPostArg = new Argument<string>("post") { Description = "Post ID or URL." };
        var commentTextArg = new Argument<string>("text") { Description = "Comment text." };
        comment.Arguments.Add(commentPostArg);
        comment.Arguments.Add(commentTextArg);
        SetNetworkAction(comment, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(commentPostArg)!);
            var text = parse.GetValue(commentTextArg);
            if (string.IsNullOrWhiteSpace(text))
                throw new ArgumentException("Comment text cannot be empty.");
            RequireCookies(globals, "Commenting on a post");
            using var client = CreateClient(globals);
            var created = await client.Posts.CreateCommentAsync(postId, text, ct);
            OutputFormatter.ExecuteSingle(globals, created, CliJsonContext.Default.Comment,
                (item, writer) => TableFormatter.RenderComments([item], null, writer));
            return 0;
        });
        post.Subcommands.Add(comment);

        AddReaction(post, defs, "like", "Like a post.", (client, id, ct) => client.Posts.LikeAsync(id, ct), id => $"Liked post {id}.");
        AddReaction(post, defs, "unlike", "Remove your like from a post.", (client, id, ct) => client.Posts.UnlikeAsync(id, ct), id => $"Removed your like from post {id}.");
        AddReaction(post, defs, "dislike", "Dislike a post.", (client, id, ct) => client.Posts.DislikeAsync(id, ct), id => $"Disliked post {id}.");
        AddReaction(post, defs, "undislike", "Remove your dislike from a post.", (client, id, ct) => client.Posts.UndislikeAsync(id, ct), id => $"Removed your dislike from post {id}.");

        var vote = new Command("vote", "Vote on a poll attached to a post.");
        var votePostArg = new Argument<string>("post") { Description = "Post ID or URL." };
        var voteChoiceArg = new Argument<int>("choice") { Description = "1-based choice number (as shown by 'post info')." };
        vote.Arguments.Add(votePostArg);
        vote.Arguments.Add(voteChoiceArg);
        SetNetworkAction(vote, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(votePostArg)!);
            var choice = parse.GetValue(voteChoiceArg);
            if (choice < 1)
                throw new ArgumentException("Choice number must be at least 1.");
            RequireCookies(globals, "Voting on a poll");
            using var client = CreateClient(globals);
            await client.Posts.VoteAsync(postId, choice - 1, ct);
            var result = new PostActionResult("vote", postId, choice);
            OutputFormatter.ExecuteSingle(globals, result, CliJsonContext.Default.PostActionResult,
                (_, writer) => writer.WriteLine($"Voted for choice #{choice} on post {postId}."));
            return 0;
        });
        post.Subcommands.Add(vote);

        var unvote = new Command("unvote", "Retract your vote from a poll attached to a post.");
        var unvotePostArg = new Argument<string>("post") { Description = "Post ID or URL." };
        unvote.Arguments.Add(unvotePostArg);
        SetNetworkAction(unvote, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(unvotePostArg)!);
            RequireCookies(globals, "Retracting a poll vote");
            using var client = CreateClient(globals);
            await client.Posts.UnvoteAsync(postId, ct);
            var result = new PostActionResult("unvote", postId);
            OutputFormatter.ExecuteSingle(globals, result, CliJsonContext.Default.PostActionResult,
                (_, writer) => writer.WriteLine($"Removed your poll vote on post {postId}."));
            return 0;
        });
        post.Subcommands.Add(unvote);

        var answer = new Command("answer", "Submit an answer to a quiz attached to a post.");
        var answerPostArg = new Argument<string>("post") { Description = "Post ID or URL." };
        var answerChoiceArg = new Argument<int>("choice") { Description = "1-based choice number (as shown by 'post info')." };
        answer.Arguments.Add(answerPostArg);
        answer.Arguments.Add(answerChoiceArg);
        SetNetworkAction(answer, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(answerPostArg)!);
            var choice = parse.GetValue(answerChoiceArg);
            if (choice < 1)
                throw new ArgumentException("Choice number must be at least 1.");
            RequireCookies(globals, "Answering a quiz");
            using var client = CreateClient(globals);
            await client.Posts.AnswerQuizAsync(postId, choice - 1, ct);
            var result = new PostActionResult("answer", postId, choice);
            OutputFormatter.ExecuteSingle(globals, result, CliJsonContext.Default.PostActionResult,
                (_, writer) => writer.WriteLine($"Answered choice #{choice} on post {postId}."));
            return 0;
        });
        post.Subcommands.Add(answer);

        return post;
    }

    private static void AddReaction(
        Command parent,
        OptionDefinitions defs,
        string name,
        string description,
        Func<YouTubeClient, PostId, CancellationToken, Task> execute,
        Func<PostId, string> message)
    {
        var command = new Command(name, description);
        var arg = new Argument<string>("post") { Description = "Post ID or URL." };
        command.Arguments.Add(arg);
        SetNetworkAction(command, defs, async (parse, globals, ct) =>
        {
            var postId = PostId.Parse(parse.GetValue(arg)!);
            RequireCookies(globals, $"Post '{name}'");
            using var client = CreateClient(globals);
            await execute(client, postId, ct);
            var result = new PostActionResult(name, postId);
            OutputFormatter.ExecuteSingle(globals, result, CliJsonContext.Default.PostActionResult,
                (_, writer) => writer.WriteLine(message(postId)));
            return 0;
        });
        parent.Subcommands.Add(command);
    }

    private static void RequireCookies(GlobalOptions options, string operation)
    {
        if (string.IsNullOrWhiteSpace(options.CookiesPath))
            throw new AuthenticationRequiredException($"{operation} requires authenticated cookies.");
    }
}
