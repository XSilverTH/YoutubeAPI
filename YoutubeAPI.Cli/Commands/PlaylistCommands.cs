using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildPlaylistCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var playlistCmd = new Command("playlist", "Playlist querying, creation, and management operations.");

        // playlist info <playlist>
        var infoCmd = new Command("info", "Retrieve full playlist metadata.");
        var playlistArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        infoCmd.Arguments.Add(playlistArg);
        infoCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var playlistRaw = parseResult.GetValue(playlistArg);
                if (string.IsNullOrWhiteSpace(playlistRaw))
                    throw new ArgumentException("Playlist identifier is required.");

                var playlistId = PlaylistId.Parse(playlistRaw);
                using var client = CreateClient(options);
                var playlist = await client.Playlists.GetAsync(playlistId, linked.Token);

                OutputFormatter.ExecuteSingle(
                    options,
                    playlist,
                    CliJsonContext.Default.Playlist,
                    TableFormatter.RenderPlaylist);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(infoCmd);

        // playlist items [<playlist>]
        var itemsCmd = new Command("items", "Retrieve items contained in a playlist.");
        var itemsPlaylistArg = new Argument<string?>("playlist")
            { Arity = ArgumentArity.ZeroOrOne, Description = "Playlist ID or URL." };
        itemsCmd.Arguments.Add(itemsPlaylistArg);
        itemsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var playlistResult = parseResult.GetResult(itemsPlaylistArg);
                var hasExplicitPlaylist = playlistResult is not null && !playlistResult.Implicit &&
                                          !string.IsNullOrWhiteSpace(parseResult.GetValue(itemsPlaylistArg));

                PlaylistItemsContinuation? initialContinuation = null;
                PlaylistId? playlistId = null;

                if (options.HasExplicitContinuation)
                {
                    if (hasExplicitPlaylist)
                        throw new ArgumentException(
                            "Playlist ID cannot be specified when resuming with a continuation token.");

                    initialContinuation = PlaylistItemsContinuation.Import(options.Continuation!);
                }
                else
                {
                    var playlistRaw = parseResult.GetValue(itemsPlaylistArg);
                    if (string.IsNullOrWhiteSpace(playlistRaw))
                        throw new ArgumentException(
                            "Playlist ID is required when not resuming with a continuation token.");

                    playlistId = PlaylistId.Parse(playlistRaw);
                }

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Playlists.GetItemsPageAsync(playlistId!.Value, token),
                    (cont, token) => client.Playlists.GetItemsPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopePlaylistItem,
                    CliJsonContext.Default.PlaylistItem,
                    TableFormatter.RenderPlaylistItems,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(itemsCmd);

        // playlist mine
        var mineCmd = new Command("mine", "Retrieve playlists owned by the authenticated user.");
        mineCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var initialContinuation = options.HasExplicitContinuation
                    ? OwnedPlaylistsContinuation.Import(options.Continuation!)
                    : null;

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Playlists.GetMinePageAsync(token),
                    (cont, token) => client.Playlists.GetMinePageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopePlaylistSummary,
                    CliJsonContext.Default.PlaylistSummary,
                    TableFormatter.RenderPlaylists,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(mineCmd);

        // playlist create --title <text> [--description <text>] [--privacy private|unlisted|public]
        var createCmd = new Command("create", "Create a new playlist.");
        var titleOpt = new Option<string>("--title") { Description = "Playlist title.", Required = true };
        var descOpt = new Option<string?>("--description") { Description = "Playlist description." };
        var privacyOpt = new Option<string>("--privacy")
            { DefaultValueFactory = _ => "private", Description = "Playlist privacy: private, unlisted, public." };
        createCmd.Options.Add(titleOpt);
        createCmd.Options.Add(descOpt);
        createCmd.Options.Add(privacyOpt);
        createCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var title = parseResult.GetValue(titleOpt);
                if (string.IsNullOrWhiteSpace(title))
                    throw new ArgumentException("--title is required.");

                var desc = parseResult.GetValue(descOpt);
                var privacyStr = parseResult.GetValue(privacyOpt) ?? "private";
                if (!Enum.TryParse<PlaylistPrivacy>(privacyStr, true, out var privacy))
                    throw new ArgumentException(
                        $"Invalid privacy '{privacyStr}'. Valid values: private, unlisted, public.");

                var req = new CreatePlaylistRequest(title, desc, privacy);
                using var client = CreateClient(options);
                var newId = await client.Playlists.CreateAsync(req, linked.Token);

                var result = new PlaylistCreateResult(newId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.PlaylistCreateResult,
                    TableFormatter.RenderPlaylistCreate);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(createCmd);

        // playlist delete <playlist>
        var deleteCmd = new Command("delete", "Delete a playlist owned by the authenticated user.");
        var deletePlaylistArg = new Argument<string>("playlist") { Description = "Playlist ID to delete." };
        deleteCmd.Arguments.Add(deletePlaylistArg);
        deleteCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var playlistRaw = parseResult.GetValue(deletePlaylistArg);
                if (string.IsNullOrWhiteSpace(playlistRaw))
                    throw new ArgumentException("Playlist ID is required.");

                var playlistId = PlaylistId.Parse(playlistRaw);
                using var client = CreateClient(options);
                await client.Playlists.DeleteAsync(playlistId, linked.Token);

                var result = new PlaylistActionResult(true, playlistId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.PlaylistActionResult,
                    TableFormatter.RenderPlaylistAction);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(deleteCmd);

        // playlist add <playlist> <video>
        var addCmd = new Command("add", "Append a video to an owned playlist.");
        var addPlaylistArg = new Argument<string>("playlist") { Description = "Playlist ID." };
        var addVideoArg = new Argument<string>("video") { Description = "Video ID or URL to add." };
        addCmd.Arguments.Add(addPlaylistArg);
        addCmd.Arguments.Add(addVideoArg);
        addCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var playlistRaw = parseResult.GetValue(addPlaylistArg);
                var videoRaw = parseResult.GetValue(addVideoArg);

                if (string.IsNullOrWhiteSpace(playlistRaw))
                    throw new ArgumentException("Playlist ID is required.");
                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video ID is required.");

                var playlistId = PlaylistId.Parse(playlistRaw);
                var videoId = VideoId.Parse(videoRaw);

                using var client = CreateClient(options);
                await client.Playlists.AddVideoAsync(playlistId, videoId, linked.Token);

                var result = new PlaylistActionResult(true, playlistId, videoId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.PlaylistActionResult,
                    TableFormatter.RenderPlaylistAction);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(addCmd);

        // playlist remove <playlist> <playlist-item-id>
        var removeCmd = new Command("remove", "Remove a video occurrence from an owned playlist.");
        var removePlaylistArg = new Argument<string>("playlist") { Description = "Playlist ID." };
        var removeItemArg = new Argument<string>("playlist-item-id") { Description = "Playlist item occurrence ID." };
        removeCmd.Arguments.Add(removePlaylistArg);
        removeCmd.Arguments.Add(removeItemArg);
        removeCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var playlistRaw = parseResult.GetValue(removePlaylistArg);
                var itemRaw = parseResult.GetValue(removeItemArg);

                if (string.IsNullOrWhiteSpace(playlistRaw))
                    throw new ArgumentException("Playlist ID is required.");
                if (string.IsNullOrWhiteSpace(itemRaw))
                    throw new ArgumentException("Playlist item ID is required.");

                var playlistId = PlaylistId.Parse(playlistRaw);
                var itemId = PlaylistItemId.Parse(itemRaw);

                using var client = CreateClient(options);
                await client.Playlists.RemoveItemAsync(playlistId, itemId, linked.Token);

                var result = new PlaylistActionResult(true, playlistId, ItemId: itemId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.PlaylistActionResult,
                    TableFormatter.RenderPlaylistAction);

                return 0;
            });
        });
        playlistCmd.Subcommands.Add(removeCmd);

        return playlistCmd;
    }

    // =========================================================================
    // 6. comments
    // =========================================================================
}
