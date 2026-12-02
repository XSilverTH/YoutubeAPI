using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildCommentsCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var commentsCmd = new Command("comments", "Comment threads and replies querying operations.");

        // comments threads [<video>] --sort top|newest
        var threadsCmd = new Command("threads", "Retrieve top-level comment threads for a video.");
        var videoArg = new Argument<string?>("video")
            { Arity = ArgumentArity.ZeroOrOne, Description = "Video ID or URL." };
        var sortOpt = new Option<string>("--sort")
            { DefaultValueFactory = _ => "top", Description = "Sort order: top, newest." };
        threadsCmd.Arguments.Add(videoArg);
        threadsCmd.Options.Add(sortOpt);
        threadsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var videoResult = parseResult.GetResult(videoArg);
                var hasExplicitVideo = videoResult is not null && !videoResult.Implicit &&
                                       !string.IsNullOrWhiteSpace(parseResult.GetValue(videoArg));

                var sortResult = parseResult.GetResult(sortOpt);
                var hasExplicitSort = sortResult is not null && !sortResult.Implicit;

                CommentThreadsContinuation? initialContinuation = null;
                VideoId? videoId = null;
                var sortOrder = CommentSort.Top;

                if (options.HasExplicitContinuation)
                {
                    if (hasExplicitVideo)
                        throw new ArgumentException(
                            "Video ID cannot be specified when resuming with a continuation token.");
                    if (hasExplicitSort)
                        throw new ArgumentException(
                            "--sort cannot be specified when resuming with a continuation token.");

                    initialContinuation = CommentThreadsContinuation.Import(options.Continuation!);
                }
                else
                {
                    var videoRaw = parseResult.GetValue(videoArg);
                    if (string.IsNullOrWhiteSpace(videoRaw))
                        throw new ArgumentException(
                            "Video ID is required when not resuming with a continuation token.");

                    videoId = VideoId.Parse(videoRaw);

                    var sortStr = parseResult.GetValue(sortOpt) ?? "top";
                    if (!Enum.TryParse(sortStr, true, out sortOrder))
                        throw new ArgumentException($"Invalid sort '{sortStr}'. Valid values: top, newest.");
                }

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Videos.Comments.GetThreadsPageAsync(videoId!.Value, sortOrder, token),
                    (cont, token) => client.Videos.Comments.GetThreadsPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeCommentThread,
                    CliJsonContext.Default.CommentThread,
                    TableFormatter.RenderCommentThreads,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        commentsCmd.Subcommands.Add(threadsCmd);

        // comments replies --continuation <opaque-replies-continuation>
        var repliesCmd = new Command("replies", "Retrieve nested reply comments using a continuation token.");
        repliesCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                if (!options.HasExplicitContinuation)
                    throw new ArgumentException("--continuation is required for comments replies.");

                var initialContinuation = CommentRepliesContinuation.Import(options.Continuation!);

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    _ => client.Videos.Comments.GetRepliesPageAsync(initialContinuation, linked.Token),
                    (cont, token) => client.Videos.Comments.GetRepliesPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeComment,
                    CliJsonContext.Default.Comment,
                    TableFormatter.RenderComments,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        commentsCmd.Subcommands.Add(repliesCmd);

        return commentsCmd;
    }
}
