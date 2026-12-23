using Spectre.Console;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Downloads;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Cli.Commands;

internal static class AutoMode
{
    private enum AmbiguousAction
    {
        Video,
        Playlist,
        Exit
    }

    private enum VideoAction
    {
        Download,
        ViewStreams,
        ViewTranscript,
        ViewComments,
        InspectChannel,
        Leave
    }

    private enum PlaylistAction
    {
        Download,
        BrowseItems,
        BrowseView,
        Save,
        Unsave,
        Leave
    }

    private enum ChannelAction
    {
        BrowseVideos,
        BrowsePlaylists,
        BrowsePosts,
        Subscribe,
        Unsubscribe,
        Leave
    }

    private enum PostAction
    {
        ViewComments,
        InspectChannel,
        Leave
    }

    internal static async Task<int> RunAsync(string target, GlobalOptions global, CancellationToken token)
    {
        var classified = TargetClassifier.Classify(target);
        var config = CliConfig.Load();
        var console = Ansi.CreateErrorConsole(global.NoColor);
        using var client = CommandRuntime.CreateClient(global);
        return await RunClassifiedAsync(classified, global, config, client, console, Console.Out, token);
    }

    internal static async Task<int> RunClassifiedAsync(
        AutoTarget classified,
        GlobalOptions global,
        CliConfig config,
        YouTubeClient client,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        switch (classified)
        {
            case AutoTarget.File file:
                return await RunBatchFileFlowAsync(client, file.Path, global, config, console, token);

            case AutoTarget.VideoAndPlaylist pair:
                console.MarkupLine($"[grey]Detected video[/] [bold]{Escape(pair.VideoId.Value)}[/] [grey]inside playlist[/] [bold]{Escape(pair.PlaylistId.Value)}[/]");
                var prompt = new SelectionPrompt<DownloadPrompt.Choice<AmbiguousAction>>()
                    .Title("This link contains both a video and a playlist. What would you like to open?")
                    .UseConverter(FormatChoice);
                prompt.AddChoice(new(AmbiguousAction.Video, "Just this video"));
                prompt.AddChoice(new(AmbiguousAction.Playlist, "The whole playlist"));
                prompt.AddChoice(new(AmbiguousAction.Exit, "Exit"));
                var choice = (await console.PromptAsync(prompt, token)).Value;
                return choice switch
                {
                    AmbiguousAction.Video => await RunVideoFlowAsync(client, pair.VideoId, global, config, console, output, canGoBack: false, token),
                    AmbiguousAction.Playlist => await RunPlaylistFlowAsync(client, pair.PlaylistId, global, config, console, output, canGoBack: false, token),
                    _ => 0
                };

            case AutoTarget.Video video:
                return await RunVideoFlowAsync(client, video.Id, global, config, console, output, canGoBack: false, token);

            case AutoTarget.Playlist playlist:
                return await RunPlaylistFlowAsync(client, playlist.Id, global, config, console, output, canGoBack: false, token);

            case AutoTarget.Channel channel:
                return await RunChannelFlowAsync(client, channel.Reference, global, config, console, output, canGoBack: false, token);

            case AutoTarget.Post post:
                return await RunPostFlowAsync(client, post.Id, global, config, console, output, canGoBack: false, token);

            default:
                throw new InvalidOperationException("Unsupported target classification.");
        }
    }

    private static async Task<int> RunBatchFileFlowAsync(
        YouTubeClient client,
        string path,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        CancellationToken token)
    {
        var lines = await TargetClassifier.ReadUrlsFileAsync(path, token);
        var hasAmbiguous = DownloadTargets.HasAmbiguousTargets(lines);

        bool? preferPlaylist = null;
        if (hasAmbiguous)
        {
            var prompt = new SelectionPrompt<DownloadPrompt.Choice<bool>>()
                .Title("This file contains video+playlist links. How should they be treated?")
                .UseConverter(FormatChoice);
            prompt.AddChoice(new(false, "Download single videos only"));
            prompt.AddChoice(new(true, "Download full playlists"));
            preferPlaylist = (await console.PromptAsync(prompt, token)).Value;
        }

        var sources = await DownloadTargets.ResolveAsync(lines, preferPlaylist, null, token);
        console.MarkupLine($"[grey]Loaded[/] [bold]{sources.Length}[/] [grey]target(s) from[/] {Escape(path)}");

        var downloadOptions = await DownloadPrompt.PromptOptionsAsync(console, config, token);
        return await DownloadRunner.ExecuteAsync(
            client,
            sources,
            downloadOptions,
            new DownloadBatchOptions { Concurrency = 2 },
            global,
            interactive: true,
            token);
    }

