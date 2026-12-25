using System.CommandLine;
using System.CommandLine.Parsing;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Commands;

using static CommandRuntime;

internal static class ChannelCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var channel = new Command("channel", "Channel metadata, videos, live streams, playlists, posts, and featured channels.");
        var info = new Command("info", "Retrieve full channel metadata.");
        var infoArg = new Argument<string>("channel") { Description = "Channel ID, handle, or URL." };
        info.Arguments.Add(infoArg);
        SetNetworkAction(info, defs, (parse, globals, ct) => RunInfo(parse, globals, infoArg, ct));
        channel.Subcommands.Add(info);

        var videos = new Command("videos", "Retrieve videos uploaded by a channel.");
        var videosArg = new Argument<string?>("channel") { Arity = ArgumentArity.ZeroOrOne, Description = "Channel ID, handle, or URL." };
        var sort = new Option<string>("--sort") { DefaultValueFactory = _ => "newest", Description = "Sort order: newest, popular, oldest." };
        videos.Arguments.Add(videosArg);
        videos.Options.Add(sort);
        PaginationOptions.AddTo(videos);
        SetNetworkAction(videos, defs, (parse, globals, ct) => RunVideos(parse, globals, videosArg, sort, ct));
        channel.Subcommands.Add(videos);

        var live = new Command("live", "Retrieve live streams from a channel's Live tab (or active live streams).");
        var liveArg = new Argument<string?>("channel") { Arity = ArgumentArity.ZeroOrOne, Description = "Channel ID, handle, or URL." };
        var liveSort = new Option<string>("--sort") { DefaultValueFactory = _ => "newest", Description = "Sort order: newest, popular, oldest." };
        var activeOnly = new Option<bool>("--active") { Description = "Show only currently active live streams." };
        live.Arguments.Add(liveArg);
        live.Options.Add(liveSort);
        live.Options.Add(activeOnly);
        PaginationOptions.AddTo(live);
        SetNetworkAction(live, defs, (parse, globals, ct) => RunLiveStreams(parse, globals, liveArg, liveSort, activeOnly, ct));
        channel.Subcommands.Add(live);

        var playlists = new Command("playlists", "Retrieve public playlists created by a channel.");
        var playlistsArg = new Argument<string?>("channel") { Arity = ArgumentArity.ZeroOrOne, Description = "Channel ID, handle, or URL." };
        playlists.Arguments.Add(playlistsArg);
        PaginationOptions.AddTo(playlists);
        SetNetworkAction(playlists, defs, (parse, globals, ct) => RunPlaylists(parse, globals, playlistsArg, ct));
        channel.Subcommands.Add(playlists);

        var posts = new Command("posts", "Retrieve posts published by a channel.");
        var postsArg = new Argument<string?>("channel") { Arity = ArgumentArity.ZeroOrOne, Description = "Channel ID, handle, or URL." };
        posts.Arguments.Add(postsArg);
        PaginationOptions.AddTo(posts);
        SetNetworkAction(posts, defs, (parse, globals, ct) => RunPosts(parse, globals, postsArg, ct));
        channel.Subcommands.Add(posts);

        var featured = new Command("featured-channels", "List the channels featured on a channel's Home tab.");
        var featuredArg = new Argument<string?>("channel") { Arity = ArgumentArity.ZeroOrOne, Description = "Channel ID, handle, or URL." };
        featured.Arguments.Add(featuredArg);
        PaginationOptions.AddTo(featured);
        SetNetworkAction(featured, defs, (parse, globals, ct) => RunFeaturedChannels(parse, globals, featuredArg, ct));
        channel.Subcommands.Add(featured);

        AddMutation(channel, defs, "subscribe", true);
        AddMutation(channel, defs, "unsubscribe", false);
        return channel;
    }

    private static async Task<int> RunInfo(ParseResult result, GlobalOptions globals, Argument<string> arg, CancellationToken ct)
    {
        var raw = result.GetValue(arg);
        if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required.");
        var reference = ChannelReference.Parse(raw);
        using var client = CreateClient(globals);
        var channel = await client.Channels.GetAsync(reference, ct);
        OutputFormatter.ExecuteSingle(globals, channel, CliJsonContext.Default.Channel, TableFormatter.RenderChannel);
        return 0;
    }

    private static async Task<int> RunVideos(ParseResult result, GlobalOptions globals, Argument<string?> arg, Option<string> sortOpt, CancellationToken ct)
    {
        var pagination = PaginationOptions.Parse(result);
        var hasChannel = result.GetResult(arg) is { Implicit: false } && !string.IsNullOrWhiteSpace(result.GetValue(arg));
        var hasSort = result.GetResult(sortOpt) is { Implicit: false };
        ChannelVideosContinuation? continuation = null;
        ChannelReference? channelRef = null;
        var order = ChannelVideoSort.Newest;
        if (pagination.HasExplicitContinuation)
        {
            if (hasChannel) throw new ArgumentException("Channel reference cannot be specified when resuming with a continuation token.");
            if (hasSort) throw new ArgumentException("--sort cannot be specified when resuming with a continuation token.");
            continuation = ChannelVideosContinuation.Import(pagination.Continuation!);
        }
        else
        {
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required when not resuming with a continuation token.");
            channelRef = ChannelReference.Parse(raw);
            var sort = (result.GetValue(sortOpt) ?? "newest").ToLowerInvariant();
            order = sort switch { "newest" => ChannelVideoSort.Newest, "popular" => ChannelVideoSort.Popular, "oldest" => ChannelVideoSort.Oldest,
                _ => throw new ArgumentException($"Invalid sort '{sort}'. Valid values: newest, popular, oldest.") };
        }
        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Channels.GetVideosPageAsync(channelRef!.Value, order, token),
            (cont, token) => client.Channels.GetVideosPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopeVideoSummary, CliJsonContext.Default.VideoSummary,
            TableFormatter.RenderVideos, cont => cont.Export(), ct);
        return 0;
    }

    private static async Task<int> RunLiveStreams(
        ParseResult result,
        GlobalOptions globals,
        Argument<string?> arg,
        Option<string> sortOpt,
        Option<bool> activeOnlyOpt,
        CancellationToken ct)
    {
        var activeOnly = result.GetValue(activeOnlyOpt);
        var pagination = PaginationOptions.Parse(result);
        var hasChannel = result.GetResult(arg) is { Implicit: false } && !string.IsNullOrWhiteSpace(result.GetValue(arg));
        var hasSort = result.GetResult(sortOpt) is { Implicit: false };

        if (activeOnly)
        {
            if (pagination.HasExplicitContinuation)
                throw new ArgumentException("--active cannot be combined with --continuation.");
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw))
                throw new ArgumentException("Channel reference is required.");
            var channelRef = ChannelReference.Parse(raw);
            using var activeClient = CreateClient(globals);
            var active = await activeClient.Channels.GetActiveLiveStreamsAsync(channelRef, ct);
            OutputFormatter.ExecuteList(globals, active, CliJsonContext.Default.IReadOnlyListVideoSummary,
                CliJsonContext.Default.VideoSummary, (items, writer) => TableFormatter.RenderVideos(items, null, writer));
            return 0;
        }

        ChannelLiveStreamsContinuation? continuation = null;
        ChannelReference? targetRef = null;
        var order = ChannelVideoSort.Newest;
        if (pagination.HasExplicitContinuation)
        {
            if (hasChannel) throw new ArgumentException("Channel reference cannot be specified when resuming with a continuation token.");
            if (hasSort) throw new ArgumentException("--sort cannot be specified when resuming with a continuation token.");
            continuation = ChannelLiveStreamsContinuation.Import(pagination.Continuation!);
        }
        else
        {
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required when not resuming with a continuation token.");
            targetRef = ChannelReference.Parse(raw);
            var sort = (result.GetValue(sortOpt) ?? "newest").ToLowerInvariant();
            order = sort switch
            {
                "newest" => ChannelVideoSort.Newest,
                "popular" => ChannelVideoSort.Popular,
                "oldest" => ChannelVideoSort.Oldest,
                _ => throw new ArgumentException($"Invalid sort '{sort}'. Valid values: newest, popular, oldest.")
            };
        }

        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Channels.GetLiveStreamsPageAsync(targetRef!.Value, order, token),
            (cont, token) => client.Channels.GetLiveStreamsPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopeVideoSummary, CliJsonContext.Default.VideoSummary,
            TableFormatter.RenderVideos, cont => cont.Export(), ct);
        return 0;
    }

    private static async Task<int> RunPlaylists(ParseResult result, GlobalOptions globals, Argument<string?> arg, CancellationToken ct)
    {
        var pagination = PaginationOptions.Parse(result);
        var hasChannel = result.GetResult(arg) is { Implicit: false } && !string.IsNullOrWhiteSpace(result.GetValue(arg));
        ChannelPlaylistsContinuation? continuation = null;
        ChannelReference? channelRef = null;
        if (pagination.HasExplicitContinuation)
        {
            if (hasChannel) throw new ArgumentException("Channel reference cannot be specified when resuming with a continuation token.");
            continuation = ChannelPlaylistsContinuation.Import(pagination.Continuation!);
        }
        else
        {
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required when not resuming with a continuation token.");
            channelRef = ChannelReference.Parse(raw);
        }
        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Channels.GetPlaylistsPageAsync(channelRef!.Value, token),
            (cont, token) => client.Channels.GetPlaylistsPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopePlaylistSummary, CliJsonContext.Default.PlaylistSummary,
            TableFormatter.RenderPlaylists, cont => cont.Export(), ct);
        return 0;
    }

    private static async Task<int> RunPosts(ParseResult result, GlobalOptions globals, Argument<string?> arg, CancellationToken ct)
    {
        var pagination = PaginationOptions.Parse(result);
        var hasChannel = result.GetResult(arg) is { Implicit: false } && !string.IsNullOrWhiteSpace(result.GetValue(arg));
        ChannelPostsContinuation? continuation = null;
        ChannelReference? channelRef = null;
        if (pagination.HasExplicitContinuation)
        {
            if (hasChannel) throw new ArgumentException("Channel reference cannot be specified when resuming with a continuation token.");
            continuation = ChannelPostsContinuation.Import(pagination.Continuation!);
        }
        else
        {
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required when not resuming with a continuation token.");
            channelRef = ChannelReference.Parse(raw);
        }
        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Channels.GetPostsPageAsync(channelRef!.Value, token),
            (cont, token) => client.Channels.GetPostsPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopePost, CliJsonContext.Default.Post,
            TableFormatter.RenderPosts, cont => cont.Export(), ct);
        return 0;
    }

    private static async Task<int> RunFeaturedChannels(ParseResult result, GlobalOptions globals, Argument<string?> arg, CancellationToken ct)
    {
        var pagination = PaginationOptions.Parse(result);
        var raw = result.GetValue(arg);
        FeaturedChannelsContinuation? continuation = null;
        ChannelReference? channelRef = null;
        if (pagination.HasExplicitContinuation)
        {
            if (result.GetResult(arg) is { Implicit: false })
                throw new ArgumentException("Channel reference cannot be specified when resuming with a continuation token.");
            continuation = FeaturedChannelsContinuation.Import(pagination.Continuation!);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(raw))
                throw new ArgumentException("Channel reference is required when not resuming with a continuation token.");
            channelRef = ChannelReference.Parse(raw);
        }

        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Channels.GetFeaturedChannelsPageAsync(channelRef!.Value, token),
            (cont, token) => client.Channels.GetFeaturedChannelsPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopeChannelSummary, CliJsonContext.Default.ChannelSummary,
            TableFormatter.RenderChannels, cont => cont.Export(), ct);
        return 0;
    }

    private static void AddMutation(Command parent, OptionDefinitions defs, string name, bool subscribe)
    {
        var command = new Command(name, subscribe ? "Subscribe to a channel." : "Unsubscribe from a channel.");
        var arg = new Argument<string>("channel") { Description = "Channel ID, handle, or URL." };
        command.Arguments.Add(arg);
        SetNetworkAction(command, defs, async (result, globals, ct) =>
        {
            var raw = result.GetValue(arg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Channel reference is required.");
            var reference = ChannelReference.Parse(raw);
            using var client = CreateClient(globals);
            var channel = await client.Channels.GetAsync(reference, ct);
            if (subscribe) await client.Channels.SubscribeAsync(ChannelReference.FromId(channel.Id), ct);
            else await client.Channels.UnsubscribeAsync(ChannelReference.FromId(channel.Id), ct);
            var action = new AccountActionResult(true, channel.Id);
            OutputFormatter.ExecuteSingle(globals, action, CliJsonContext.Default.AccountActionResult,
                (value, writer) => writer.WriteLine($"✓ {(subscribe ? "Subscribed to" : "Unsubscribed from")} {value.ChannelId.Value}."));
            return 0;
        });
        parent.Subcommands.Add(command);
    }
}
