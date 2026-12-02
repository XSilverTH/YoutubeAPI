using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class PlaylistCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var root = new Command("playlist", "Playlist querying, creation, and management.");
        var info = new Command("info", "Retrieve playlist metadata.");
        var infoArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        info.Arguments.Add(infoArg);
        SetNetworkAction(info, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(infoArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = PlaylistId.Parse(raw);
            using var client = CreateClient(options);
            var value = await client.Playlists.GetAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, value, CliJsonContext.Default.Playlist, TableFormatter.RenderPlaylist);
            return 0;
        });
        root.Subcommands.Add(info);

        var items = new Command("items", "List items in a playlist.");
        var itemsArg = new Argument<string?>("playlist") { Arity = ArgumentArity.ZeroOrOne, Description = "Playlist ID or URL; omit when resuming." };
        items.Arguments.Add(itemsArg);
        PaginationOptions.AddTo(items);
        SetNetworkAction(items, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var raw = parse.GetValue(itemsArg);
            var explicitPlaylist = parse.GetResult(itemsArg) is { Implicit: false } && !string.IsNullOrWhiteSpace(raw);
            PlaylistId? id = null;
            PlaylistItemsContinuation? initial = null;
            if (pagination.HasExplicitContinuation)
            {
                if (explicitPlaylist) throw new ArgumentException("Playlist ID cannot be specified when resuming with a continuation token.");
                initial = PlaylistItemsContinuation.Import(pagination.Continuation!);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID is required when not resuming with a continuation token.");
                id = PlaylistId.Parse(raw);
            }
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Playlists.GetItemsPageAsync(id!.Value, token),
                (cont, token) => client.Playlists.GetItemsPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopePlaylistItem,
                CliJsonContext.Default.PlaylistItem, TableFormatter.RenderPlaylistItems, cont => cont.Export(), ct);
            return 0;
        });
        root.Subcommands.Add(items);

        var mine = new Command("mine", "List playlists owned by the authenticated user.");
        PaginationOptions.AddTo(mine);
        SetNetworkAction(mine, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var initial = pagination.HasExplicitContinuation ? OwnedPlaylistsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Playlists.GetMinePageAsync(token),
                (cont, token) => client.Playlists.GetMinePageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopePlaylistSummary,
                CliJsonContext.Default.PlaylistSummary, TableFormatter.RenderPlaylists, cont => cont.Export(), ct);
            return 0;
        });
        root.Subcommands.Add(mine);

        var create = new Command("create", "Create a playlist.");
        var title = new Argument<string>("title") { Description = "Playlist title." };
        var privacy = new Option<string>("--privacy") { DefaultValueFactory = _ => "private", Description = "Privacy: private, unlisted, public." };
        var description = new Option<string?>("--description") { Description = "Playlist description." };
        var videos = new Option<string[]>("--videos") { AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.ZeroOrMore, Description = "Video ID or URL (repeatable; multiple IDs per occurrence)." };
        create.Arguments.Add(title); create.Options.Add(privacy); create.Options.Add(description); create.Options.Add(videos);
        SetNetworkAction(create, defs, async (parse, options, ct) =>
        {
            var rawTitle = parse.GetValue(title);
            if (string.IsNullOrWhiteSpace(rawTitle)) throw new ArgumentException("Playlist title is required.");
            var rawPrivacy = parse.GetValue(privacy) ?? "private";
            if (rawPrivacy is not ("private" or "unlisted" or "public")) throw new ArgumentException("Invalid privacy. Valid values: private, unlisted, public.");
            var parsedPrivacy = rawPrivacy switch { "private" => PlaylistPrivacy.Private, "unlisted" => PlaylistPrivacy.Unlisted, _ => PlaylistPrivacy.Public };
            var initialVideos = (parse.GetValue(videos) ?? []).Select(VideoId.Parse).ToArray();
            if (parse.GetResult(videos) is { Implicit: false } && initialVideos.Length == 0)
                throw new ArgumentException("--videos requires at least one video ID or URL.");
            using var client = CreateClient(options);
            var request = new CreatePlaylistRequest(rawTitle, parse.GetValue(description), parsedPrivacy) { InitialVideos = initialVideos };
            var newId = await client.Playlists.CreateAsync(request, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistCreateResult(newId), CliJsonContext.Default.PlaylistCreateResult, TableFormatter.RenderPlaylistCreate);
            return 0;
        });
        root.Subcommands.Add(create);

        var delete = new Command("delete", "Delete a playlist owned by the authenticated user.");
        var deleteArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        delete.Arguments.Add(deleteArg);
        SetNetworkAction(delete, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(deleteArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = PlaylistId.Parse(raw);
            using var client = CreateClient(options);
            await client.Playlists.DeleteAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id), CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Deleted playlist {result.PlaylistId.Value}"));
            return 0;
        }, parse =>
        {
            var target = parse.GetValue(deleteArg);
            if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = PlaylistId.Parse(target);
            return $"Delete playlist {id}?";
        });
        root.Subcommands.Add(delete);

        var add = new Command("add", "Append a video to an owned playlist.");
        var addPlaylist = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        var addVideo = new Argument<string>("video") { Description = "Video ID or URL." };
        add.Arguments.Add(addPlaylist); add.Arguments.Add(addVideo);
        SetNetworkAction(add, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(addPlaylist); var rawVideo = parse.GetValue(addVideo);
            if (string.IsNullOrWhiteSpace(rawPlaylist) || string.IsNullOrWhiteSpace(rawVideo)) throw new ArgumentException("Playlist and video IDs are required.");
            var id = PlaylistId.Parse(rawPlaylist); var videoId = VideoId.Parse(rawVideo);
            using var client = CreateClient(options); await client.Playlists.AddVideoAsync(id, videoId, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, videoId), CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Added video {result.VideoId!.Value.Value} to playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(add);

        var remove = new Command("remove", "Remove a video occurrence from an owned playlist.");
        var removePlaylist = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        var itemIdArg = new Argument<string>("playlist-item-id") { Description = "Playlist item occurrence ID." };
        remove.Arguments.Add(removePlaylist); remove.Arguments.Add(itemIdArg);
        SetNetworkAction(remove, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(removePlaylist); var rawItem = parse.GetValue(itemIdArg);
            if (string.IsNullOrWhiteSpace(rawPlaylist) || string.IsNullOrWhiteSpace(rawItem)) throw new ArgumentException("Playlist and playlist item IDs are required.");
            var id = PlaylistId.Parse(rawPlaylist); var itemId = PlaylistItemId.Parse(rawItem);
            using var client = CreateClient(options); await client.Playlists.RemoveItemAsync(id, itemId, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, ItemId: itemId), CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed playlist item {result.ItemId!.Value.Value} from playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(remove);
        return root;
    }
}