    private static async Task<int> RunVideoFlowAsync(
        YouTubeClient client,
        VideoId videoId,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        bool canGoBack,
        CancellationToken token)
    {
        var video = await RunWithStatusAsync(console, global, "Fetching video details…",
            ct => client.Videos.GetAsync(videoId, ct), token);

        output.WriteLine();
        TableFormatter.RenderVideoSummary(video, output);
        output.WriteLine();

        var exitCode = 0;
        while (true)
        {
            var prompt = new SelectionPrompt<DownloadPrompt.Choice<VideoAction>>()
                .Title($"Video: {Escape(video.Title)}")
                .UseConverter(FormatChoice);
            prompt.AddChoice(new(VideoAction.Download, "Download"));
            prompt.AddChoice(new(VideoAction.ViewStreams, "View streams"));
            prompt.AddChoice(new(VideoAction.ViewTranscript, "View transcript"));
            prompt.AddChoice(new(VideoAction.ViewComments, "View comments"));
            prompt.AddChoice(new(VideoAction.InspectChannel, $"Inspect channel ({video.Channel.Title})"));
            prompt.AddChoice(new(VideoAction.Leave, canGoBack ? "Back" : "Exit"));

            var selected = (await console.PromptAsync(prompt, token)).Value;
            switch (selected)
            {
                case VideoAction.Download:
                    var downloadOptions = await DownloadPrompt.PromptOptionsAsync(console, config, token);
                    exitCode = await DownloadRunner.ExecuteAsync(
                        client,
                        [new DownloadSource(video.Id)],
                        downloadOptions,
                        new DownloadBatchOptions { Concurrency = 2 },
                        global,
                        interactive: true,
                        token);
                    output.WriteLine();
                    break;

                case VideoAction.ViewStreams:
                    var manifest = await RunWithStatusAsync(console, global, "Fetching streams…",
                        ct => client.Videos.GetStreamManifestAsync(video.Id, ct), token);
                    output.WriteLine();
                    TableFormatter.RenderStreamManifest(manifest, output);
                    output.WriteLine();
                    break;

                case VideoAction.ViewTranscript:
                    await ShowTranscriptAsync(client, video.Id, global, console, output, token);
                    break;

                case VideoAction.ViewComments:
                    await ShowCommentsAsync(client, video.Id, global, console, output, token);
                    break;

                case VideoAction.InspectChannel:
                    var channelExit = await RunChannelFlowAsync(
                        client,
                        ChannelReference.FromId(video.Channel.Id),
                        global,
                        config,
                        console,
                        output,
                        canGoBack: true,
                        token);
                    if (channelExit != 0)
                        exitCode = channelExit;
                    break;

                case VideoAction.Leave:
                    return exitCode;
            }
        }
    }

