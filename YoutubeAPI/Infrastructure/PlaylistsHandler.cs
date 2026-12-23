using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal sealed class PlaylistsHandler(InnerTubeSession session) : IYouTubePlaylistsHandler
{
    private const string MixContinuationPrefix = "mix:";

    public async Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken)
    {
        EnsureAuthIfPersonalBuiltIn(playlistId);

        if (playlistId.IsMix)
            return await GetMixAsync(playlistId, cancellationToken).ConfigureAwait(false);

        var browseId = ToBrowseId(playlistId);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("browseId", browseId); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        var unavailableItemCount = InspectAlertsAndThrowIfFatal(root, playlistId);

        var playlist = ParsePlaylistDetails(root, playlistId, unavailableItemCount, isAuthenticated: session.Options.Authentication is not null);
        if (playlist is null)
            throw new ResourceNotFoundException($"Playlist '{playlistId.Value}' was not found.");

        return ModelBinding.Attach(session.Owner, playlist);
    }

    public async Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistId playlistId,
        CancellationToken cancellationToken)
    {
        EnsureAuthIfPersonalBuiltIn(playlistId);

        if (playlistId.IsMix)
            return await GetMixItemsPageAsync(playlistId, null, 1, cancellationToken).ConfigureAwait(false);

        var browseId = ToBrowseId(playlistId);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("browseId", browseId); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        InspectAlertsAndThrowIfFatal(doc.RootElement, playlistId);

        return ModelBinding.AttachPage(session.Owner,
            ParsePlaylistItemsResponse(doc.RootElement, playlistId, startPosition: 1));
    }

    public async Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistView view,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(view);
        var target = view.Target.Value;
        if (string.IsNullOrWhiteSpace(target.PlaylistId.Value))
            throw new InvalidOperationException(
                "This PlaylistView does not contain routing metadata. Fetch the playlist from a live YouTubeClient first.");

        EnsureAuthIfPersonalBuiltIn(target.PlaylistId);

        if (!string.IsNullOrWhiteSpace(target.ContinuationToken))
        {
            using var contDoc = await session.PostInnerTubeAsync(
                "browse",
                writer => { writer.WriteString("continuation", target.ContinuationToken); },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return ModelBinding.AttachPage(session.Owner,
                ParsePlaylistItemsResponse(contDoc.RootElement, target.PlaylistId, startPosition: 1));
        }

        var browseId = ToBrowseId(target.PlaylistId);
        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer =>
            {
                writer.WriteString("browseId", browseId);
                if (!string.IsNullOrWhiteSpace(target.BrowseParams))
                    writer.WriteString("params", target.BrowseParams);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        InspectAlertsAndThrowIfFatal(doc.RootElement, target.PlaylistId);

        return ModelBinding.AttachPage(session.Owner,
            ParsePlaylistItemsResponse(doc.RootElement, target.PlaylistId, startPosition: 1));
    }

    public async Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(
        PlaylistItemsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);

        if (TryParseMixContinuation(continuation, out var mixPlaylistId, out var pivotVideoId, out var nextStartPos))
            return await GetMixItemsPageAsync(mixPlaylistId, pivotVideoId, nextStartPos, cancellationToken)
                .ConfigureAwait(false);

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => { writer.WriteString("continuation", continuation.Token); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        PlaylistId? parsedPlaylistId = !string.IsNullOrEmpty(continuation.PlaylistId) &&
                                       PlaylistId.TryParse(continuation.PlaylistId, out var pid)
            ? pid
            : null;

        return ModelBinding.AttachPage(session.Owner,
            ParsePlaylistItemsResponse(doc.RootElement, parsedPlaylistId, startPosition: 1));
    }

    public Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        CancellationToken cancellationToken)
    {
        return session.RunBrowseWithProfileIdAsync(
            writer => writer.WriteString("browseId", "FEplaylist_aggregation"),
            (root, profileId) => ModelBinding.AttachPage(session.Owner, ParseOwnedPlaylistsResponse(root, profileId)),
            cancellationToken);
    }

    public async Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(
        OwnedPlaylistsContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        session.EnsureAuthenticated();
        var profileId = await session.GetActiveProfileIdAsync(cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(continuation.ProfileId) &&
            !string.Equals(continuation.ProfileId, profileId, StringComparison.Ordinal))
            throw new PermissionDeniedException("Continuation token was issued for a different account profile.");

        using var doc = await session.PostInnerTubeAsync(
            "browse",
            writer => writer.WriteString("continuation", continuation.Token),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ModelBinding.AttachPage(session.Owner, ParseOwnedPlaylistsResponse(doc.RootElement, profileId));
    }

    public async Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ArgumentException("Playlist title cannot be empty or whitespace.", nameof(request));

        session.EnsureAuthenticated();

        var privacyStr = FormatPrivacy(request.Privacy);

        using var doc = await session.PostInnerTubeAsync(
            "playlist/create",
            writer =>
            {
                writer.WriteString("title", request.Title);
                if (!string.IsNullOrEmpty(request.Description))
                    writer.WriteString("description", request.Description);
                writer.WriteString("privacyStatus", privacyStr);
                if (request.SourcePlaylist is { } sourcePlaylist)
                    writer.WriteString("sourcePlaylistId", NormalizeEditPlaylistId(sourcePlaylist));
                if (request.InitialVideos is { Count: > 0 } videos)
                {
                    writer.WriteStartArray("videoIds");
                    foreach (var video in videos)
                        writer.WriteStringValue(video.Value);
                    writer.WriteEndArray();
                }
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var root = doc.RootElement;
        var newPlaylistId = root.TryGetProperty("playlistId", out var pidEl) ? pidEl.GetString() : null;

        if (string.IsNullOrEmpty(newPlaylistId) && root.TryGetProperty("actions", out var actions) &&
            actions.ValueKind == JsonValueKind.Array)
            foreach (var action in actions.EnumerateArray())
                if (action.TryGetProperty("openPopupAction", out var opa) &&
                    opa.TryGetProperty("popup", out var popup) &&
                    popup.TryGetProperty("notificationActionRenderer", out var nar) &&
                    nar.TryGetProperty("actionButton", out var ab) &&
                    ab.TryGetProperty("buttonRenderer", out var br) &&
                    br.TryGetProperty("navigationEndpoint", out var ep) &&
                    ep.TryGetProperty("watchEndpoint", out var we) &&
                    we.TryGetProperty("playlistId", out var pid))
                {
                    newPlaylistId = pid.GetString();
                    break;
                }

        if (string.IsNullOrEmpty(newPlaylistId) || !PlaylistId.TryParse(newPlaylistId, out var playlistId))
            throw new YouTubeProtocolException("Failed to create playlist: no playlistId returned by YouTube.");

        return playlistId;
    }

    public Task UpdateAsync(PlaylistId playlistId, UpdatePlaylistRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.HasChanges)
            throw new ArgumentException("At least one playlist property (Title, Description, or Privacy) must be specified.", nameof(request));

        var builder = new PlaylistEditBuilder();
        if (request.Title is not null) builder.SetTitle(request.Title);
        if (request.Description is not null) builder.SetDescription(request.Description);
        if (request.Privacy is { } privacy) builder.SetPrivacy(privacy);

        return EditAsync(playlistId, builder.Operations, cancellationToken);
    }

    public async Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var canonicalId = NormalizeEditPlaylistId(playlistId);
        using var doc = await session.PostInnerTubeAsync(
            "playlist/delete",
            writer => { writer.WriteString("playlistId", canonicalId); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ValidateDeletePlaylistAcknowledgement(doc.RootElement, canonicalId);
    }

    public async Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken)
    {
        await EditCoreAsync(playlistId, [new PlaylistEditOperation.AddVideo(videoId, true)], "playlist.add", cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(
        PlaylistId playlistId,
        IReadOnlyList<VideoId> videoIds,
        bool allowDuplicates,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        if (videoIds.Count == 0)
            return Task.FromResult<IReadOnlyList<AddedPlaylistItem>>([]);

        var operations = new PlaylistEditOperation[videoIds.Count];
        for (var i = 0; i < videoIds.Count; i++)
            operations[i] = new PlaylistEditOperation.AddVideo(videoIds[i], allowDuplicates);

        return EditCoreAsync(playlistId, operations, "playlist.add", cancellationToken);
    }

    public async Task AddPlaylistAsync(
        PlaylistId playlistId,
        PlaylistId sourcePlaylistId,
        CancellationToken cancellationToken)
    {
        await EditCoreAsync(playlistId, [new PlaylistEditOperation.AddPlaylist(sourcePlaylistId)], "playlist.addPlaylist", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task RemoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken)
    {
        await EditCoreAsync(playlistId, [new PlaylistEditOperation.RemoveItem(itemId)], "playlist.remove", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task RemoveItemsAsync(
        PlaylistId playlistId,
        IReadOnlyList<PlaylistItemId> itemIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        if (itemIds.Count == 0)
            return;

        var operations = new PlaylistEditOperation[itemIds.Count];
        for (var i = 0; i < itemIds.Count; i++)
            operations[i] = new PlaylistEditOperation.RemoveItem(itemIds[i]);

        await EditCoreAsync(playlistId, operations, "playlist.remove", cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken)
    {
        await EditCoreAsync(playlistId, [new PlaylistEditOperation.RemoveVideo(videoId)], "playlist.removeVideo", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task RemoveVideosAsync(
        PlaylistId playlistId,
        IReadOnlyList<VideoId> videoIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        if (videoIds.Count == 0)
            return;

        var operations = new PlaylistEditOperation[videoIds.Count];
        for (var i = 0; i < videoIds.Count; i++)
            operations[i] = new PlaylistEditOperation.RemoveVideo(videoIds[i]);

        await EditCoreAsync(playlistId, operations, "playlist.removeVideo", cancellationToken).ConfigureAwait(false);
    }

    public async Task MoveItemBeforeAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        PlaylistItemId beforeItemId,
        CancellationToken cancellationToken)
    {
        if (itemId == beforeItemId)
            return;

        await EditCoreAsync(playlistId, [new PlaylistEditOperation.MoveBefore(itemId, beforeItemId)], "playlist.move", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MoveItemAfterAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        PlaylistItemId afterItemId,
        CancellationToken cancellationToken)
    {
        if (itemId == afterItemId)
            return;

        await EditCoreAsync(playlistId, [new PlaylistEditOperation.MoveAfter(itemId, afterItemId)], "playlist.move", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task MoveItemToTopAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var firstPage = await GetItemsPageAsync(playlistId, cancellationToken).ConfigureAwait(false);
        var firstWithId = firstPage.Items.FirstOrDefault(static item => item.Id is not null);
        if (firstWithId?.Id is not { } firstId)
            throw new ResourceUnavailableException($"Playlist '{playlistId.Value}' does not contain reorderable items.");

        if (firstId == itemId)
            return;

        await MoveItemBeforeAsync(playlistId, itemId, firstId, cancellationToken).ConfigureAwait(false);
    }

    public async Task MoveItemToBottomAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        PlaylistItemId? lastId = null;
        var page = await GetItemsPageAsync(playlistId, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            foreach (var item in page.Items)
                if (item.Id is { } id)
                    lastId = id;

            if (page.Next is null)
                break;

            page = await GetItemsPageAsync(page.Next, cancellationToken).ConfigureAwait(false);
        }

        if (lastId is not { } targetLastId)
            throw new ResourceUnavailableException($"Playlist '{playlistId.Value}' does not contain reorderable items.");

        if (targetLastId == itemId)
            return;

        await MoveItemAfterAsync(playlistId, itemId, targetLastId, cancellationToken).ConfigureAwait(false);
    }

    public async Task MoveItemAsync(
        PlaylistId playlistId,
        PlaylistItemId itemId,
        int targetPosition,
        CancellationToken cancellationToken)
    {
        if (targetPosition < 1)
            throw new ArgumentOutOfRangeException(nameof(targetPosition), "Target position must be at least 1.");

        session.EnsureAuthenticated();

        var itemIds = new List<PlaylistItemId>();
        var currentIndex = -1;
        var page = await GetItemsPageAsync(playlistId, cancellationToken).ConfigureAwait(false);

        while (true)
        {
            foreach (var item in page.Items)
            {
                if (item.Id is not { } id)
                    continue;

                if (id == itemId)
                    currentIndex = itemIds.Count;
                itemIds.Add(id);
            }

            if (page.Next is null || (currentIndex >= 0 && itemIds.Count > targetPosition))
                break;

            page = await GetItemsPageAsync(page.Next, cancellationToken).ConfigureAwait(false);
        }

        if (currentIndex < 0)
            throw new ResourceNotFoundException($"Playlist item '{itemId.Value}' was not found in playlist '{playlistId.Value}'.");

        var desiredIndex = Math.Min(targetPosition - 1, itemIds.Count - 1);
        if (currentIndex == desiredIndex)
            return;

        var remaining = new List<PlaylistItemId>(itemIds.Count - 1);
        for (var i = 0; i < itemIds.Count; i++)
            if (i != currentIndex)
                remaining.Add(itemIds[i]);

        if (remaining.Count == 0)
            return;

        if (desiredIndex < remaining.Count)
            await MoveItemBeforeAsync(playlistId, itemId, remaining[desiredIndex], cancellationToken).ConfigureAwait(false);
        else
            await MoveItemAfterAsync(playlistId, itemId, remaining[^1], cancellationToken).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(
        PlaylistId playlistId,
        IReadOnlyList<PlaylistEditOperation> operations,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operations);
        if (operations.Count == 0)
            throw new ArgumentException("At least one edit operation is required.", nameof(operations));

        return EditCoreAsync(playlistId, operations, "playlist.edit", cancellationToken);
    }

    public async Task SaveAsync(PlaylistId playlistId, CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var canonicalId = NormalizeEditPlaylistId(playlistId);
        using var doc = await session.PostInnerTubeAsync(
            "like/like",
            writer =>
            {
                writer.WriteStartObject("target");
                writer.WriteString("playlistId", canonicalId);
                writer.WriteEndObject();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ValidatePlaylistSaveAcknowledgement(doc.RootElement, "playlist.save", canonicalId);
    }

    public async Task UnsaveAsync(PlaylistId playlistId, CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var canonicalId = NormalizeEditPlaylistId(playlistId);
        using var doc = await session.PostInnerTubeAsync(
            "like/removelike",
            writer =>
            {
                writer.WriteStartObject("target");
                writer.WriteString("playlistId", canonicalId);
                writer.WriteEndObject();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ValidatePlaylistSaveAcknowledgement(doc.RootElement, "playlist.unsave", canonicalId);
    }

    public async Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(
        IReadOnlyList<VideoId> videoIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(videoIds);
        if (videoIds.Count == 0)
            throw new ArgumentException("At least one video ID is required.", nameof(videoIds));

        session.EnsureAuthenticated();

        using var doc = await session.PostInnerTubeAsync(
            "playlist/get_add_to_playlist",
            writer =>
            {
                writer.WriteStartArray("videoIds");
                foreach (var videoId in videoIds)
                    writer.WriteStringValue(videoId.Value);
                writer.WriteEndArray();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var results = ParsePlaylistMemberships(doc.RootElement);
        foreach (var membership in results)
            ModelBinding.Attach(session.Owner, membership);

        return results;
    }

    private async Task<IReadOnlyList<AddedPlaylistItem>> EditCoreAsync(
        PlaylistId playlistId,
        IReadOnlyList<PlaylistEditOperation> operations,
        string operationName,
        CancellationToken cancellationToken)
    {
        session.EnsureAuthenticated();

        var canonicalId = NormalizeEditPlaylistId(playlistId);
        using var doc = await session.PostInnerTubeAsync(
            "browse/edit_playlist",
            writer =>
            {
                writer.WriteString("playlistId", canonicalId);
                writer.WriteStartArray("actions");
                foreach (var op in operations)
                {
                    writer.WriteStartObject();
                    switch (op)
                    {
                        case PlaylistEditOperation.SetTitle setTitle:
                            writer.WriteString("action", "ACTION_SET_PLAYLIST_NAME");
                            writer.WriteString("playlistName", setTitle.Title);
                            break;
                        case PlaylistEditOperation.SetDescription setDescription:
                            writer.WriteString("action", "ACTION_SET_PLAYLIST_DESCRIPTION");
                            writer.WriteString("playlistDescription", setDescription.Description);
                            break;
                        case PlaylistEditOperation.SetPrivacy setPrivacy:
                            writer.WriteString("action", "ACTION_SET_PLAYLIST_PRIVACY");
                            writer.WriteString("playlistPrivacy", FormatPrivacy(setPrivacy.Privacy));
                            break;
                        case PlaylistEditOperation.AddVideo addVideo:
                            writer.WriteString("action", "ACTION_ADD_VIDEO");
                            writer.WriteString("addedVideoId", addVideo.VideoId.Value);
                            if (!addVideo.AllowDuplicates)
                                writer.WriteString("dedupeOption", "DEDUPE_OPTION_CHECK");
                            break;
                        case PlaylistEditOperation.AddPlaylist addPlaylist:
                            writer.WriteString("action", "ACTION_ADD_PLAYLIST");
                            writer.WriteString("addedFullListId", NormalizeEditPlaylistId(addPlaylist.SourcePlaylistId));
                            break;
                        case PlaylistEditOperation.RemoveItem removeItem:
                            writer.WriteString("action", "ACTION_REMOVE_VIDEO_BY_SET_VIDEO_ID");
                            writer.WriteString("setVideoId", removeItem.ItemId.Value);
                            break;
                        case PlaylistEditOperation.RemoveVideo removeVideo:
                            writer.WriteString("action", "ACTION_REMOVE_VIDEO_BY_VIDEO_ID");
                            writer.WriteString("removedVideoId", removeVideo.VideoId.Value);
                            break;
                        case PlaylistEditOperation.MoveBefore moveBefore:
                            writer.WriteString("action", "ACTION_MOVE_VIDEO_BEFORE");
                            writer.WriteString("setVideoId", moveBefore.ItemId.Value);
                            writer.WriteString("movedSetVideoIdSuccessor", moveBefore.BeforeItemId.Value);
                            break;
                        case PlaylistEditOperation.MoveAfter moveAfter:
                            writer.WriteString("action", "ACTION_MOVE_VIDEO_AFTER");
                            writer.WriteString("setVideoId", moveAfter.ItemId.Value);
                            writer.WriteString("movedSetVideoIdPredecessor", moveAfter.AfterItemId.Value);
                            break;
                    }
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ValidateEditPlaylistAcknowledgement(doc.RootElement, operationName, canonicalId);
        return ParseAddedPlaylistItems(doc.RootElement);
    }

    private async Task<Playlist> GetMixAsync(PlaylistId playlistId, CancellationToken cancellationToken)
    {
        using var doc = await session.PostInnerTubeAsync(
            "next",
            writer => { writer.WriteString("playlistId", playlistId.Value); },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var panel = FindPlaylistPanel(doc.RootElement);
        if (panel.ValueKind != JsonValueKind.Object)
            throw new ResourceNotFoundException($"Mix playlist '{playlistId.Value}' was not found.");

        var playlist = ParsePlaylistPanelMetadata(panel, playlistId);
        return ModelBinding.Attach(session.Owner, playlist);
    }

    private async Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetMixItemsPageAsync(
        PlaylistId playlistId,
        VideoId? pivotVideoId,
        int startPosition,
        CancellationToken cancellationToken)
    {
        using var doc = await session.PostInnerTubeAsync(
            "next",
            writer =>
            {
                writer.WriteString("playlistId", playlistId.Value);
                if (pivotVideoId is { } vid)
                    writer.WriteString("videoId", vid.Value);
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var panel = FindPlaylistPanel(doc.RootElement);
        if (panel.ValueKind != JsonValueKind.Object)
            return new Page<PlaylistItem, PlaylistItemsContinuation>([], null);

        return ModelBinding.AttachPage(session.Owner,
            ParsePlaylistPanelItems(panel, playlistId, pivotVideoId, startPosition));
    }

    private void EnsureAuthIfPersonalBuiltIn(PlaylistId playlistId)
    {
        if (playlistId.IsWatchLater || playlistId.IsLikedVideos)
            session.EnsureAuthenticated();
    }

    private static string ToBrowseId(PlaylistId playlistId) =>
        playlistId.Value.StartsWith("VL", StringComparison.OrdinalIgnoreCase)
            ? playlistId.Value
            : "VL" + playlistId.Value;

    private static string NormalizeEditPlaylistId(PlaylistId playlistId) =>
        playlistId.Value.Length > 2 && playlistId.Value.StartsWith("VL", StringComparison.OrdinalIgnoreCase)
            ? playlistId.Value[2..]
            : playlistId.Value;

    private static string FormatPrivacy(PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Public => "PUBLIC",
        PlaylistPrivacy.Unlisted => "UNLISTED",
        _ => "PRIVATE"
    };

    private static bool TryParseMixContinuation(
        PlaylistItemsContinuation continuation,
        out PlaylistId playlistId,
        out VideoId? pivotVideoId,
        out int nextStartPosition)
    {
        playlistId = default;
        pivotVideoId = null;
        nextStartPosition = 1;

        if (!continuation.Token.StartsWith(MixContinuationPrefix, StringComparison.Ordinal))
            return false;

        if (string.IsNullOrWhiteSpace(continuation.PlaylistId) ||
            !PlaylistId.TryParse(continuation.PlaylistId, out playlistId))
            return false;

        var rest = continuation.Token[MixContinuationPrefix.Length..];
        var sep = rest.IndexOf(':');
        if (sep <= 0)
            return false;

        var vidStr = rest[..sep];
        var posStr = rest[(sep + 1)..];
        if (VideoId.TryParse(vidStr, out var vid))
            pivotVideoId = vid;
        if (int.TryParse(posStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPos) && parsedPos >= 1)
            nextStartPosition = parsedPos;

        return true;
    }

    private static JsonElement FindPlaylistPanel(JsonElement root)
    {
        var panel = root.GetPropertyOrDefault("contents")
            .GetPropertyOrDefault("twoColumnWatchNextResults")
            .GetPropertyOrDefault("playlist")
            .GetPropertyOrDefault("playlist");
        if (panel.ValueKind == JsonValueKind.Object)
            return panel;

        return root.GetPropertyOrDefault("playlistPanelRenderer");
    }

    internal static Playlist ParsePlaylistPanelMetadata(JsonElement panel, PlaylistId playlistId)
    {
        var title = panel.GetText("title");
        if (string.IsNullOrWhiteSpace(title))
            title = panel.GetText("titleText");
        if (string.IsNullOrWhiteSpace(title))
            title = "Mix";

        int? itemCount = panel.TryGetProperty("totalVideos", out var tv) && tv.ValueKind == JsonValueKind.Number && tv.TryGetInt32(out var tvInt)
            ? tvInt
            : (int?)InnerTubeElement.ParseCount(panel.GetText("totalVideosText"));

        var isInfinite = panel.TryGetProperty("isInfinite", out var inf) && inf.ValueKind == JsonValueKind.True;
        var isCourse = panel.TryGetProperty("isCourse", out var course) && course.ValueKind == JsonValueKind.True;

        ChannelSummary? author = null;
        var ownerText = panel.GetText("ownerName");
        if (string.IsNullOrWhiteSpace(ownerText))
            ownerText = panel.GetText("longBylineText");
        if (string.IsNullOrWhiteSpace(ownerText))
            ownerText = panel.GetText("shortBylineText");
        if (!string.IsNullOrWhiteSpace(ownerText))
        {
            var ownerBrowseId = panel.GetPropertyOrDefault("ownerName").FindBrowseId()
                                ?? panel.GetPropertyOrDefault("longBylineText").FindBrowseId();
            var hasChId = ChannelId.TryParse(ownerBrowseId, out var chId);
            var finalId = hasChId ? chId : new ChannelId("UC0000000000000000000000");
            var url = hasChId ? new Uri($"https://www.youtube.com/channel/{finalId}") : new Uri("https://www.youtube.com");
            author = new ChannelSummary(finalId, ownerText, null, url, [], false, null);
        }

        IReadOnlyList<Thumbnail> thumbnails = [];
        if (panel.TryGetProperty("contents", out var contents) && contents.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in contents.EnumerateArray())
            {
                if (entry.TryGetProperty("playlistPanelVideoRenderer", out var ppvr))
                {
                    thumbnails = ppvr.GetThumbnails("thumbnail");
                    if (thumbnails.Count > 0)
                        break;
                }
            }
        }

        var kind = isCourse ? PlaylistKind.Course : PlaylistKind.Mix;

        return new Playlist(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={playlistId}"),
            author,
            itemCount,
            thumbnails,
            null,
            null)
        {
            Kind = kind,
            IsInfinite = isInfinite
        };
    }

    internal static Page<PlaylistItem, PlaylistItemsContinuation> ParsePlaylistPanelItems(
        JsonElement panel,
        PlaylistId playlistId,
        VideoId? pivotVideoId,
        int startPosition)
    {
        var items = new List<PlaylistItem>();
        var isInfinite = panel.TryGetProperty("isInfinite", out var inf) && inf.ValueKind == JsonValueKind.True;
        var nextPos = startPosition;
        var skippedPivot = false;

        if (panel.TryGetProperty("contents", out var contents) && contents.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in contents.EnumerateArray())
            {
                if (!entry.TryGetProperty("playlistPanelVideoRenderer", out var ppvr))
                    continue;

                var summary = SearchHandler.ParseVideoSummary(ppvr);
                if (pivotVideoId is { } pivot && !skippedPivot && summary?.Id == pivot)
                {
                    skippedPivot = true;
                    continue;
                }

                var setVideoIdStr = ppvr.TryGetProperty("playlistSetVideoId", out var psvid) ? psvid.GetString() : null;
                PlaylistItemId? itemId = !string.IsNullOrEmpty(setVideoIdStr) && PlaylistItemId.TryParse(setVideoIdStr, out var parsedItemId)
                    ? parsedItemId
                    : null;

                var title = ppvr.GetText("title");
                var isUnplayable = ppvr.TryGetProperty("unplayableText", out _);
                var isAvailable = !isUnplayable && summary is not null;

                items.Add(new PlaylistItem(
                    itemId,
                    nextPos++,
                    summary,
                    string.IsNullOrEmpty(title) ? summary?.Title ?? "Video" : title,
                    isAvailable)
                {
                    PlaylistId = playlistId,
                    PlaybackProgress = summary?.PlaybackProgress,
                    UnavailableReason = isAvailable ? null : (string.IsNullOrEmpty(title) ? ppvr.GetText("unplayableText") : title)
                });
            }
        }

        PlaylistItemsContinuation? next = null;
        if (isInfinite && items.Count > 0 && items[^1].Video is { } lastVideo)
        {
            var token = $"{MixContinuationPrefix}{lastVideo.Id.Value}:{nextPos}";
            next = new PlaylistItemsContinuation(token, playlistId.Value);
        }

        return new Page<PlaylistItem, PlaylistItemsContinuation>(items, next);
    }

    private static int? InspectAlertsAndThrowIfFatal(JsonElement root, PlaylistId playlistId)
    {
        if (!root.TryGetProperty("alerts", out var alerts) || alerts.ValueKind != JsonValueKind.Array)
            return null;

        int? unavailableCount = null;
        foreach (var alert in alerts.EnumerateArray())
        {
            JsonElement renderer = default;
            if (alert.TryGetProperty("alertRenderer", out var ar))
                renderer = ar;
            else if (alert.TryGetProperty("alertWithButtonRenderer", out var awbr))
                renderer = awbr;
            else
                continue;

            var type = renderer.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            var text = renderer.GetText("text");
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (text.Contains("unavailable", StringComparison.OrdinalIgnoreCase) &&
                (text.Contains("hidden", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("video", StringComparison.OrdinalIgnoreCase)))
            {
                var parsed = (int?)InnerTubeElement.ParseCount(text);
                if (parsed is > 0)
                {
                    unavailableCount = parsed;
                    continue;
                }
            }

            if (text.Contains("does not exist", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("playlist was not found", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("isn't available", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("not available", StringComparison.OrdinalIgnoreCase))
                throw new ResourceNotFoundException($"Playlist '{playlistId.Value}' was not found: {text}");

            if (text.Contains("private", StringComparison.OrdinalIgnoreCase) &&
                type.Equals("ERROR", StringComparison.OrdinalIgnoreCase))
                throw new ResourceUnavailableException($"Playlist '{playlistId.Value}' is private or unavailable: {text}");

            if (type.Equals("ERROR", StringComparison.OrdinalIgnoreCase))
                throw new ResourceUnavailableException($"Playlist '{playlistId.Value}' is unavailable: {text}");
        }

        return unavailableCount;
    }

    internal static Playlist? ParsePlaylistDetails(
        JsonElement root,
        PlaylistId playlistId,
        int? unavailableItemCount = null,
        bool isAuthenticated = true)
    {
        var hasHeader = root.TryGetProperty("header", out var header) && header.ValueKind == JsonValueKind.Object;
        JsonElement sidebarItems = default;
        var hasSidebar = root.TryGetProperty("sidebar", out var sidebar) &&
                         sidebar.TryGetProperty("playlistSidebarRenderer", out var psr) &&
                         psr.TryGetProperty("items", out sidebarItems) &&
                         sidebarItems.ValueKind == JsonValueKind.Array &&
                         sidebarItems.GetArrayLength() > 0;
        JsonElement pmr = default;
        var hasMetadata = root.TryGetProperty("metadata", out var metadata) &&
                          metadata.TryGetProperty("playlistMetadataRenderer", out pmr) &&
                          pmr.ValueKind == JsonValueKind.Object;
        JsonElement mfdr = default;
        var hasMicroformat = root.TryGetProperty("microformat", out var microformat) &&
                             microformat.TryGetProperty("microformatDataRenderer", out mfdr) &&
                             mfdr.ValueKind == JsonValueKind.Object;

        if (!hasHeader && !hasSidebar && !hasMetadata && !hasMicroformat)
            return null;

        var title = string.Empty;
        string? description = null;
        ChannelSummary? author = null;
        int? itemCount = null;
        long? viewCount = null;
        string? lastUpdatedText = null;
        PlaylistPrivacy? privacy = null;
        var thumbnails = new List<Thumbnail>();
        var isEditable = false;
        var canReorder = false;
        var canDelete = false;
        bool? isSaved = null;
        var kindHints = new List<string>();

        if (hasHeader)
        {
            if (header.TryGetProperty("pageHeaderRenderer", out var phr))
            {
                title = phr.GetText("pageTitle");
                var vm = phr.GetPropertyOrDefault("content").GetPropertyOrDefault("pageHeaderViewModel");
                if (vm.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrEmpty(title))
                        title = vm.GetText("title");

                    var heroThumbs = vm.GetPropertyOrDefault("heroImage").GetThumbnails();
                    if (heroThumbs.Count > 0)
                        thumbnails.AddRange(heroThumbs);

                    var vmDesc = vm.GetPropertyOrDefault("description")
                        .GetPropertyOrDefault("descriptionPreviewViewModel")
                        .GetText("description");
                    if (!string.IsNullOrEmpty(vmDesc))
                        description = vmDesc;

                    ParsePageHeaderViewModelMetadata(vm, ref author, ref itemCount, ref viewCount, ref lastUpdatedText, ref privacy, kindHints);
                    isSaved ??= ParsePageHeaderViewModelSavedState(vm);
                }

                if (thumbnails.Count == 0)
                    thumbnails.AddRange(phr.GetThumbnails("contentImage"));
            }
            else if (header.TryGetProperty("playlistHeaderRenderer", out var plhr))
            {
                title = plhr.GetText("title");
                var bannerThumbs = plhr.GetThumbnails("playlistHeaderBanner");
                if (bannerThumbs.Count > 0)
                    thumbnails.AddRange(bannerThumbs);

                var descText = plhr.GetText("descriptionText");
                if (!string.IsNullOrEmpty(descText))
                    description = descText;

                privacy ??= SearchHandler.ParseSummaryPrivacy(plhr.GetText("privacy"));

                if (plhr.TryGetProperty("isEditable", out var ed) && ed.ValueKind == JsonValueKind.True)
                    isEditable = true;

                if (plhr.TryGetProperty("editableDetails", out var edDetails) &&
                    edDetails.TryGetProperty("canDelete", out var cd) && cd.ValueKind == JsonValueKind.True)
                    canDelete = true;

                if (plhr.TryGetProperty("saveButton", out var saveBtn) &&
                    saveBtn.TryGetProperty("toggleButtonRenderer", out var tbr) &&
                    tbr.TryGetProperty("isToggled", out var toggled) &&
                    toggled.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                    !IsSignInModalToggle(tbr))
                    isSaved = toggled.GetBoolean();

                var numVideosText = plhr.GetText("numVideosText");
                if (!string.IsNullOrEmpty(numVideosText))
                {
                    itemCount ??= (int?)InnerTubeElement.ParseCount(numVideosText);
                    kindHints.Add(numVideosText);
                }

                var viewCountText = plhr.GetText("viewCountText");
                if (!string.IsNullOrEmpty(viewCountText))
                    viewCount ??= ParsePlaylistViewCount(viewCountText);

                if (plhr.TryGetProperty("stats", out var plhrStats) && plhrStats.ValueKind == JsonValueKind.Array)
                    ParseStatArray(plhrStats, ref itemCount, ref viewCount, ref lastUpdatedText, kindHints);

                if (plhr.TryGetProperty("byline", out var bylines) && bylines.ValueKind == JsonValueKind.Array)
                {
                    foreach (var byline in bylines.EnumerateArray())
                    {
                        var bt = byline.GetPropertyOrDefault("playlistBylineRenderer").GetText("text");
                        if (!string.IsNullOrWhiteSpace(bt))
                            ApplyStatText(bt, ref itemCount, ref viewCount, ref lastUpdatedText, kindHints);
                    }
                }

                if (plhr.TryGetProperty("playlistBadges", out var badges) && badges.ValueKind == JsonValueKind.Array)
                {
                    foreach (var badge in badges.EnumerateArray())
                    {
                        var label = badge.GetPropertyOrDefault("metadataBadgeRenderer").GetText("label");
                        if (!string.IsNullOrWhiteSpace(label))
                            kindHints.Add(label);
                    }
                }

                if (plhr.TryGetProperty("ownerText", out var ownerTextEl))
                {
                    var ownerName = ownerTextEl.GetText();
                    if (!string.IsNullOrWhiteSpace(ownerName))
                    {
                        var channelIdStr = ownerTextEl.FindBrowseId() ?? plhr.GetPropertyOrDefault("ownerEndpoint").FindBrowseId();
                        var hasId = ChannelId.TryParse(channelIdStr, out var cid);
                        var finalId = hasId ? cid : new ChannelId("UC0000000000000000000000");
                        var handle = SearchHandler.ExtractHandleFromElement(ownerTextEl)
                                     ?? SearchHandler.ExtractHandleFromElement(plhr.GetPropertyOrDefault("ownerEndpoint"));
                        author = new ChannelSummary(
                            finalId,
                            ownerName,
                            handle,
                            new Uri($"https://www.youtube.com/channel/{finalId}"),
                            [],
                            plhr.IsVerified(),
                            null);
                    }
                }
            }
        }

        if (hasSidebar)
        {
            foreach (var item in sidebarItems.EnumerateArray())
            {
                if (item.TryGetProperty("playlistSidebarPrimaryInfoRenderer", out var primary))
                {
                    if (string.IsNullOrEmpty(title))
                        title = primary.GetText("title");

                    if (thumbnails.Count == 0)
                        thumbnails.AddRange(primary.GetThumbnails("thumbnailRenderer"));

                    if (string.IsNullOrEmpty(description))
                    {
                        var desc = primary.GetText("description");
                        if (!string.IsNullOrEmpty(desc))
                            description = desc;
                    }

                    privacy ??= SearchHandler.ParseSummaryPrivacy(primary.GetText("privacy"));

                    if (primary.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Array)
                        ParseStatArray(stats, ref itemCount, ref viewCount, ref lastUpdatedText, kindHints);

                    if (primary.TryGetProperty("badges", out var badges) && badges.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var badge in badges.EnumerateArray())
                        {
                            var label = badge.GetPropertyOrDefault("metadataBadgeRenderer").GetText("label");
                            if (!string.IsNullOrWhiteSpace(label))
                                kindHints.Add(label);
                        }
                    }
                }
                else if (item.TryGetProperty("playlistSidebarSecondaryInfoRenderer", out var secondary))
                {
                    if (!secondary.TryGetProperty("videoOwner", out var vo) ||
                        !vo.TryGetProperty("videoOwnerRenderer", out var vor))
                        continue;

                    var channelTitle = vor.GetText("title");
                    string? channelIdStr = null;
                    if (vor.TryGetProperty("navigationEndpoint", out var nav) &&
                        nav.TryGetProperty("browseEndpoint", out var be) &&
                        be.TryGetProperty("browseId", out var bid))
                        channelIdStr = bid.GetString();
                    channelIdStr ??= vor.FindBrowseId();
                    var channelId = ChannelId.TryParse(channelIdStr, out var cid)
                        ? cid
                        : new ChannelId("UC0000000000000000000000");
                    var channelThumbs = vor.GetThumbnails("thumbnail");
                    var handle = SearchHandler.ExtractHandleFromElement(vor);
                    var isVerified = vor.IsVerified();

                    if (author is null)
                    {
                        author = new ChannelSummary(
                            channelId,
                            channelTitle,
                            handle,
                            new Uri($"https://www.youtube.com/channel/{channelId}"),
                            channelThumbs,
                            isVerified,
                            null);
                    }
                    else
                    {
                        author = author with
                        {
                            Id = author.Id.Value == "UC0000000000000000000000" ? channelId : author.Id,
                            Handle = author.Handle ?? handle,
                            Thumbnails = author.Thumbnails.Count == 0 ? channelThumbs : author.Thumbnails,
                            IsVerified = author.IsVerified || isVerified
                        };
                    }
                }
            }
        }

        if (hasMetadata)
        {
            if (string.IsNullOrEmpty(title))
                title = pmr.GetText("title");
            if (string.IsNullOrEmpty(description))
            {
                var metaDesc = pmr.GetText("description");
                if (!string.IsNullOrEmpty(metaDesc))
                    description = metaDesc;
            }
        }

        if (hasMicroformat)
        {
            if (string.IsNullOrEmpty(title))
                title = mfdr.GetText("title");
            if (string.IsNullOrEmpty(description))
            {
                var mfDesc = mfdr.GetText("description");
                if (!string.IsNullOrEmpty(mfDesc))
                    description = mfDesc;
            }
            if (thumbnails.Count == 0)
                thumbnails.AddRange(mfdr.GetThumbnails("thumbnail"));
        }

        // Inspect playlistVideoListRenderer flags (isEditable / canReorder) and available sort/filter views
        InspectPlaylistListCapabilities(root, ref isEditable, ref canReorder);
        var views = ParsePlaylistViews(root, playlistId);

        if (string.IsNullOrEmpty(title))
            title = "Playlist";

        var kind = InferPlaylistKind(playlistId, string.Join(' ', kindHints), root);
        var canonicalId = NormalizeEditPlaylistId(playlistId);

        return new Playlist(
            playlistId,
            title,
            new Uri($"https://www.youtube.com/playlist?list={canonicalId}"),
            author,
            itemCount,
            thumbnails,
            string.IsNullOrEmpty(description) ? null : description,
            privacy)
        {
            Kind = kind,
            ViewCount = viewCount,
            LastUpdatedText = lastUpdatedText,
            IsEditable = isEditable,
            CanReorder = canReorder,
            CanDelete = canDelete,
            IsSaved = isAuthenticated ? isSaved : null,
            IsInfinite = kind == PlaylistKind.Mix,
            UnavailableItemCount = unavailableItemCount,
            Views = views
        };
    }

    private static void ParsePageHeaderViewModelMetadata(
        JsonElement vm,
        ref ChannelSummary? author,
        ref int? itemCount,
        ref long? viewCount,
        ref string? lastUpdatedText,
        ref PlaylistPrivacy? privacy,
        List<string> kindHints)
    {
        var rows = vm.GetPropertyOrDefault("metadata")
            .GetPropertyOrDefault("contentMetadataViewModel")
            .GetPropertyOrDefault("metadataRows");

        if (rows.ValueKind != JsonValueKind.Array)
            return;

        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("metadataParts", out var parts) || parts.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("avatarStack", out var avatarStack) &&
                    avatarStack.TryGetProperty("avatarStackViewModel", out var asvm))
                {
                    var authorText = asvm.GetPropertyOrDefault("text").GetText();
                    var browseId = asvm.FindBrowseId();
                    var handle = SearchHandler.ExtractHandleFromElement(asvm);
                    var avatars = asvm.GetPropertyOrDefault("avatars").GetThumbnails();

                    if (!string.IsNullOrWhiteSpace(authorText))
                    {
                        var hasId = ChannelId.TryParse(browseId, out var cid);
                        var finalId = hasId ? cid : new ChannelId("UC0000000000000000000000");
                        author = new ChannelSummary(
                            finalId,
                            authorText,
                            handle,
                            new Uri($"https://www.youtube.com/channel/{finalId}"),
                            avatars,
                            asvm.IsVerified(),
                            null);
                    }
                    continue;
                }

                var text = part.GetPropertyOrDefault("text").GetText();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var parsedPrivacy = SearchHandler.ParseSummaryPrivacy(text);
                if (parsedPrivacy.HasValue)
                {
                    privacy ??= parsedPrivacy;
                    continue;
                }

                ApplyStatText(text, ref itemCount, ref viewCount, ref lastUpdatedText, kindHints);
            }
        }
    }

    private static bool? ParsePageHeaderViewModelSavedState(JsonElement vm)
    {
        var actionRows = vm.GetPropertyOrDefault("actions")
            .GetPropertyOrDefault("flexibleActionsViewModel")
            .GetPropertyOrDefault("actionsRows");

        if (actionRows.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var row in actionRows.EnumerateArray())
        {
            if (!row.TryGetProperty("actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var action in actions.EnumerateArray())
            {
                if (!action.TryGetProperty("toggleButtonViewModel", out var tbvm))
                    continue;

                var defaultBtn = tbvm.GetPropertyOrDefault("defaultButtonViewModel").GetPropertyOrDefault("buttonViewModel");
                var iconName = defaultBtn.TryGetProperty("iconName", out var icon) ? icon.GetString() ?? "" : "";
                if (!iconName.Contains("PLAYLIST_ADD", StringComparison.OrdinalIgnoreCase) &&
                    !iconName.Contains("BOOKMARK", StringComparison.OrdinalIgnoreCase))
                    continue;

                // If clicking opens a sign-in modal, viewer is unauthenticated so saved state is unknown
                var onTap = defaultBtn.GetPropertyOrDefault("onTap").GetPropertyOrDefault("innertubeCommand");
                if (onTap.TryGetProperty("modalEndpoint", out _))
                    return null;

                if (tbvm.TryGetProperty("isToggled", out var isToggled) &&
                    isToggled.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    return isToggled.GetBoolean();
            }
        }

        return null;
    }

    private static bool IsSignInModalToggle(JsonElement toggleButtonRenderer) =>
        toggleButtonRenderer.TryGetProperty("defaultNavigationEndpoint", out var nav) &&
        nav.TryGetProperty("modalEndpoint", out _);

    private static void ParseStatArray(
        JsonElement stats,
        ref int? itemCount,
        ref long? viewCount,
        ref string? lastUpdatedText,
        List<string> kindHints)
    {
        foreach (var stat in stats.EnumerateArray())
        {
            var statText = stat.GetText();
            if (!string.IsNullOrWhiteSpace(statText))
                ApplyStatText(statText, ref itemCount, ref viewCount, ref lastUpdatedText, kindHints);
        }
    }

    private static void ApplyStatText(
        string text,
        ref int? itemCount,
        ref long? viewCount,
        ref string? lastUpdatedText,
        List<string> kindHints)
    {
        kindHints.Add(text);

        if (itemCount is null &&
            (text.Contains("video", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("episode", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("lesson", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("track", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("song", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("item", StringComparison.OrdinalIgnoreCase)))
        {
            itemCount = (int?)InnerTubeElement.ParseCount(text);
            return;
        }

        if (viewCount is null && text.Contains("view", StringComparison.OrdinalIgnoreCase))
        {
            viewCount = ParsePlaylistViewCount(text);
            return;
        }

        if (lastUpdatedText is null &&
            (text.StartsWith("Updated", StringComparison.OrdinalIgnoreCase) ||
             text.StartsWith("Last updated", StringComparison.OrdinalIgnoreCase)))
        {
            lastUpdatedText = text;
        }
    }

    private static long? ParsePlaylistViewCount(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (text.Trim().Equals("No views", StringComparison.OrdinalIgnoreCase))
            return 0;
        return InnerTubeElement.ParseCount(text);
    }

    private static void InspectPlaylistListCapabilities(JsonElement root, ref bool isEditable, ref bool canReorder)
    {
        if (TryFindProperty(root, "playlistVideoListRenderer", 12, out var pvlr) && pvlr.ValueKind == JsonValueKind.Object)
        {
            if (pvlr.TryGetProperty("isEditable", out var ed) && ed.ValueKind == JsonValueKind.True)
                isEditable = true;
            if (pvlr.TryGetProperty("canReorder", out var cr) && cr.ValueKind == JsonValueKind.True)
                canReorder = true;
        }
    }

    private static List<PlaylistView> ParsePlaylistViews(JsonElement root, PlaylistId playlistId)
    {
        var views = new List<PlaylistView>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (TryFindProperty(root, "chipBarViewModel", 12, out var chipBar) &&
            chipBar.TryGetProperty("chips", out var chips) &&
            chips.ValueKind == JsonValueKind.Array)
        {
            foreach (var chip in chips.EnumerateArray())
            {
                if (!chip.TryGetProperty("chipViewModel", out var cvm))
                    continue;

                var chipText = cvm.GetText("text");
                var isSelected = cvm.TryGetProperty("selected", out var sel) && sel.ValueKind == JsonValueKind.True;

                // Dropdown sort chip (e.g., Podcast "Creator provided" -> Latest / Oldest / Popular / Creator provided)
                var listItems = cvm.GetPropertyOrDefault("tapCommand")
                    .GetPropertyOrDefault("innertubeCommand")
                    .GetPropertyOrDefault("showSheetCommand")
                    .GetPropertyOrDefault("panelLoadingStrategy")
                    .GetPropertyOrDefault("inlineContent")
                    .GetPropertyOrDefault("sheetViewModel")
                    .GetPropertyOrDefault("content")
                    .GetPropertyOrDefault("listViewModel")
                    .GetPropertyOrDefault("listItems");

                if (listItems.ValueKind == JsonValueKind.Array)
                {
                    foreach (var listItem in listItems.EnumerateArray())
                    {
                        if (!listItem.TryGetProperty("listItemViewModel", out var livm))
                            continue;

                        var title = livm.GetPropertyOrDefault("title").GetText();
                        if (string.IsNullOrWhiteSpace(title) || !seen.Add(title))
                            continue;

                        var (browseParams, contToken) = ExtractViewTarget(livm);
                        var itemSelected = title.Equals(chipText, StringComparison.OrdinalIgnoreCase);
                        views.Add(new PlaylistView(
                            title,
                            itemSelected,
                            new PlaylistViewTarget(playlistId, browseParams, contToken)));
                    }
                    continue;
                }

                // Direct filter chip (e.g., Channel Uploads: All / Videos / Shorts)
                if (!string.IsNullOrWhiteSpace(chipText) && seen.Add(chipText))
                {
                    var (browseParams, contToken) = ExtractViewTarget(cvm);
                    views.Add(new PlaylistView(
                        chipText,
                        isSelected,
                        new PlaylistViewTarget(playlistId, browseParams, contToken)));
                }
            }
        }

        if (views.Count == 0 &&
            TryFindProperty(root, "sortFilterSubMenuRenderer", 12, out var sfsmr) &&
            sfsmr.TryGetProperty("subMenuItems", out var subItems) &&
            subItems.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in subItems.EnumerateArray())
            {
                var title = item.GetText("title");
                if (string.IsNullOrWhiteSpace(title) || !seen.Add(title))
                    continue;

                var isSelected = item.TryGetProperty("selected", out var sel) && sel.ValueKind == JsonValueKind.True;
                var (browseParams, contToken) = ExtractViewTarget(item);
                if (browseParams is not null || contToken is not null || isSelected)
                {
                    views.Add(new PlaylistView(
                        title,
                        isSelected,
                        new PlaylistViewTarget(playlistId, browseParams, contToken)));
                }
            }
        }

        return views;
    }

    private static (string? BrowseParams, string? ContinuationToken) ExtractViewTarget(JsonElement node)
    {
        string? browseParams = null;
        string? continuationToken = null;
        FindViewEndpoints(node, 0, ref browseParams, ref continuationToken);
        return (browseParams, continuationToken);
    }

    private static void FindViewEndpoints(
        JsonElement node,
        int depth,
        ref string? browseParams,
        ref string? continuationToken)
    {
        if (depth > 14 || (browseParams is not null && continuationToken is not null))
            return;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
                FindViewEndpoints(item, depth + 1, ref browseParams, ref continuationToken);
            return;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return;

        if (browseParams is null &&
            node.TryGetProperty("browseEndpoint", out var be) &&
            be.TryGetProperty("params", out var p) &&
            p.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(p.GetString()))
        {
            browseParams = p.GetString();
        }

        if (continuationToken is null)
        {
            var (tok, _) = node.ExtractContinuation();
            if (!string.IsNullOrWhiteSpace(tok))
                continuationToken = tok;
        }

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                FindViewEndpoints(prop.Value, depth + 1, ref browseParams, ref continuationToken);
        }
    }

    private static bool TryFindProperty(JsonElement node, string propertyName, int maxDepth, out JsonElement found)
    {
        found = default;
        if (maxDepth < 0)
            return false;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
                if (TryFindProperty(item, propertyName, maxDepth - 1, out found))
                    return true;
            return false;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return false;

        if (node.TryGetProperty(propertyName, out found))
            return true;

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array &&
                TryFindProperty(prop.Value, propertyName, maxDepth - 1, out found))
                return true;
        }

        return false;
    }

    internal static PlaylistKind InferPlaylistKind(PlaylistId playlistId, string? hints, JsonElement node)
    {
        var id = NormalizeEditPlaylistId(playlistId);
        if (id.Equals("WL", StringComparison.OrdinalIgnoreCase))
            return PlaylistKind.WatchLater;
        if (id.Equals("LL", StringComparison.OrdinalIgnoreCase))
            return PlaylistKind.LikedVideos;
        if (id.StartsWith("RD", StringComparison.OrdinalIgnoreCase))
            return PlaylistKind.Mix;
        if (id.StartsWith("UU", StringComparison.OrdinalIgnoreCase))
            return PlaylistKind.ChannelUploads;
        if (id.StartsWith("OLAK5uy_", StringComparison.OrdinalIgnoreCase))
            return PlaylistKind.Album;

        if (!string.IsNullOrWhiteSpace(hints))
        {
            if (hints.Contains("Course", StringComparison.OrdinalIgnoreCase) ||
                hints.Contains("lesson", StringComparison.OrdinalIgnoreCase))
                return PlaylistKind.Course;
            if (hints.Contains("Podcast", StringComparison.OrdinalIgnoreCase) ||
                hints.Contains("episode", StringComparison.OrdinalIgnoreCase))
                return PlaylistKind.Podcast;
            if (hints.Contains("Album", StringComparison.OrdinalIgnoreCase))
                return PlaylistKind.Album;
        }

        if (node.ValueKind == JsonValueKind.Object &&
            node.TryGetProperty("contentType", out var ct) &&
            ct.ValueKind == JsonValueKind.String)
        {
            var ctStr = ct.GetString() ?? "";
            if (ctStr.Contains("PODCAST", StringComparison.OrdinalIgnoreCase))
                return PlaylistKind.Podcast;
            if (ctStr.Contains("COURSE", StringComparison.OrdinalIgnoreCase))
                return PlaylistKind.Course;
        }

        return PlaylistKind.Standard;
    }

    private static List<AddedPlaylistItem> ParseAddedPlaylistItems(JsonElement root)
    {
        if (!root.TryGetProperty("playlistEditResults", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var added = new List<AddedPlaylistItem>();
        foreach (var entry in results.EnumerateArray())
        {
            if (!entry.TryGetProperty("playlistEditVideoAddedResultData", out var data) ||
                data.ValueKind != JsonValueKind.Object)
                continue;

            var videoIdStr = data.TryGetProperty("videoId", out var vid) ? vid.GetString() : null;
            if (string.IsNullOrWhiteSpace(videoIdStr) || !VideoId.TryParse(videoIdStr, out var videoId))
                continue;

            var setVideoIdStr = data.TryGetProperty("setVideoId", out var svid) ? svid.GetString() : null;
            PlaylistItemId? itemId = !string.IsNullOrWhiteSpace(setVideoIdStr) &&
                                     PlaylistItemId.TryParse(setVideoIdStr, out var parsedItemId)
                ? parsedItemId
                : null;

            added.Add(new AddedPlaylistItem(videoId, itemId));
        }

        return added;
    }

    internal static IReadOnlyList<PlaylistMembership> ParsePlaylistMemberships(JsonElement root)
    {
        var results = new List<PlaylistMembership>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        CollectPlaylistMemberships(root, results, seen, 0);
        return results;
    }

    private static void CollectPlaylistMemberships(
        JsonElement node,
        List<PlaylistMembership> results,
        HashSet<string> seen,
        int depth)
    {
        if (depth > 14)
            return;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
                CollectPlaylistMemberships(item, results, seen, depth + 1);
            return;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return;

        if (node.TryGetProperty("playlistAddToOptionRenderer", out var option) &&
            option.ValueKind == JsonValueKind.Object)
        {
            var pidStr = option.TryGetProperty("playlistId", out var pidEl) ? pidEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(pidStr) && PlaylistId.TryParse(pidStr, out var playlistId) &&
                seen.Add(playlistId.Value))
            {
                var title = option.GetText("title");
                if (string.IsNullOrWhiteSpace(title))
                    title = playlistId.Value;

                var privacy = ParseOptionPrivacy(option);
                var status = ParseMembershipStatus(option);
                results.Add(new PlaylistMembership(playlistId, title, privacy, status));
            }
            return;
        }

        foreach (var prop in node.EnumerateObject())
        {
            if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                CollectPlaylistMemberships(prop.Value, results, seen, depth + 1);
        }
    }

    private static PlaylistPrivacy? ParseOptionPrivacy(JsonElement option)
    {
        var direct = SearchHandler.ParseSummaryPrivacy(option.GetText("privacy"));
        if (direct.HasValue)
            return direct;

        var iconType = option.GetPropertyOrDefault("privacyIcon").TryGetProperty("iconType", out var it)
            ? it.GetString() ?? ""
            : "";

        if (iconType.Contains("PUBLIC", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Public;
        if (iconType.Contains("UNLISTED", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Unlisted;
        if (iconType.Contains("PRIVATE", StringComparison.OrdinalIgnoreCase))
            return PlaylistPrivacy.Private;

        return null;
    }

    private static PlaylistMembershipStatus ParseMembershipStatus(JsonElement option)
    {
        if (!option.TryGetProperty("containsSelectedVideos", out var csv))
            return PlaylistMembershipStatus.None;

        if (csv.ValueKind == JsonValueKind.True)
            return PlaylistMembershipStatus.All;
        if (csv.ValueKind == JsonValueKind.False)
            return PlaylistMembershipStatus.None;

        var str = csv.GetString() ?? "";
        if (str.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            return PlaylistMembershipStatus.All;
        if (str.Equals("SOME", StringComparison.OrdinalIgnoreCase))
            return PlaylistMembershipStatus.Some;

        return PlaylistMembershipStatus.None;
    }

    private static void ValidateEditPlaylistAcknowledgement(JsonElement root, string operation, string playlistId)
    {
        var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
        if (status != null)
        {
            if (!status.Equals("STATUS_SUCCEEDED", StringComparison.OrdinalIgnoreCase))
                throw new YouTubeRequestException(
                    $"Failed to perform '{operation}' on playlist '{playlistId}': status '{status}'.", operation);
            return;
        }

        if (root.TryGetProperty("commandProcessed", out var cp) && cp.ValueKind == JsonValueKind.True) return;

        if (root.TryGetProperty("success", out var succ) && succ.ValueKind == JsonValueKind.True) return;

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
            actions.GetArrayLength() > 0) return;

        if (root.TryGetProperty("playlistEditResults", out var results) && results.ValueKind == JsonValueKind.Array &&
            results.GetArrayLength() > 0) return;

        throw new YouTubeProtocolException(
            $"YouTube returned an ambiguous or unacknowledged response for '{operation}' on playlist '{playlistId}'.");
    }

    private static void ValidatePlaylistSaveAcknowledgement(JsonElement root, string operation, string playlistId)
    {
        if (root.TryGetProperty("error", out var error))
        {
            var msg = error.GetText("message");
            throw new YouTubeRequestException(
                $"Failed to perform '{operation}' on playlist '{playlistId}': {(string.IsNullOrWhiteSpace(msg) ? "YouTube returned an error." : msg)}",
                operation);
        }

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
            actions.GetArrayLength() > 0) return;

        if (root.TryGetProperty("responseContext", out _)) return;

        throw new YouTubeProtocolException(
            $"YouTube returned an ambiguous or unacknowledged response for '{operation}' on playlist '{playlistId}'.");
    }

    private static void ValidateDeletePlaylistAcknowledgement(JsonElement root, string playlistId)
    {
        var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
        if (status != null)
        {
            if (!status.Equals("STATUS_SUCCEEDED", StringComparison.OrdinalIgnoreCase))
                throw new YouTubeRequestException($"Failed to delete playlist '{playlistId}': status '{status}'.",
                    "playlist.delete");
            return;
        }

        if (root.TryGetProperty("commandProcessed", out var cp) && cp.ValueKind == JsonValueKind.True) return;

        if (root.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array &&
            actions.GetArrayLength() > 0) return;

        if (root.TryGetProperty("responseContext", out _)) return;

        throw new YouTubeProtocolException(
            $"YouTube returned an ambiguous or unacknowledged response for playlist.delete on playlist '{playlistId}'.");
    }

    internal static Page<PlaylistItem, PlaylistItemsContinuation> ParsePlaylistItemsResponse(
        JsonElement root,
        PlaylistId? playlistId,
        int startPosition = 1)
    {
        var items = new List<PlaylistItem>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectPlaylistItems(root, items, playlistId, startPosition, ref continuationToken, ref trackingParams);

        PlaylistItemsContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new PlaylistItemsContinuation(continuationToken, playlistId?.Value, trackingParams);

        return new Page<PlaylistItem, PlaylistItemsContinuation>(items, next);
    }

    private static Page<PlaylistSummary, OwnedPlaylistsContinuation> ParseOwnedPlaylistsResponse(
        JsonElement root,
        string? profileId)
    {
        var items = new List<PlaylistSummary>();
        string? continuationToken = null;
        string? trackingParams = null;

        CollectOwnedPlaylists(root, items, ref continuationToken, ref trackingParams);

        OwnedPlaylistsContinuation? next = null;
        if (!string.IsNullOrEmpty(continuationToken))
            next = new OwnedPlaylistsContinuation(continuationToken, profileId, trackingParams);

        return new Page<PlaylistSummary, OwnedPlaylistsContinuation>(items, next);
    }

    private static void CollectPlaylistItems(
        JsonElement element,
        List<PlaylistItem> items,
        PlaylistId? playlistId,
        int startPosition,
        ref string? continuationToken,
        ref string? trackingParams)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectPlaylistItems(item, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok))
        {
            if (string.IsNullOrEmpty(continuationToken))
            {
                continuationToken = tok;
                trackingParams = trk;
            }
            return;
        }

        if (element.TryGetProperty("playlistVideoRenderer", out var pvr))
        {
            items.Add(ParsePlaylistItem(pvr, playlistId, startPosition + items.Count));
            return;
        }

        if (element.TryGetProperty("lockupViewModel", out var lockup))
        {
            items.Add(ParseLockupPlaylistItem(lockup, playlistId, startPosition + items.Count));
            return;
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectPlaylistItems(contents, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("items", out var listItems))
            CollectPlaylistItems(listItems, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("playlistVideoListRenderer", out var pvlr))
            CollectPlaylistItems(pvlr, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr))
            CollectPlaylistItems(tcbrr, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabs", out var tabs))
            CollectPlaylistItems(tabs, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectPlaylistItems(tc, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectPlaylistItems(slr, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
            CollectPlaylistItems(isr, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("onResponseReceivedActions", out var actions))
            CollectPlaylistItems(actions, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectPlaylistItems(acia, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("reloadContinuationItemsCommand", out var rcic))
            CollectPlaylistItems(rcic, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectPlaylistItems(ci, items, playlistId, startPosition, ref continuationToken, ref trackingParams);
    }

    private static PlaylistItem ParsePlaylistItem(JsonElement pvr, PlaylistId? playlistId, int fallbackPosition)
    {
        var videoIdStr = pvr.TryGetProperty("videoId", out var vid) ? vid.GetString() : null;
        var setVideoIdStr = pvr.TryGetProperty("setVideoId", out var svid) ? svid.GetString() : null;
        PlaylistItemId? itemId =
            !string.IsNullOrEmpty(setVideoIdStr) && PlaylistItemId.TryParse(setVideoIdStr, out var pid) ? pid : null;

        var indexText = pvr.GetText("index");
        var position = int.TryParse(indexText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPos) && parsedPos >= 1
            ? parsedPos
            : fallbackPosition;

        var title = pvr.GetText("title");
        var hasPlayableFlag = pvr.TryGetProperty("isPlayable", out var ip) &&
                              ip.ValueKind is JsonValueKind.True or JsonValueKind.False;
        var isPlayableFlag = hasPlayableFlag && ip.GetBoolean();

        VideoSummary? videoSummary = null;
        VideoPlaybackProgress? playbackProgress = null;
        if (!string.IsNullOrEmpty(videoIdStr) && VideoId.TryParse(videoIdStr, out _))
        {
            var summary = SearchHandler.ParseVideoSummary(pvr);
            if (summary != null)
            {
                videoSummary = summary;
                playbackProgress = summary.PlaybackProgress;
            }
        }

        var isAvailable = hasPlayableFlag ? isPlayableFlag : videoSummary is not null;
        var displayTitle = string.IsNullOrEmpty(title) ? videoSummary?.Title ?? "Video" : title;

        return new PlaylistItem(
            itemId,
            position,
            videoSummary,
            displayTitle,
            isAvailable)
        {
            PlaylistId = playlistId,
            PlaybackProgress = playbackProgress,
            UnavailableReason = isAvailable ? null : displayTitle
        };
    }

    private static PlaylistItem ParseLockupPlaylistItem(JsonElement lockup, PlaylistId? playlistId, int fallbackPosition)
    {
        var contentId = lockup.TryGetProperty("contentId", out var cid) ? cid.GetString() : null;
        var metadata = lockup.GetPropertyOrDefault("metadata").GetPropertyOrDefault("lockupMetadataViewModel");
        var title = metadata.GetPropertyOrDefault("title").GetText();

        // Extract 0-based watchEndpoint.index -> 1-based position when present
        var watchEndpoint = lockup.GetPropertyOrDefault("rendererContext")
            .GetPropertyOrDefault("commandContext")
            .GetPropertyOrDefault("onTap")
            .GetPropertyOrDefault("innertubeCommand")
            .GetPropertyOrDefault("watchEndpoint");

        var position = watchEndpoint.TryGetProperty("index", out var indexEl) &&
                       indexEl.ValueKind == JsonValueKind.Number &&
                       indexEl.TryGetInt32(out var zeroBasedIndex) &&
                       zeroBasedIndex >= 0
            ? zeroBasedIndex + 1
            : fallbackPosition;

        // Extract setVideoId from menu actions if present (owned playlists rendered via lockupViewModel)
        var setVideoIdStr = FindSetVideoId(lockup, 0);
        PlaylistItemId? itemId = !string.IsNullOrEmpty(setVideoIdStr) && PlaylistItemId.TryParse(setVideoIdStr, out var pid)
            ? pid
            : null;

        VideoSummary? videoSummary = null;
        VideoPlaybackProgress? playbackProgress = null;
        if (!string.IsNullOrEmpty(contentId) && VideoId.TryParse(contentId, out _))
        {
            var res = SearchHandler.ParseLockupViewModel(lockup);
            if (res is VideoSearchResult vsr)
            {
                videoSummary = vsr.Video;
                playbackProgress = vsr.PlaybackProgress;
            }
        }

        var isAvailable = videoSummary is not null;
        var displayTitle = string.IsNullOrEmpty(title) ? videoSummary?.Title ?? "Video" : title;

        return new PlaylistItem(
            itemId,
            position,
            videoSummary,
            displayTitle,
            isAvailable)
        {
            PlaylistId = playlistId,
            PlaybackProgress = playbackProgress,
            UnavailableReason = isAvailable ? null : displayTitle
        };
    }

    private static string? FindSetVideoId(JsonElement node, int depth)
    {
        if (depth > 14)
            return null;

        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in node.EnumerateArray())
            {
                var found = FindSetVideoId(item, depth + 1);
                if (!string.IsNullOrEmpty(found))
                    return found;
            }
            return null;
        }

        if (node.ValueKind != JsonValueKind.Object)
            return null;

        if (node.TryGetProperty("setVideoId", out var svid) &&
            svid.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(svid.GetString()))
            return svid.GetString();

        foreach (var propName in SetVideoIdTraversalProperties)
        {
            if (node.TryGetProperty(propName, out var child))
            {
                var found = FindSetVideoId(child, depth + 1);
                if (!string.IsNullOrEmpty(found))
                    return found;
            }
        }

        return null;
    }

    private static readonly string[] SetVideoIdTraversalProperties =
    [
        "metadata",
        "lockupMetadataViewModel",
        "menuButton",
        "buttonViewModel",
        "onTap",
        "innertubeCommand",
        "showSheetCommand",
        "panelLoadingStrategy",
        "inlineContent",
        "sheetViewModel",
        "content",
        "listViewModel",
        "listItems",
        "listItemViewModel",
        "rendererContext",
        "commandContext",
        "playlistEditEndpoint",
        "actions"
    ];

    private static void CollectOwnedPlaylists(
        JsonElement element,
        List<PlaylistSummary> items,
        ref string? continuationToken,
        ref string? trackingParams)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectOwnedPlaylists(item, items, ref continuationToken, ref trackingParams);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        var (tok, trk) = element.ExtractContinuation();
        if (!string.IsNullOrEmpty(tok))
        {
            if (string.IsNullOrEmpty(continuationToken))
            {
                continuationToken = tok;
                trackingParams = trk;
            }
            return;
        }

        if (element.TryGetProperty("gridPlaylistRenderer", out var gpr))
        {
            var summary = SearchHandler.ParsePlaylistSummary(gpr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("playlistRenderer", out var pr))
        {
            var summary = SearchHandler.ParsePlaylistSummary(pr);
            if (summary != null)
                items.Add(summary);
            return;
        }

        if (element.TryGetProperty("lockupViewModel", out var lockup))
        {
            var res = SearchHandler.ParseLockupViewModel(lockup);
            if (res is PlaylistSearchResult psr)
                items.Add(psr.Playlist);
            return;
        }

        if (element.TryGetProperty("contents", out var contents))
            CollectOwnedPlaylists(contents, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("items", out var listItems))
            CollectOwnedPlaylists(listItems, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richItemRenderer", out var rir) && rir.TryGetProperty("content", out var rc))
            CollectOwnedPlaylists(rc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("twoColumnBrowseResultsRenderer", out var tcbrr))
            CollectOwnedPlaylists(tcbrr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabs", out var tabs))
            CollectOwnedPlaylists(tabs, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("tabRenderer", out var tr) && tr.TryGetProperty("content", out var tc))
            CollectOwnedPlaylists(tc, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("richGridRenderer", out var rgr))
            CollectOwnedPlaylists(rgr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("sectionListRenderer", out var slr))
            CollectOwnedPlaylists(slr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("itemSectionRenderer", out var isr))
            CollectOwnedPlaylists(isr, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("onResponseReceivedActions", out var actions))
            CollectOwnedPlaylists(actions, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("appendContinuationItemsAction", out var acia))
            CollectOwnedPlaylists(acia, items, ref continuationToken, ref trackingParams);
        if (element.TryGetProperty("continuationItems", out var ci))
            CollectOwnedPlaylists(ci, items, ref continuationToken, ref trackingParams);
    }
}
