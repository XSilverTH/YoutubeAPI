using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildChannelCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var channelCmd = new Command("channel", "Channel metadata, videos, and playlist operations.");

        // channel info <channel>
        var infoCmd = new Command("info", "Retrieve full channel metadata.");
        var channelArg = new Argument<string>("channel") { Description = "Channel ID, handle (@username), or URL." };
        infoCmd.Arguments.Add(channelArg);
        infoCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var channelRaw = parseResult.GetValue(channelArg);
                if (string.IsNullOrWhiteSpace(channelRaw))
                    throw new ArgumentException("Channel reference is required.");

                var channelRef = ChannelReference.Parse(channelRaw);
                using var client = CreateClient(options);
                var channel = await client.Channels.GetAsync(channelRef, linked.Token);

                OutputFormatter.ExecuteSingle(
                    options,
                    channel,
                    CliJsonContext.Default.Channel,
                    TableFormatter.RenderChannel);

                return 0;
            });
        });
        channelCmd.Subcommands.Add(infoCmd);

        // channel videos [<channel>] --sort newest|popular|oldest
        var videosCmd = new Command("videos", "Retrieve videos uploaded by a channel.");
        var videosChannelArg = new Argument<string?>("channel")
            { Arity = ArgumentArity.ZeroOrOne, Description = "Channel reference." };
        var sortOpt = new Option<string>("--sort")
            { DefaultValueFactory = _ => "newest", Description = "Sort order: newest, popular, oldest." };
        videosCmd.Arguments.Add(videosChannelArg);
        videosCmd.Options.Add(sortOpt);
        videosCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var channelResult = parseResult.GetResult(videosChannelArg);
                var hasExplicitChannel = channelResult is not null && !channelResult.Implicit &&
                                         !string.IsNullOrWhiteSpace(parseResult.GetValue(videosChannelArg));

                var sortResult = parseResult.GetResult(sortOpt);
                var hasExplicitSort = sortResult is not null && !sortResult.Implicit;

                ChannelVideosContinuation? initialContinuation = null;
                ChannelReference? channelRef = null;
                var sortOrder = ChannelVideoSort.Newest;

                if (options.HasExplicitContinuation)
                {
                    if (hasExplicitChannel)
                        throw new ArgumentException(
                            "Channel reference cannot be specified when resuming with a continuation token.");
                    if (hasExplicitSort)
                        throw new ArgumentException(
                            "--sort cannot be specified when resuming with a continuation token.");

                    initialContinuation = ChannelVideosContinuation.Import(options.Continuation!);
                }
                else
                {
                    var channelRaw = parseResult.GetValue(videosChannelArg);
                    if (string.IsNullOrWhiteSpace(channelRaw))
                        throw new ArgumentException(
                            "Channel reference is required when not resuming with a continuation token.");

                    channelRef = ChannelReference.Parse(channelRaw);

                    var sortStr = parseResult.GetValue(sortOpt) ?? "newest";
                    if (!Enum.TryParse(sortStr, true, out sortOrder))
                        throw new ArgumentException(
                            $"Invalid sort '{sortStr}'. Valid values: newest, popular, oldest.");
                }

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Channels.GetVideosPageAsync(channelRef!.Value, sortOrder, token),
                    (cont, token) => client.Channels.GetVideosPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeVideoSummary,
                    CliJsonContext.Default.VideoSummary,
                    TableFormatter.RenderVideos,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        channelCmd.Subcommands.Add(videosCmd);

        // channel playlists [<channel>]
        var playlistsCmd = new Command("playlists", "Retrieve public playlists created by a channel.");
        var playlistsChannelArg = new Argument<string?>("channel")
            { Arity = ArgumentArity.ZeroOrOne, Description = "Channel reference." };
        playlistsCmd.Arguments.Add(playlistsChannelArg);
        playlistsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var channelResult = parseResult.GetResult(playlistsChannelArg);
                var hasExplicitChannel = channelResult is not null && !channelResult.Implicit &&
                                         !string.IsNullOrWhiteSpace(parseResult.GetValue(playlistsChannelArg));

                ChannelPlaylistsContinuation? initialContinuation = null;
                ChannelReference? channelRef = null;

                if (options.HasExplicitContinuation)
                {
                    if (hasExplicitChannel)
                        throw new ArgumentException(
                            "Channel reference cannot be specified when resuming with a continuation token.");

                    initialContinuation = ChannelPlaylistsContinuation.Import(options.Continuation!);
                }
                else
                {
                    var channelRaw = parseResult.GetValue(playlistsChannelArg);
                    if (string.IsNullOrWhiteSpace(channelRaw))
                        throw new ArgumentException(
                            "Channel reference is required when not resuming with a continuation token.");

                    channelRef = ChannelReference.Parse(channelRaw);
                }

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Channels.GetPlaylistsPageAsync(channelRef!.Value, token),
                    (cont, token) => client.Channels.GetPlaylistsPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopePlaylistSummary,
                    CliJsonContext.Default.PlaylistSummary,
                    TableFormatter.RenderPlaylists,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        channelCmd.Subcommands.Add(playlistsCmd);

        return channelCmd;
    }

    // =========================================================================
    // 5. playlist
    // =========================================================================
}