    private static async Task<int> RunPlaylistFlowAsync(
        YouTubeClient client,
        PlaylistId playlistId,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        bool canGoBack,
        CancellationToken token)
    {
        var playlist = await RunWithStatusAsync(console, global, "Fetching playlist details…",
            ct => client.Playlists.GetAsync(playlistId, ct), token);

        output.WriteLine();
        TableFormatter.RenderPlaylistSummary(playlist, output);
        output.WriteLine();

        var exitCode = 0;
        while (true)
        {
            var prompt = new SelectionPrompt<DownloadPrompt.Choice<PlaylistAction>>()
                .Title($"Playlist: {Escape(playlist.Title)}")
                .UseConverter(FormatChoice);
            prompt.AddChoice(new(PlaylistAction.Download, "Download playlist"));
            prompt.AddChoice(new(PlaylistAction.BrowseItems, "Browse items"));
            if (playlist.Views.Count > 1)
                prompt.AddChoice(new(PlaylistAction.BrowseView, "Browse by sort / filter view"));
            if (!playlist.IsEditable && !playlist.IsInfinite)
            {
                if (playlist.IsSaved == true)
                    prompt.AddChoice(new(PlaylistAction.Unsave, "Remove from saved playlists"));
                else
                    prompt.AddChoice(new(PlaylistAction.Save, "Save playlist to library"));
            }
            prompt.AddChoice(new(PlaylistAction.Leave, canGoBack ? "Back" : "Exit"));

            var selected = (await console.PromptAsync(prompt, token)).Value;
            switch (selected)
            {
                case PlaylistAction.Download:
                    var downloadOptions = await DownloadPrompt.PromptOptionsAsync(console, config, token);
                    exitCode = await DownloadRunner.ExecuteAsync(
                        client,
                        [new DownloadSource(playlist.Id)],
                        downloadOptions,
                        new DownloadBatchOptions { Concurrency = 2 },
                        global,
                        interactive: true,
                        token);
                    output.WriteLine();
                    break;

                case PlaylistAction.BrowseItems:
                    var itemExit = await BrowsePlaylistItemsAsync(client, playlist.Id, null, global, config, console, output, token);
                    if (itemExit != 0)
                        exitCode = itemExit;
                    break;

                case PlaylistAction.BrowseView:
                    var viewPrompt = new SelectionPrompt<DownloadPrompt.Choice<PlaylistView?>>()
                        .Title("Select playlist view:")
                        .UseConverter(FormatChoice);
                    foreach (var v in playlist.Views)
                        viewPrompt.AddChoice(new(v, v.IsSelected ? $"{v.Title} (current)" : v.Title));
                    viewPrompt.AddChoice(new(null, "Back"));
                    var chosenView = (await console.PromptAsync(viewPrompt, token)).Value;
                    if (chosenView is not null)
                    {
                        var viewExit = await BrowsePlaylistItemsAsync(client, playlist.Id, chosenView, global, config, console, output, token);
                        if (viewExit != 0)
                            exitCode = viewExit;
                    }
                    break;

                case PlaylistAction.Save:
                    await TryMutateAsync(console, global, output, "Saving playlist…",
                        ct => client.Playlists.SaveAsync(playlist.Id, ct),
                        $"Saved {playlist.Title} to your library.", token);
                    break;

                case PlaylistAction.Unsave:
                    await TryMutateAsync(console, global, output, "Removing saved playlist…",
                        ct => client.Playlists.UnsaveAsync(playlist.Id, ct),
                        $"Removed {playlist.Title} from your library.", token);
                    break;

                case PlaylistAction.Leave:
                    return exitCode;
            }
        }
    }

