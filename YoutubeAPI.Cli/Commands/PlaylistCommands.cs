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
    internal static PlaylistId ResolvePlaylistArgument(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Equals("watch-later", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("watchlater", StringComparison.OrdinalIgnoreCase))
            return PlaylistId.WatchLater;
        if (trimmed.Equals("liked", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("liked-videos", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("likedvideos", StringComparison.OrdinalIgnoreCase))
            return PlaylistId.LikedVideos;

        return PlaylistId.Parse(trimmed);
    }

    internal static Command Build(OptionDefinitions defs)
    {
        var root = new Command("playlist", "Playlist querying, creation, editing, reordering, and management.");

        var info = new Command("info", "Retrieve playlist metadata.");
        var infoArg = new Argument<string>("playlist") { Description = "Playlist ID, URL, 'watch-later', or 'liked'." };
        info.Arguments.Add(infoArg);
        SetNetworkAction(info, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(infoArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = ResolvePlaylistArgument(raw);
            using var client = CreateClient(options);
            var value = await client.Playlists.GetAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, value, CliJsonContext.Default.Playlist, TableFormatter.RenderPlaylist);
            return 0;
        });
        root.Subcommands.Add(info);

        var items = new Command("items", "List items in a playlist.");
        var itemsArg = new Argument<string?>("playlist") { Arity = ArgumentArity.ZeroOrOne, Description = "Playlist ID, URL, 'watch-later', or 'liked'; omit when resuming." };
        var viewOption = new Option<string?>("--view") { Description = "Playlist sort or filter view label (for example: Latest, Oldest, Popular, Videos, Shorts)." };
        items.Arguments.Add(itemsArg);
        items.Options.Add(viewOption);
        PaginationOptions.AddTo(items);
        SetNetworkAction(items, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var raw = parse.GetValue(itemsArg);
            var requestedView = parse.GetValue(viewOption);
            var explicitPlaylist = parse.GetResult(itemsArg) is { Implicit: false } && !string.IsNullOrWhiteSpace(raw);
            PlaylistId? id = null;
            PlaylistItemsContinuation? initial = null;
            if (pagination.HasExplicitContinuation)
            {
                if (explicitPlaylist) throw new ArgumentException("Playlist ID cannot be specified when resuming with a continuation token.");
                if (!string.IsNullOrWhiteSpace(requestedView)) throw new ArgumentException("--view cannot be specified when resuming with a continuation token.");
                initial = PlaylistItemsContinuation.Import(pagination.Continuation!);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID is required when not resuming with a continuation token.");
                id = ResolvePlaylistArgument(raw);
            }
            using var client = CreateClient(options);
            Func<CancellationToken, Task<Page<PlaylistItem, PlaylistItemsContinuation>>> fetchFirst =
                string.IsNullOrWhiteSpace(requestedView)
                    ? token => client.Playlists.GetItemsPageAsync(id!.Value, token)
                    : async token =>
                    {
                        var playlist = await client.Playlists.GetAsync(id!.Value, token);
                        var matched = playlist.Views.FirstOrDefault(v =>
                            v.Title.Equals(requestedView.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (matched is null)
                        {
                            var available = playlist.Views.Count > 0
                                ? $" Available views: {string.Join(", ", playlist.Views.Select(v => v.Title))}."
                                : " This playlist does not expose alternate views.";
                            throw new ArgumentException($"View '{requestedView}' was not found on playlist '{id.Value.Value}'.{available}");
                        }
                        return await client.Playlists.GetItemsPageAsync(matched, token);
                    };

            await OutputFormatter.ExecuteCollectionAsync(options, pagination, fetchFirst,
                (cont, token) => client.Playlists.GetItemsPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopePlaylistItem,
                CliJsonContext.Default.PlaylistItem, TableFormatter.RenderPlaylistItems, cont => cont.Export(), ct);
            return 0;
        });
        root.Subcommands.Add(items);

        var mine = new Command("mine", "List playlists owned or saved by the authenticated user.");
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

        var watchLater = new Command("watch-later", "Inspect or modify the authenticated user's Watch Later playlist.");
        var wlItems = new Command("items", "List items in Watch Later.");
        PaginationOptions.AddTo(wlItems);
        SetNetworkAction(wlItems, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var initial = pagination.HasExplicitContinuation ? PlaylistItemsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Playlists.GetWatchLaterItemsPageAsync(token),
                (cont, token) => client.Playlists.GetItemsPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopePlaylistItem,
                CliJsonContext.Default.PlaylistItem, TableFormatter.RenderPlaylistItems, cont => cont.Export(), ct);
            return 0;
        });
        watchLater.Subcommands.Add(wlItems);

        var wlAdd = new Command("add", "Add one or more videos to Watch Later.");
        var wlAddVideos = new Argument<string[]>("videos") { Arity = ArgumentArity.OneOrMore, Description = "Video ID(s) or URL(s)." };
        wlAdd.Arguments.Add(wlAddVideos);
        SetNetworkAction(wlAdd, defs, async (parse, options, ct) =>
        {
            var rawVideos = parse.GetValue(wlAddVideos) ?? [];
            if (rawVideos.Length == 0) throw new ArgumentException("At least one video ID or URL is required.");
            var videoIds = rawVideos.Select(VideoId.Parse).ToArray();
            using var client = CreateClient(options);
            var added = await client.Playlists.AddVideosAsync(PlaylistId.WatchLater, videoIds, allowDuplicates: false, ct);
            OutputFormatter.ExecuteSingle(options,
                new PlaylistActionResult(true, PlaylistId.WatchLater, videoIds.Length == 1 ? videoIds[0] : null, Action: "watch_later.add", AddedItems: added.Count > 0 ? added : null),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Added {videoIds.Length} video(s) to Watch Later"));
            return 0;
        });
        watchLater.Subcommands.Add(wlAdd);

        var wlRemove = new Command("remove", "Remove one or more videos from Watch Later.");
        var wlRemoveVideos = new Argument<string[]>("videos") { Arity = ArgumentArity.OneOrMore, Description = "Video ID(s) or URL(s)." };
        wlRemove.Arguments.Add(wlRemoveVideos);
        SetNetworkAction(wlRemove, defs, async (parse, options, ct) =>
        {
            var rawVideos = parse.GetValue(wlRemoveVideos) ?? [];
            if (rawVideos.Length == 0) throw new ArgumentException("At least one video ID or URL is required.");
            var videoIds = rawVideos.Select(VideoId.Parse).ToArray();
            using var client = CreateClient(options);
            await client.Playlists.RemoveVideosAsync(PlaylistId.WatchLater, videoIds, ct);
            OutputFormatter.ExecuteSingle(options,
                new PlaylistActionResult(true, PlaylistId.WatchLater, videoIds.Length == 1 ? videoIds[0] : null, Action: "watch_later.remove"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed {videoIds.Length} video(s) from Watch Later"));
            return 0;
        });
        watchLater.Subcommands.Add(wlRemove);
        root.Subcommands.Add(watchLater);

        var liked = new Command("liked", "List items in the authenticated user's Liked Videos playlist.");
        PaginationOptions.AddTo(liked);
        SetNetworkAction(liked, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var initial = pagination.HasExplicitContinuation ? PlaylistItemsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Playlists.GetLikedVideosItemsPageAsync(token),
                (cont, token) => client.Playlists.GetItemsPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopePlaylistItem,
                CliJsonContext.Default.PlaylistItem, TableFormatter.RenderPlaylistItems, cont => cont.Export(), ct);
            return 0;
        });
        root.Subcommands.Add(liked);

        var create = new Command("create", "Create a playlist.");
        var title = new Argument<string>("title") { Description = "Playlist title." };
        var privacy = new Option<string>("--privacy") { DefaultValueFactory = _ => "private", Description = "Privacy: private, unlisted, public." };
        var description = new Option<string?>("--description") { Description = "Playlist description." };
        var videos = new Option<string[]>("--videos") { AllowMultipleArgumentsPerToken = true, Arity = ArgumentArity.ZeroOrMore, Description = "Video ID or URL (repeatable; multiple IDs per occurrence)." };
        var fromPlaylist = new Option<string?>("--from-playlist") { Description = "Optional source playlist ID or URL whose items should be copied into the new playlist." };
        create.Arguments.Add(title); create.Options.Add(privacy); create.Options.Add(description); create.Options.Add(videos); create.Options.Add(fromPlaylist);
        SetNetworkAction(create, defs, async (parse, options, ct) =>
        {
            var rawTitle = parse.GetValue(title);
            if (string.IsNullOrWhiteSpace(rawTitle)) throw new ArgumentException("Playlist title is required.");
            var parsedPrivacy = ParsePrivacyOption(parse.GetValue(privacy) ?? "private");
            var initialVideos = (parse.GetValue(videos) ?? []).Select(VideoId.Parse).ToArray();
            if (parse.GetResult(videos) is { Implicit: false } && initialVideos.Length == 0)
                throw new ArgumentException("--videos requires at least one video ID or URL.");
            var rawSource = parse.GetValue(fromPlaylist);
            PlaylistId? sourcePlaylistId = string.IsNullOrWhiteSpace(rawSource) ? null : ResolvePlaylistArgument(rawSource);
            using var client = CreateClient(options);
            var request = new CreatePlaylistRequest(rawTitle, parse.GetValue(description), parsedPrivacy)
            {
                InitialVideos = initialVideos.Length > 0 ? initialVideos : null,
                SourcePlaylist = sourcePlaylistId
            };
            var newId = await client.Playlists.CreateAsync(request, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistCreateResult(newId), CliJsonContext.Default.PlaylistCreateResult, TableFormatter.RenderPlaylistCreate);
            return 0;
        });
        root.Subcommands.Add(create);

        var edit = new Command("edit", "Update title, description, or privacy of an owned playlist.");
        var editPlaylist = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        var editTitle = new Option<string?>("--title") { Description = "New playlist title." };
        var editDescription = new Option<string?>("--description") { Description = "New playlist description (pass empty string to clear)." };
        var editPrivacy = new Option<string?>("--privacy") { Description = "New privacy: private, unlisted, public." };
        edit.Arguments.Add(editPlaylist); edit.Options.Add(editTitle); edit.Options.Add(editDescription); edit.Options.Add(editPrivacy);
        SetNetworkAction(edit, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(editPlaylist);
            if (string.IsNullOrWhiteSpace(rawPlaylist)) throw new ArgumentException("Playlist ID or URL is required.");
            var newTitle = parse.GetValue(editTitle);
            var newDesc = parse.GetValue(editDescription);
            var rawPriv = parse.GetValue(editPrivacy);
            PlaylistPrivacy? newPriv = rawPriv is null ? null : ParsePrivacyOption(rawPriv);
            if (newTitle is null && newDesc is null && newPriv is null)
                throw new ArgumentException("Specify at least one of --title, --description, or --privacy.");
            if (newTitle is not null && string.IsNullOrWhiteSpace(newTitle))
                throw new ArgumentException("--title cannot be empty or whitespace.");

            var id = ResolvePlaylistArgument(rawPlaylist);
            using var client = CreateClient(options);
            await client.Playlists.UpdateAsync(id, newTitle, newDesc, newPriv, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, Action: "edit"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Updated playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(edit);

        var delete = new Command("delete", "Delete a playlist owned by the authenticated user.");
        var deleteArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        delete.Arguments.Add(deleteArg);
        SetNetworkAction(delete, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(deleteArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = ResolvePlaylistArgument(raw);
            using var client = CreateClient(options);
            await client.Playlists.DeleteAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id), CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Deleted playlist {result.PlaylistId.Value}"));
            return 0;
        }, parse =>
        {
            var target = parse.GetValue(deleteArg);
            if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = ResolvePlaylistArgument(target);
            return $"Delete playlist {id}?";
        });
        root.Subcommands.Add(delete);

        var add = new Command("add", "Append one or more videos to an owned playlist.");
        var addPlaylist = new Argument<string>("playlist") { Description = "Playlist ID, URL, or 'watch-later'." };
        var addVideos = new Argument<string[]>("videos") { Arity = ArgumentArity.OneOrMore, Description = "Video ID(s) or URL(s)." };
        var noDuplicates = new Option<bool>("--no-duplicates") { Description = "Ask YouTube to skip videos that are already in the playlist." };
        add.Arguments.Add(addPlaylist); add.Arguments.Add(addVideos); add.Options.Add(noDuplicates);
        SetNetworkAction(add, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(addPlaylist);
            var rawVideoList = parse.GetValue(addVideos) ?? [];
            if (string.IsNullOrWhiteSpace(rawPlaylist) || rawVideoList.Length == 0)
                throw new ArgumentException("Playlist and at least one video ID or URL are required.");
            var id = ResolvePlaylistArgument(rawPlaylist);
            var videoIds = rawVideoList.Select(VideoId.Parse).ToArray();
            var allowDuplicates = !parse.GetValue(noDuplicates);
            using var client = CreateClient(options);
            var addedItems = await client.Playlists.AddVideosAsync(id, videoIds, allowDuplicates, ct);
            OutputFormatter.ExecuteSingle(options,
                new PlaylistActionResult(true, id, videoIds.Length == 1 ? videoIds[0] : null,
                    addedItems.Count == 1 ? addedItems[0].ItemId : null,
                    AddedItems: addedItems.Count > 0 ? addedItems : null),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) =>
                {
                    if (videoIds.Length == 1)
                        writer.WriteLine($"✓ Added video {videoIds[0].Value} to playlist {result.PlaylistId.Value}");
                    else
                        writer.WriteLine($"✓ Added {videoIds.Length} videos to playlist {result.PlaylistId.Value}");
                });
            return 0;
        });
        root.Subcommands.Add(add);

        var addPlaylistCmd = new Command("add-playlist", "Copy all videos from another playlist into an owned playlist.");
        var destPlaylistArg = new Argument<string>("playlist") { Description = "Destination playlist ID or URL." };
        var srcPlaylistArg = new Argument<string>("source-playlist") { Description = "Source playlist ID or URL to copy from." };
        addPlaylistCmd.Arguments.Add(destPlaylistArg); addPlaylistCmd.Arguments.Add(srcPlaylistArg);
        SetNetworkAction(addPlaylistCmd, defs, async (parse, options, ct) =>
        {
            var rawDest = parse.GetValue(destPlaylistArg);
            var rawSrc = parse.GetValue(srcPlaylistArg);
            if (string.IsNullOrWhiteSpace(rawDest) || string.IsNullOrWhiteSpace(rawSrc))
                throw new ArgumentException("Destination and source playlist IDs are required.");
            var destId = ResolvePlaylistArgument(rawDest);
            var srcId = ResolvePlaylistArgument(rawSrc);
            using var client = CreateClient(options);
            await client.Playlists.AddPlaylistAsync(destId, srcId, ct);
            OutputFormatter.ExecuteSingle(options,
                new PlaylistActionResult(true, destId, Action: "add_playlist", SourcePlaylistId: srcId),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Copied playlist {result.SourcePlaylistId!.Value.Value} into playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(addPlaylistCmd);

        var remove = new Command("remove", "Remove a video occurrence from an owned playlist by playlist item ID.");
        var removePlaylist = new Argument<string>("playlist") { Description = "Playlist ID, URL, or 'watch-later'." };
        var itemIdArg = new Argument<string>("playlist-item-id") { Description = "Playlist item occurrence ID." };
        remove.Arguments.Add(removePlaylist); remove.Arguments.Add(itemIdArg);
        SetNetworkAction(remove, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(removePlaylist); var rawItem = parse.GetValue(itemIdArg);
            if (string.IsNullOrWhiteSpace(rawPlaylist) || string.IsNullOrWhiteSpace(rawItem)) throw new ArgumentException("Playlist and playlist item IDs are required.");
            var id = ResolvePlaylistArgument(rawPlaylist); var itemId = PlaylistItemId.Parse(rawItem);
            using var client = CreateClient(options); await client.Playlists.RemoveItemAsync(id, itemId, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, ItemId: itemId), CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed playlist item {result.ItemId!.Value.Value} from playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(remove);

        var removeVideo = new Command("remove-video", "Remove one or more videos from an owned playlist by video ID or URL.");
        var rvPlaylist = new Argument<string>("playlist") { Description = "Playlist ID, URL, or 'watch-later'." };
        var rvVideos = new Argument<string[]>("videos") { Arity = ArgumentArity.OneOrMore, Description = "Video ID(s) or URL(s)." };
        removeVideo.Arguments.Add(rvPlaylist); removeVideo.Arguments.Add(rvVideos);
        SetNetworkAction(removeVideo, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(rvPlaylist);
            var rawVideoList = parse.GetValue(rvVideos) ?? [];
            if (string.IsNullOrWhiteSpace(rawPlaylist) || rawVideoList.Length == 0)
                throw new ArgumentException("Playlist and at least one video ID or URL are required.");
            var id = ResolvePlaylistArgument(rawPlaylist);
            var videoIds = rawVideoList.Select(VideoId.Parse).ToArray();
            using var client = CreateClient(options);
            await client.Playlists.RemoveVideosAsync(id, videoIds, ct);
            OutputFormatter.ExecuteSingle(options,
                new PlaylistActionResult(true, id, videoIds.Length == 1 ? videoIds[0] : null, Action: "remove_video"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed {videoIds.Length} video(s) from playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(removeVideo);

        var move = new Command("move", "Reorder an item occurrence within an owned playlist.");
        var movePlaylist = new Argument<string>("playlist") { Description = "Playlist ID, URL, or 'watch-later'." };
        var moveItem = new Argument<string>("playlist-item-id") { Description = "Playlist item occurrence ID to move." };
        var beforeOpt = new Option<string?>("--before") { Description = "Move directly before this playlist item occurrence ID." };
        var afterOpt = new Option<string?>("--after") { Description = "Move directly after this playlist item occurrence ID." };
        var topOpt = new Option<bool>("--top") { Description = "Move to the top (position 1) of the playlist." };
        var bottomOpt = new Option<bool>("--bottom") { Description = "Move to the bottom of the playlist." };
        var posOpt = new Option<int?>("--position") { Description = "Move to this 1-based position in the playlist." };
        move.Arguments.Add(movePlaylist); move.Arguments.Add(moveItem);
        move.Options.Add(beforeOpt); move.Options.Add(afterOpt); move.Options.Add(topOpt); move.Options.Add(bottomOpt); move.Options.Add(posOpt);
        SetNetworkAction(move, defs, async (parse, options, ct) =>
        {
            var rawPlaylist = parse.GetValue(movePlaylist);
            var rawItem = parse.GetValue(moveItem);
            if (string.IsNullOrWhiteSpace(rawPlaylist) || string.IsNullOrWhiteSpace(rawItem))
                throw new ArgumentException("Playlist and playlist item IDs are required.");

            var before = parse.GetValue(beforeOpt);
            var after = parse.GetValue(afterOpt);
            var top = parse.GetValue(topOpt);
            var bottom = parse.GetValue(bottomOpt);
            var pos = parse.GetValue(posOpt);

            var modes = (before is not null ? 1 : 0) + (after is not null ? 1 : 0) + (top ? 1 : 0) + (bottom ? 1 : 0) + (pos is not null ? 1 : 0);
            if (modes != 1)
                throw new ArgumentException("Specify exactly one destination option: --before, --after, --top, --bottom, or --position.");
            if (pos is < 1)
                throw new ArgumentException("--position must be at least 1.");

            var id = ResolvePlaylistArgument(rawPlaylist);
            var itemId = PlaylistItemId.Parse(rawItem);
            using var client = CreateClient(options);

            if (before is not null)
                await client.Playlists.MoveItemBeforeAsync(id, itemId, PlaylistItemId.Parse(before), ct);
            else if (after is not null)
                await client.Playlists.MoveItemAfterAsync(id, itemId, PlaylistItemId.Parse(after), ct);
            else if (top)
                await client.Playlists.MoveItemToTopAsync(id, itemId, ct);
            else if (bottom)
                await client.Playlists.MoveItemToBottomAsync(id, itemId, ct);
            else
                await client.Playlists.MoveItemAsync(id, itemId, pos!.Value, ct);

            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, ItemId: itemId, Action: "move"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Moved playlist item {result.ItemId!.Value.Value} in playlist {result.PlaylistId.Value}"));
            return 0;
        });
        root.Subcommands.Add(move);

        var save = new Command("save", "Save (bookmark) another user's playlist to your library.");
        var saveArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        save.Arguments.Add(saveArg);
        SetNetworkAction(save, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(saveArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = ResolvePlaylistArgument(raw);
            using var client = CreateClient(options);
            await client.Playlists.SaveAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, Action: "save"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Saved playlist {result.PlaylistId.Value} to your library"));
            return 0;
        });
        root.Subcommands.Add(save);

        var unsave = new Command("unsave", "Remove a saved playlist from your library.");
        var unsaveArg = new Argument<string>("playlist") { Description = "Playlist ID or URL." };
        unsave.Arguments.Add(unsaveArg);
        SetNetworkAction(unsave, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(unsaveArg);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("Playlist ID or URL is required.");
            var id = ResolvePlaylistArgument(raw);
            using var client = CreateClient(options);
            await client.Playlists.UnsaveAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, new PlaylistActionResult(true, id, Action: "unsave"),
                CliJsonContext.Default.PlaylistActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed saved playlist {result.PlaylistId.Value} from your library"));
            return 0;
        });
        root.Subcommands.Add(unsave);

        var memberships = new Command("memberships", "Check which of your playlists contain one or more videos.");
        var membershipVideos = new Argument<string[]>("videos") { Arity = ArgumentArity.OneOrMore, Description = "Video ID(s) or URL(s)." };
        memberships.Arguments.Add(membershipVideos);
        SetNetworkAction(memberships, defs, async (parse, options, ct) =>
        {
            var rawVideos = parse.GetValue(membershipVideos) ?? [];
            if (rawVideos.Length == 0) throw new ArgumentException("At least one video ID or URL is required.");
            var videoIds = rawVideos.Select(VideoId.Parse).ToArray();
            using var client = CreateClient(options);
            var list = await client.Playlists.GetMembershipsAsync(videoIds, ct);
            OutputFormatter.ExecuteSingle(options, list, CliJsonContext.Default.IReadOnlyListPlaylistMembership, TableFormatter.RenderPlaylistMemberships);
            return 0;
        });
        root.Subcommands.Add(memberships);

        return root;
    }

    private static PlaylistPrivacy ParsePrivacyOption(string raw)
    {
        if (raw.Equals("private", StringComparison.OrdinalIgnoreCase)) return PlaylistPrivacy.Private;
        if (raw.Equals("unlisted", StringComparison.OrdinalIgnoreCase)) return PlaylistPrivacy.Unlisted;
        if (raw.Equals("public", StringComparison.OrdinalIgnoreCase)) return PlaylistPrivacy.Public;
        throw new ArgumentException("Invalid privacy. Valid values: private, unlisted, public.");
    }
}