    private static async Task<int> RunChannelFlowAsync(
        YouTubeClient client,
        ChannelReference channelRef,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        bool canGoBack,
        CancellationToken token)
    {
        var channel = await RunWithStatusAsync(console, global, "Fetching channel details…",
            ct => client.Channels.GetAsync(channelRef, ct), token);

        output.WriteLine();
        TableFormatter.RenderChannelSummary(channel, output);
        output.WriteLine();

        var exitCode = 0;
        while (true)
        {
            var prompt = new SelectionPrompt<DownloadPrompt.Choice<ChannelAction>>()
                .Title($"Channel: {Escape(channel.Title)}")
                .UseConverter(FormatChoice);
            prompt.AddChoice(new(ChannelAction.BrowseVideos, "Browse recent videos"));
            prompt.AddChoice(new(ChannelAction.BrowsePlaylists, "Browse playlists"));
            prompt.AddChoice(new(ChannelAction.BrowsePosts, "Browse posts"));
            prompt.AddChoice(new(ChannelAction.Subscribe, "Subscribe"));
            prompt.AddChoice(new(ChannelAction.Unsubscribe, "Unsubscribe"));
            prompt.AddChoice(new(ChannelAction.Leave, canGoBack ? "Back" : "Exit"));

            var selected = (await console.PromptAsync(prompt, token)).Value;
            switch (selected)
            {
                case ChannelAction.BrowseVideos:
                    var videoExit = await BrowseChannelVideosAsync(client, ChannelReference.FromId(channel.Id), global, config, console, output, token);
                    if (videoExit != 0)
                        exitCode = videoExit;
                    break;

                case ChannelAction.BrowsePlaylists:
                    var playlistExit = await BrowseChannelPlaylistsAsync(client, ChannelReference.FromId(channel.Id), global, config, console, output, token);
                    if (playlistExit != 0)
                        exitCode = playlistExit;
                    break;

                case ChannelAction.BrowsePosts:
                    var postExit = await BrowseChannelPostsAsync(client, ChannelReference.FromId(channel.Id), global, config, console, output, token);
                    if (postExit != 0)
                        exitCode = postExit;
                    break;

                case ChannelAction.Subscribe:
                    await TryMutateAsync(console, global, output, "Subscribing…",
                        ct => client.Channels.SubscribeAsync(ChannelReference.FromId(channel.Id), ct),
                        $"Subscribed to {channel.Title}.", token);
                    break;

                case ChannelAction.Unsubscribe:
                    await TryMutateAsync(console, global, output, "Unsubscribing…",
                        ct => client.Channels.UnsubscribeAsync(ChannelReference.FromId(channel.Id), ct),
                        $"Unsubscribed from {channel.Title}.", token);
                    break;

                case ChannelAction.Leave:
                    return exitCode;
            }
        }
    }

    private static async Task<int> RunPostFlowAsync(
        YouTubeClient client,
        PostId postId,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        bool canGoBack,
        CancellationToken token)
    {
        var post = await RunWithStatusAsync(console, global, "Fetching post details…",
            ct => client.Posts.GetAsync(postId, ct), token);

        output.WriteLine();
        TableFormatter.RenderPost(post, output);
        output.WriteLine();

        var exitCode = 0;
        while (true)
        {
            var prompt = new SelectionPrompt<DownloadPrompt.Choice<PostAction>>()
                .Title($"Post by {Escape(post.Author.Title)}")
                .UseConverter(FormatChoice);
            prompt.AddChoice(new(PostAction.ViewComments, "View comments"));
            prompt.AddChoice(new(PostAction.InspectChannel, $"Inspect channel ({post.Author.Title})"));
            prompt.AddChoice(new(PostAction.Leave, canGoBack ? "Back" : "Exit"));

            var selected = (await console.PromptAsync(prompt, token)).Value;
            switch (selected)
            {
                case PostAction.ViewComments:
                    await ShowPostCommentsAsync(client, post.Id, global, console, output, token);
                    break;

                case PostAction.InspectChannel:
                    var channelExit = await RunChannelFlowAsync(
                        client,
                        ChannelReference.FromId(post.Author.Id),
                        global,
                        config,
                        console,
                        output,
                        canGoBack: true,
                        token);
                    if (channelExit != 0)
                        exitCode = channelExit;
                    break;

                case PostAction.Leave:
                    return exitCode;
            }
        }
    }

    private static async Task ShowPostCommentsAsync(
        YouTubeClient client,
        PostId postId,
        GlobalOptions global,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        try
        {
            var page = await RunWithStatusAsync(console, global, "Fetching post comments…",
                ct => client.Posts.GetCommentsPageAsync(postId, CommentSort.Top, ct), token);
            output.WriteLine();
            if (page.Items.Count == 0)
                output.WriteLine("No comments found.");
            else
                TableFormatter.RenderCommentThreads(page.Items, null, output);
            output.WriteLine();
        }
        catch (YouTubeException ex)
        {
            Ansi.WriteError(ex.Message);
        }
    }

    private static async Task<int> BrowseChannelPostsAsync(
        YouTubeClient client,
        ChannelReference channelRef,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        var chosen = await BrowseSelectionAsync<Post, PostId>(
            console,
            global,
            output,
            "Fetching channel posts…",
            async ct => (await client.Channels.GetPostsPageAsync(channelRef, ct)).Items,
            "No posts found on this channel.",
            "Select a post to inspect:",
            post =>
            {
                var preview = string.IsNullOrWhiteSpace(post.Text) ? "(no text)" : post.Text;
                if (preview.Length > 70) preview = preview[..67] + "...";
                return (post.Id, $"{preview} ({post.PublishedText}) [{post.Id.Value}]");
            },
            token);

        return chosen is { } postId
            ? await RunPostFlowAsync(client, postId, global, config, console, output, canGoBack: true, token)
            : 0;
    }

    private static async Task ShowTranscriptAsync(
        YouTubeClient client,
        VideoId videoId,
        GlobalOptions global,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        try
        {
            var tracks = await RunWithStatusAsync(console, global, "Fetching transcript tracks…",
                ct => client.Videos.GetTranscriptTracksAsync(videoId, ct), token);

            if (tracks.Count == 0)
            {
                output.WriteLine("No transcript tracks available for this video.");
                output.WriteLine();
                return;
            }

            var selectedTrack = tracks[0];
            if (tracks.Count > 1)
            {
                var trackPrompt = new SelectionPrompt<DownloadPrompt.Choice<TranscriptTrack>>()
                    .Title("Select transcript track:")
                    .PageSize(15)
                    .UseConverter(FormatChoice);
                foreach (var track in tracks)
                {
                    var label = $"{track.DisplayName} [{track.LanguageCode}]{(track.IsAutoGenerated ? " (auto-generated)" : "")}";
                    trackPrompt.AddChoice(new(track, label));
                }
                selectedTrack = (await console.PromptAsync(trackPrompt, token)).Value;
            }

            var transcript = await RunWithStatusAsync(console, global, "Fetching transcript…",
                ct => client.Videos.GetTranscriptAsync(videoId, selectedTrack.Id, ct), token);
            output.WriteLine();
            TableFormatter.RenderTranscript(transcript, output);
            output.WriteLine();
        }
        catch (YouTubeException ex)
        {
            Ansi.WriteError(ex.Message);
        }
    }

    private static async Task ShowCommentsAsync(
        YouTubeClient client,
        VideoId videoId,
        GlobalOptions global,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        try
        {
            var page = await RunWithStatusAsync(console, global, "Fetching comments…",
                ct => client.Videos.Comments.GetThreadsPageAsync(videoId, CommentSort.Top, ct), token);
            output.WriteLine();
            if (page.Items.Count == 0)
                output.WriteLine("No comments found.");
            else
                TableFormatter.RenderCommentThreads(page.Items, null, output);
            output.WriteLine();
        }
        catch (YouTubeException ex)
        {
            Ansi.WriteError(ex.Message);
        }
    }

    private static async Task<int> BrowsePlaylistItemsAsync(
        YouTubeClient client,
        PlaylistId playlistId,
        PlaylistView? view,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        var chosen = await BrowseSelectionAsync<PlaylistItem, VideoId>(
            console,
            global,
            output,
            "Fetching playlist items…",
            async ct => (view is not null
                    ? await client.Playlists.GetItemsPageAsync(view, ct)
                    : await client.Playlists.GetItemsPageAsync(playlistId, ct)).Items
                .Where(static item => item.IsAvailable && item.Video is not null)
                .ToList(),
            "No available videos found in this playlist.",
            "Select a video to inspect or download:",
            item => (item.Video!.Id, $"{(item.Position is int pos ? $"#{pos} " : string.Empty)}{item.Video.Title} ({TableFormatter.FormatDuration(item.Video.Duration)}) [{item.Video.Id.Value}]"),
            token);

        return chosen is { } videoId
            ? await RunVideoFlowAsync(client, videoId, global, config, console, output, canGoBack: true, token)
            : 0;
    }

    private static async Task<int> BrowseChannelVideosAsync(
        YouTubeClient client,
        ChannelReference channelRef,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        var chosen = await BrowseSelectionAsync<VideoSummary, VideoId>(
            console,
            global,
            output,
            "Fetching channel videos…",
            async ct => (await client.Channels.GetVideosPageAsync(channelRef, ChannelVideoSort.Newest, ct)).Items,
            "No videos found on this channel.",
            "Select a video to inspect or download:",
            video => (video.Id, $"{video.Title} ({TableFormatter.FormatDuration(video.Duration)}) [{video.Id.Value}]"),
            token);

        return chosen is { } videoId
            ? await RunVideoFlowAsync(client, videoId, global, config, console, output, canGoBack: true, token)
            : 0;
    }

    private static async Task<int> BrowseChannelPlaylistsAsync(
        YouTubeClient client,
        ChannelReference channelRef,
        GlobalOptions global,
        CliConfig config,
        IAnsiConsole console,
        TextWriter output,
        CancellationToken token)
    {
        var chosen = await BrowseSelectionAsync<PlaylistSummary, PlaylistId>(
            console,
            global,
            output,
            "Fetching channel playlists…",
            async ct => (await client.Channels.GetPlaylistsPageAsync(channelRef, ct)).Items,
            "No playlists found on this channel.",
            "Select a playlist to inspect or download:",
            playlist => (playlist.Id, $"{playlist.Title} ({(playlist.ItemCount is int count ? $"{count} items" : "playlist")}) [{playlist.Id.Value}]"),
            token);

        return chosen is { } playlistId
            ? await RunPlaylistFlowAsync(client, playlistId, global, config, console, output, canGoBack: true, token)
            : 0;
    }

    private static async Task<TId?> BrowseSelectionAsync<TItem, TId>(
        IAnsiConsole console,
        GlobalOptions global,
        TextWriter output,
        string statusMessage,
        Func<CancellationToken, Task<IReadOnlyList<TItem>>> fetchItems,
        string emptyMessage,
        string promptTitle,
        Func<TItem, (TId Id, string Label)> formatItem,
        CancellationToken token)
        where TId : struct
    {
        var items = await RunWithStatusAsync(console, global, statusMessage, fetchItems, token);
        if (items.Count == 0)
        {
            output.WriteLine(emptyMessage);
            output.WriteLine();
            return null;
        }

        var prompt = new SelectionPrompt<DownloadPrompt.Choice<TId?>>()
            .Title(promptTitle)
            .PageSize(15)
            .UseConverter(FormatChoice);
        foreach (var item in items)
        {
            var (id, label) = formatItem(item);
            prompt.AddChoice(new(id, label));
        }
        prompt.AddChoice(new(null, "Back"));

        return (await console.PromptAsync(prompt, token)).Value;
    }

    private static async Task TryMutateAsync(
        IAnsiConsole console,
        GlobalOptions global,
        TextWriter output,
        string statusMessage,
        Func<CancellationToken, Task> action,
        string successMessage,
        CancellationToken token)
    {
        try
        {
            await RunWithStatusAsync(console, global, statusMessage, async ct =>
            {
                await action(ct);
                return 0;
            }, token);
            output.WriteLine(successMessage);
            output.WriteLine();
        }
        catch (YouTubeException ex)
        {
            Ansi.WriteError(ex.Message);
        }
    }

    private static async Task<T> RunWithStatusAsync<T>(
        IAnsiConsole console,
        GlobalOptions global,
        string message,
        Func<CancellationToken, Task<T>> action,
        CancellationToken token)
    {
        if (global.Quiet || !console.Profile.Capabilities.Ansi)
            return await action(token);

        return await console.Status().StartAsync(Escape(message), _ => action(token));
    }

    private static string FormatChoice<T>(DownloadPrompt.Choice<T> choice) =>
        Escape(choice.Label);

    private static string Escape(string value) =>
        Markup.Escape(Ansi.SingleLine(value));
}
