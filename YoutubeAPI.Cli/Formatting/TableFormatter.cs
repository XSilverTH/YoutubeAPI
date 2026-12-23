using System.Globalization;
using System.Text;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Cli.Formatting;

public static class TableFormatter
{
    private static void RenderTable(string[] headers, List<IReadOnlyList<string>> rows, TextWriter writer)
    {
        if (headers.Length == 0) return;
        var terminalWidth = Console.IsOutputRedirected ? 120 : Math.Clamp(Console.WindowWidth, 60, 180);
        var widths = headers.Select(header => header.Length).ToArray();
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            for (var column = 0; column < Math.Min(headers.Length, rows[rowIndex].Count); column++)
                widths[column] = Math.Max(widths[column], rows[rowIndex][column].Length);
        var excess = Math.Max(0, widths.Sum() + (headers.Length - 1) * 2 - terminalWidth);
        for (var i = headers.Length - 1; excess > 0 && i > 0; i--)
        {
            var shrink = Math.Min(excess, Math.Max(0, widths[i] - Math.Max(12, headers[i].Length)));
            widths[i] -= shrink;
            excess -= shrink;
        }
        var sb = new StringBuilder();
        void WriteRow(IReadOnlyList<string> row)
        {
            sb.Clear();
            for (var i = 0; i < headers.Length; i++)
            {
                if (i > 0) sb.Append("  ");
                var cell = Truncate(Safe(i < row.Count ? row[i] : string.Empty), widths[i]);
                sb.Append(cell);
                if (i < headers.Length - 1) sb.Append(' ', Math.Max(0, widths[i] - cell.Length));
            }
            writer.WriteLine(sb.ToString());
        }
        WriteRow(headers);
        sb.Clear();
        for (var i = 0; i < headers.Length; i++) { if (i > 0) sb.Append("  "); sb.Append('-', widths[i]); }
        writer.WriteLine(sb.ToString());
        foreach (var row in rows) WriteRow(row);
    }

    private static string Truncate(string value, int width) =>
        value.Length <= width ? value : value[..Math.Max(0, width - 3)] + "...";
    private static string Safe(string? value) => SanitizeText(value ?? "-");
    private static void RenderContinuation(string? next, TextWriter writer)
    {
        if (string.IsNullOrEmpty(next)) return;
        writer.WriteLine();
        writer.WriteLine($"More results available. Continue with --continuation \"{Safe(next)}\"");
    }
    private static void RenderCommentBlock(Comment comment, int? replies, TextWriter writer)
    {
        writer.WriteLine($"{Safe(comment.Author.Name)}  ·  {Safe(comment.PublishedText)}  ·  {comment.LikeCount?.ToString(CultureInfo.InvariantCulture) ?? "0"} likes");
        var badges = new List<string>();
        if (comment.IsPinned) badges.Add("pinned");
        if (comment.IsHearted) badges.Add("hearted");
        if (comment.IsEdited) badges.Add("edited");
        if (badges.Count > 0) writer.WriteLine($"Badges: {string.Join(", ", badges)}");
        writer.WriteLine($"ID: {Safe(comment.Id.Value)}");
        if (replies is not null) writer.WriteLine($"Replies: {replies}");
        writer.WriteLine(SanitizeText(comment.Text));
        writer.WriteLine();
    }


    public static void RenderStreamManifest(StreamManifest manifest, TextWriter writer)
    {
        writer.WriteLine($"Streams ({(manifest.IsLive ? "live" : FormatDuration(manifest.Duration))})");
        if (manifest.ClientProfile is { } profile)
            writer.WriteLine($"Client profile: {Safe(profile)}{(manifest.UsedExperimentalFastStartup ? " (experimental fast startup)" : "")}");
        var headers = new[] { "Kind", "Quality", "Container", "Codec", "Bitrate", "Itag" };
        var rows = new List<IReadOnlyList<string>>();
        foreach (var stream in manifest.MuxedStreams) rows.Add(["muxed", stream.QualityLabel ?? "-", stream.Container, stream.Codecs ?? "-", $"{stream.Bitrate / 1000} kbps", stream.Itag.ToString(CultureInfo.InvariantCulture)]);
        foreach (var stream in manifest.VideoOnlyStreams) rows.Add(["video", stream.QualityLabel ?? "-", stream.Container, stream.VideoCodec ?? "-", $"{stream.Bitrate / 1000} kbps", stream.Itag.ToString(CultureInfo.InvariantCulture)]);
        foreach (var stream in manifest.AudioOnlyStreams) rows.Add(["audio", stream.AudioQuality ?? stream.AudioLanguage ?? "-", stream.Container, stream.AudioCodec ?? "-", $"{stream.Bitrate / 1000} kbps", stream.Itag.ToString(CultureInfo.InvariantCulture)]);
        RenderTable(headers, rows, writer);
        foreach (var stream in manifest.MuxedStreams) writer.WriteLine($"URL (itag {stream.Itag}): {Safe(stream.Url)}");
        foreach (var stream in manifest.VideoOnlyStreams) writer.WriteLine($"URL (itag {stream.Itag}): {Safe(stream.Url)}");
        foreach (var stream in manifest.AudioOnlyStreams) writer.WriteLine($"URL (itag {stream.Itag}): {Safe(stream.Url)}");
        if (manifest.ClosedCaptions.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine("Captions:");
            foreach (var caption in manifest.ClosedCaptions)
            {
                writer.WriteLine($"  {Safe(caption.LanguageCode)}  {Safe(caption.DisplayName)}{(caption.IsAutoGenerated ? " (auto-generated)" : "")}");
                writer.WriteLine($"  URL ({Safe(caption.LanguageCode)}): {Safe(caption.Url)}");
            }
        }
        if (manifest.ExpiresAt is not null) writer.WriteLine($"URLs expire: {manifest.ExpiresAt.Value:O}");
        if (!string.IsNullOrEmpty(manifest.HlsManifestUrl)) writer.WriteLine($"HLS: {Safe(manifest.HlsManifestUrl)}");
        if (!string.IsNullOrEmpty(manifest.DashManifestUrl)) writer.WriteLine($"DASH: {Safe(manifest.DashManifestUrl)}");
    }

    public static void RenderPlaybackProgress(VideoProgressResult result, TextWriter writer)
    {
        writer.WriteLine($"Video ID: {Safe(result.VideoId.Value)}");
        if (result.Progress is null)
        {
            writer.WriteLine("No playback progress available.");
            return;
        }
        writer.WriteLine($"Watched: {result.Progress.WatchedPercentage?.ToString("0.#", CultureInfo.InvariantCulture) + "%" ?? "Unavailable"}");
        writer.WriteLine($"Resume position: {(result.Progress.ResumePosition is { } position ? FormatDuration(position) : "Unavailable")}");
        writer.WriteLine($"Completed: {(result.Progress.IsCompleted ? "Yes" : "No")}");
    }

    public static void RenderSearchResults(IReadOnlyList<SearchResult> items, string? next, TextWriter writer)
    {
        var headers = new[] { "Type", "ID", "Title / Name", "Author / Handle", "Details" };
        var rows = new List<IReadOnlyList<string>>();

        foreach (var item in items)
            switch (item)
            {
                case VideoSearchResult videoResult:
                    var v = videoResult.Video;
                    var details = v.LiveState == LiveBroadcastState.Live
                        ? $"LIVE{(v.ConcurrentViewers is { } watching ? $", {watching.ToString(CultureInfo.InvariantCulture)} watching" : "")}"
                        : v.LiveState == LiveBroadcastState.Upcoming
                            ? $"UPCOMING{(v.ScheduledStartTime is { } sched ? $" ({sched:u})" : "")}"
                            : $"Duration: {FormatDuration(v.Duration)}, Views: {v.Statistics.ViewCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}";
                    rows.Add([
                        v.LiveState == LiveBroadcastState.Live ? "live" : "video",
                        v.Id.Value,
                        v.Title,
                        v.Channel.Title,
                        details
                    ]);
                    break;
                case ChannelSearchResult channelResult:
                    var c = channelResult.Channel;
                    rows.Add([
                        "channel",
                        c.Id.Value,
                        c.Title,
                        c.Handle ?? "-",
                        $"Subscribers: {c.SubscriberCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
                    ]);
                    break;
                case PlaylistSearchResult playlistResult:
                    var p = playlistResult.Playlist;
                    rows.Add([
                        "playlist",
                        p.Id.Value,
                        p.Title,
                        p.Author?.Title ?? "-",
                        $"Items: {p.ItemCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
                    ]);
                    break;
            }

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderVideos(IReadOnlyList<VideoSummary> items, string? next, TextWriter writer)
    {
        var headers = new[] { "ID", "Title", "Channel", "Duration", "Views", "Published" };
        var rows = items.Select(v => (IReadOnlyList<string>)
        [
            v.Id.Value,
            v.Title,
            v.Channel.Title,
            v.LiveState == LiveBroadcastState.Live ? "LIVE"
                : v.LiveState == LiveBroadcastState.Upcoming ? "UPCOMING"
                : FormatDuration(v.Duration),
            v.LiveState == LiveBroadcastState.Live && v.ConcurrentViewers is { } watching
                ? $"{watching.ToString(CultureInfo.InvariantCulture)} watching"
                : v.Statistics.ViewCount?.ToString(CultureInfo.InvariantCulture) ?? "-",
            v.PublishedText ?? (v.ScheduledStartTime is { } sched ? sched.ToString("u", CultureInfo.InvariantCulture) : "-")
        ]).ToList();

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderPlaylists(IReadOnlyList<PlaylistSummary> items, string? next, TextWriter writer)
    {
        var headers = new[] { "ID", "Title", "Kind", "Author", "Items", "Privacy" };
        var rows = items.Select(p => (IReadOnlyList<string>)
            [
                p.Id.Value,
                p.Title,
                p.Kind.ToString(),
                p.Author?.Title ?? "-",
                p.ItemCount?.ToString(CultureInfo.InvariantCulture) ?? "-",
                p.Privacy?.ToString() ?? "-"
            ])
            .ToList();

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderPlaylistItems(IReadOnlyList<PlaylistItem> items, string? next, TextWriter writer)
    {
        var headers = new[] { "Pos", "Item ID", "Video ID", "Title", "Duration", "Available" };
        var rows = items.Select(item => (IReadOnlyList<string>)
        [
            item.Position?.ToString(CultureInfo.InvariantCulture) ?? "-",
            item.Id?.Value ?? "-",
            item.Video?.Id.Value ?? "-",
            item.DisplayTitle,
            FormatDuration(item.Video?.Duration),
            item.IsAvailable ? "Yes" : "No"
        ]).ToList();

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderPlaylistMemberships(IReadOnlyList<PlaylistMembership> memberships, TextWriter writer)
    {
        var headers = new[] { "ID", "Title", "Privacy", "Status" };
        var rows = memberships.Select(m => (IReadOnlyList<string>)
        [
            m.PlaylistId.Value,
            m.Title,
            m.Privacy?.ToString() ?? "-",
            m.Status.ToString()
        ]).ToList();

        RenderTable(headers, rows, writer);
    }

    public static void RenderCommentThreads(IReadOnlyList<CommentThread> items, string? next, TextWriter writer)
    {
        foreach (var thread in items) RenderCommentBlock(thread.TopLevelComment, thread.ReplyCount ?? thread.Replies.Count, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderComments(IReadOnlyList<Comment> items, string? next, TextWriter writer)
    {
        foreach (var comment in items) RenderCommentBlock(comment, null, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderFeedItems(IReadOnlyList<FeedItem> items, string? next, TextWriter writer)
    {
        var headers = new[] { "Type", "ID", "Title", "Channel / Author", "Details" };
        var rows = new List<IReadOnlyList<string>>();

        foreach (var item in items)
            switch (item)
            {
                case VideoFeedItem videoItem:
                    var v = videoItem.Video;
                    rows.Add([
                        "video",
                        v.Id.Value,
                        v.Title,
                        v.Channel.Title,
                        $"Duration: {FormatDuration(v.Duration)}, Views: {v.Statistics.ViewCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
                    ]);
                    break;
                case ChannelFeedItem channelItem:
                    var c = channelItem.Channel;
                    rows.Add([
                        "channel",
                        c.Id.Value,
                        c.Title,
                        c.Handle ?? "-",
                        $"Subscribers: {c.SubscriberCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
                    ]);
                    break;
                case PlaylistFeedItem playlistItem:
                    var p = playlistItem.Playlist;
                    rows.Add([
                        "playlist",
                        p.Id.Value,
                        p.Title,
                        p.Author?.Title ?? "-",
                        $"Items: {p.ItemCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}"
                    ]);
                    break;
                case PostFeedItem postItem:
                    var post = postItem.Post;
                    rows.Add([
                        "post",
                        post.Id.Value,
                        SingleLinePreview(post.Text),
                        post.Author.Title,
                        FormatPostDetails(post)
                    ]);
                    break;
            }

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderChannels(IReadOnlyList<ChannelSummary> items, string? next, TextWriter writer)
    {
        var headers = new[] { "ID", "Title", "Handle", "Subscribers", "Verified" };
        var rows = items.Select(c => (IReadOnlyList<string>)
        [
            c.Id.Value, c.Title, c.Handle ?? "-", c.SubscriberCount?.ToString(CultureInfo.InvariantCulture) ?? "-",
            c.IsVerified ? "Yes" : "No"
        ]).ToList();

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderHistoryEntries(IReadOnlyList<HistoryEntry> items, string? next, TextWriter writer)
    {
        var headers = new[] { "Entry ID", "Type", "Title", "Channel / Author" };
        var rows = new List<IReadOnlyList<string>>();

        foreach (var entry in items)
        {
            var (type, title, author) = entry.Item switch
            {
                VideoFeedItem vf => ("video", vf.Video.Title, vf.Video.Channel.Title),
                ChannelFeedItem cf => ("channel", cf.Channel.Title, cf.Channel.Handle ?? cf.Channel.Title),
                PlaylistFeedItem pf => ("playlist", pf.Playlist.Title, pf.Playlist.Author?.Title ?? "-"),
                PostFeedItem postf => ("post", SingleLinePreview(postf.Post.Text), postf.Post.Author.Title),
                _ => ("unknown", "-", "-")
            };

            rows.Add([entry.Id.Value, type, title, author]);
        }

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderNotifications(IReadOnlyList<Notification> items, string? next, TextWriter writer)
    {
        var headers = new[] { "State", "ID", "Message", "Sent", "Target" };
        var rows = new List<IReadOnlyList<string>>(items.Count);

        foreach (var n in items)
        {
            var state = n.IsRead ? "read" : "unread";
            var target = n.Target switch
            {
                VideoNotificationTarget v when v.LinkedCommentId is { } lc => $"video:{v.VideoId.Value} (comment:{lc.Value})",
                VideoNotificationTarget v => $"video:{v.VideoId.Value}",
                PostNotificationTarget p when p.LinkedCommentId is { } lc => $"post:{p.PostId.Value} (comment:{lc.Value})",
                PostNotificationTarget p => $"post:{p.PostId.Value}",
                ChannelNotificationTarget c => $"channel:{c.ChannelId.Value}",
                PlaylistNotificationTarget pl => $"playlist:{pl.PlaylistId.Value}",
                UrlNotificationTarget u => u.Url?.AbsoluteUri ?? "-",
                _ => "-"
            };

            rows.Add([state, n.Id.Value, SingleLinePreview(n.Message), string.IsNullOrWhiteSpace(n.SentText) ? "-" : n.SentText, target]);
        }

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderNotificationCount(NotificationCountResult result, TextWriter writer) =>
        writer.WriteLine($"Unread notifications: {result.UnreadCount}");

    public static void RenderHypeShelves(IReadOnlyList<HypeShelfOutput> shelves, TextWriter writer)
    {
        foreach (var shelf in shelves)
        {
            writer.WriteLine($"{shelf.Number}. {Safe(shelf.Title)}{(shelf.HasChart ? " (chart available)" : "")}");
            foreach (var entry in shelf.PreviewEntries)
                writer.WriteLine($"   {Safe(entry.Badge?.Label ?? "-")}  {Safe(entry.Title)} — {Safe(entry.ChannelName ?? "-")}");
        }
    }

    public static void RenderHypeChart(IReadOnlyList<HypeChartEntry> entries, TextWriter writer)
    {
        var rows = entries.Select(entry => (IReadOnlyList<string>)
        [
            entry.Badge?.Label ?? "-", entry.VideoId.Value, Safe(entry.Title), Safe(entry.ChannelName ?? "-"),
            entry.Duration?.ToString() ?? "-"
        ]).ToList();
        RenderTable(["Hype", "Video ID", "Title", "Channel", "Duration"], rows, writer);
    }

    public static void RenderHypeAvailability(HypeAvailabilityOutput result, TextWriter writer) =>
        writer.WriteLine($"Free Hype for {result.VideoId.Value}: {(result.Available ? "available" : "unavailable")}.");

    public static void RenderHypeFree(HypeFreeOutput result, TextWriter writer)
    {
        var status = result.Status switch
        {
            YoutubeAPI.Models.Hype.FreeHypeStatus.Confirmed => "confirmed",
            YoutubeAPI.Models.Hype.FreeHypeStatus.Unavailable => "unavailable",
            _ => "indeterminate (the submission may have completed; no retry was made)"
        };
        writer.WriteLine($"Free Hype for {result.VideoId.Value}: {status}.");
        if (result.ConfirmationText is not null) writer.WriteLine(Safe(result.ConfirmationText));
        if (result.RemainingAllowanceText is not null) writer.WriteLine($"Remaining allowance: {Safe(result.RemainingAllowanceText)}");
    }

    public static void RenderLiveStatus(LiveStatusSnapshot status, TextWriter writer)
    {
        writer.WriteLine($"Video ID:     {Safe(status.VideoId.Value)}");
        writer.WriteLine($"State:        {status.State}{(status.IsPremiere ? " (Premiere)" : "")}");
        writer.WriteLine($"Playable:     {(status.IsPlayable ? "Yes" : "No")}");
        if (status.ConcurrentViewers is { } viewers)
            writer.WriteLine($"Watching:     {viewers.ToString(CultureInfo.InvariantCulture)}");
        if (status.ScheduledStartTime is { } scheduled)
            writer.WriteLine($"Scheduled:    {scheduled:O}");
        if (status.StartedAt is { } started)
            writer.WriteLine($"Started At:   {started:O}");
        if (status.EndedAt is { } ended)
            writer.WriteLine($"Ended At:     {ended:O}");
        if (status.SuggestedPollInterval is { } poll)
            writer.WriteLine($"Heartbeat:    {poll.TotalSeconds:0.#}s");
        if (!string.IsNullOrWhiteSpace(status.OfflineMessage))
            writer.WriteLine($"Message:      {Safe(status.OfflineMessage)}");
    }

    public static void RenderLiveStreamManifest(LiveStreamManifest manifest, TextWriter writer)
    {
        writer.WriteLine($"Live Streams ({Safe(manifest.VideoId.Value)})");
        writer.WriteLine($"DVR:          {(manifest.IsDvrEnabled ? "Enabled" : "Disabled")}{(manifest.DvrWindowDuration is { } dvr ? $" ({FormatDuration(dvr)})" : "")}");
        if (manifest.TargetSegmentDuration is { } segDur)
            writer.WriteLine($"Segment Dur:  {segDur.TotalSeconds:0.#}s");
        writer.WriteLine($"Low Latency:  {(manifest.IsLowLatency ? "Yes" : "No")}");

        var headers = new[] { "Kind", "Protocol", "Quality", "Muxed", "Codec", "Bitrate", "Itag" };
        var rows = new List<IReadOnlyList<string>>();
        foreach (var v in manifest.VideoVariants)
        {
            rows.Add([
                "video",
                v.Protocol.ToString().ToLowerInvariant(),
                v.QualityLabel ?? (v.Height is { } h ? $"{h}p" : "-"),
                v.IsMuxed ? "yes" : "no",
                v.Codecs ?? v.VideoCodec ?? "-",
                v.Bitrate is { } br ? $"{br / 1000} kbps" : "-",
                v.Itag?.ToString(CultureInfo.InvariantCulture) ?? "-"
            ]);
        }
        foreach (var a in manifest.AudioVariants)
        {
            rows.Add([
                "audio",
                a.Protocol.ToString().ToLowerInvariant(),
                a.Language ?? a.Name ?? "-",
                "-",
                a.AudioCodec ?? "-",
                a.Bitrate is { } br ? $"{br / 1000} kbps" : "-",
                a.Itag?.ToString(CultureInfo.InvariantCulture) ?? "-"
            ]);
        }
        RenderTable(headers, rows, writer);
        if (manifest.ExpiresAt is { } exp) writer.WriteLine($"URLs expire:  {exp:O}");
        if (manifest.HlsManifestUrl is { } hls) writer.WriteLine($"HLS:          {Safe(hls.AbsoluteUri)}");
        if (manifest.DashManifestUrl is { } dash) writer.WriteLine($"DASH:         {Safe(dash.AbsoluteUri)}");
    }

    public static void RenderLiveMetadataUpdate(LiveMetadataUpdate update, TextWriter writer)
    {
        var parts = new List<string> { $"[{update.ObservedAt:HH:mm:ss}]" };
        if (update.IsLive.HasValue) parts.Add(update.IsLive.Value ? "LIVE" : "ENDED");
        if (update.ConcurrentViewers is { } viewers) parts.Add($"{viewers.ToString(CultureInfo.InvariantCulture)} watching");
        if (update.LikeCount is { } likes) parts.Add($"{likes.ToString(CultureInfo.InvariantCulture)} likes");
        if (!string.IsNullOrWhiteSpace(update.Title)) parts.Add(Safe(update.Title));
        writer.WriteLine(string.Join("  ·  ", parts));
    }

    public static void RenderLiveChatEvent(LiveChatEvent evt, TextWriter writer)
    {
        var prefix = evt.VideoOffset is { } offset
            ? $"[{FormatDuration(offset)}] "
            : evt.Timestamp is { } ts ? $"[{ts:HH:mm:ss}] " : string.Empty;

        switch (evt)
        {
            case LiveChatTextMessage msg:
                writer.WriteLine($"{prefix}{FormatChatAuthor(msg.Author)}: {SanitizeText(msg.Message)}");
                break;
            case LiveChatSuperChat sc:
                writer.WriteLine($"{prefix}[SUPER CHAT {Safe(sc.AmountText)}] {FormatChatAuthor(sc.Author)}: {SanitizeText(sc.Message)}");
                break;
            case LiveChatSuperSticker st:
                writer.WriteLine($"{prefix}[SUPER STICKER {Safe(st.AmountText)}] {FormatChatAuthor(st.Author)} ({Safe(st.StickerAccessibilityLabel ?? "sticker")})");
                break;
            case LiveChatMembership m:
                writer.WriteLine($"{prefix}[MEMBER] {FormatChatAuthor(m.Author)}: {Safe(m.HeaderText)}{(string.IsNullOrWhiteSpace(m.Message) ? "" : " — " + SanitizeText(m.Message))}");
                break;
            case LiveChatGiftMembership g:
                writer.WriteLine($"{prefix}[GIFT] {FormatChatAuthor(g.Author)}: {SanitizeText(g.HeaderText)}");
                break;
            case LiveChatPinnedMessage pin:
                writer.WriteLine($"{prefix}[PINNED] {Safe(pin.HeaderText)}");
                if (pin.Content is not null) RenderLiveChatEvent(pin.Content, writer);
                break;
            case LiveChatBannerRemoved removed:
                writer.WriteLine($"{prefix}[UNPINNED] {Safe(removed.TargetBannerId)}");
                break;
            case LiveChatMessageDeleted del:
                writer.WriteLine($"{prefix}[DELETED] {Safe(del.TargetMessageId)}");
                break;
            case LiveChatAuthorMessagesDeleted authorDel:
                writer.WriteLine($"{prefix}[AUTHOR MESSAGES REMOVED] {Safe(authorDel.TargetChannelId?.Value ?? authorDel.RawChannelId)}");
                break;
            case LiveChatModeChanged mode:
                writer.WriteLine($"{prefix}[MODE] {SanitizeText(mode.Text)}");
                break;
            case LiveChatPollUpdate poll:
                writer.WriteLine($"{prefix}[POLL] {SanitizeText(poll.Question)} ({string.Join(" | ", poll.Choices.Select(c => $"{Safe(c.Text)} {c.VotePercentage ?? ""}".Trim()))})");
                break;
            case LiveChatPollClosed closed:
                writer.WriteLine($"{prefix}[POLL CLOSED] {Safe(closed.TargetPanelId)}");
                break;
            case LiveChatSystemNotice notice:
                writer.WriteLine($"{prefix}[NOTICE] {SanitizeText(notice.Text)}");
                break;
        }
    }

    private static string FormatChatAuthor(LiveChatAuthor author)
    {
        var tags = new List<string>(3);
        if (author.IsOwner) tags.Add("OWNER");
        if (author.IsModerator) tags.Add("MOD");
        if (author.IsMember) tags.Add("MEMBER");
        var name = Safe(author.Name);
        return tags.Count > 0 ? $"{name} [{string.Join(",", tags)}]" : name;
    }

    public static void RenderVideoSummary(Video video, TextWriter writer)
    {
        writer.WriteLine($"ID:           {Safe(video.Id.Value)}");
        writer.WriteLine($"Title:        {Safe(video.Title)}");
        writer.WriteLine($"Channel:      {Safe(video.Channel.Title)} ({Safe(video.Channel.Id.Value)})");
        writer.WriteLine($"Duration:     {FormatDuration(video.Duration)}");
        writer.WriteLine($"Upload Date:  {video.UploadDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Live State:   {Safe(video.LiveState.ToString())}");
        if (video.LiveDetails is { } live)
        {
            if (live.IsPremiere) writer.WriteLine("Premiere:     Yes");
            if (live.ConcurrentViewers is { } viewers) writer.WriteLine($"Watching:     {viewers.ToString(CultureInfo.InvariantCulture)}");
            if (live.ScheduledStartTime is { } scheduled) writer.WriteLine($"Scheduled:    {scheduled:O}");
            if (live.StartedAt is { } started) writer.WriteLine($"Started At:   {started:O}");
            if (live.EndedAt is { } ended) writer.WriteLine($"Ended At:     {ended:O}");
            if (live.IsDvrEnabled) writer.WriteLine($"DVR:          Enabled{(live.MaxDvrDuration is { } dvr ? $" ({FormatDuration(dvr)})" : "")}");
            if (live.LatencyMode != LiveLatencyMode.Unknown) writer.WriteLine($"Latency:      {live.LatencyMode}");
            if (live.HasLiveChat || live.HasLiveChatReplay)
                writer.WriteLine($"Live Chat:    {(live.HasLiveChat ? "Live" : "Replay")}");
        }
        if (video.HypeBadge is { } hypeBadge) writer.WriteLine($"Hype:         {Safe(hypeBadge.Label)}");
        writer.WriteLine($"Views:        {video.Statistics.ViewCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Likes:        {video.Statistics.LikeCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Comments:     {video.Statistics.CommentCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Keywords:     {(video.Keywords.Count > 0 ? string.Join(", ", video.Keywords.Select(Safe)) : "-")}");
        writer.WriteLine($"Interactive:  {(video.Interactivity.Cards?.Items.Count ?? 0)} cards, {(video.Interactivity.EndScreen?.Elements.Count ?? 0)} end-screen elements");
    }

    public static void RenderVideo(Video video, TextWriter writer)
    {
        RenderVideoSummary(video, writer);
        writer.WriteLine();
        writer.WriteLine("Description:");
        writer.WriteLine(SanitizeText(video.Description));
    }

    public static void RenderVideoInteractivity(VideoInteractivity interactivity, TextWriter writer)
    {
        var cards = interactivity.Cards;
        writer.WriteLine($"Cards:        {cards?.Items.Count ?? 0}");
        if (cards is not null)
        {
            foreach (var card in cards.Items)
            {
                writer.WriteLine();
                writer.WriteLine($"Card:         {Safe(card.Title ?? card.Teaser?.Text ?? card.Id)}");
                if (card.Title is not null && card.Teaser?.Text is { } prompt) writer.WriteLine($"Teaser:       {Safe(prompt)}");
                if (card.Message is not null) writer.WriteLine($"Message:      {Safe(card.Message)}");
                if (card.Description is not null) writer.WriteLine($"Description:  {Safe(card.Description)}");
                if (card.Destination is not null) writer.WriteLine($"Destination:  {Safe(DescribeDestination(card.Destination))}");
                foreach (var cue in card.Cues)
                {
                    writer.WriteLine($"Active cue:   {DescribeWindow(cue.Availability)}");
                    if (cue.TeaserDuration is { } teaser) writer.WriteLine($"Teaser lasts: {teaser}");
                }
            }
        }

        if (interactivity.EndScreen is { } endScreen)
        {
            writer.WriteLine();
            writer.WriteLine("End screen:");
            writer.WriteLine($"Window:       {DescribeWindow(endScreen.Window)}");
            foreach (var element in endScreen.Elements)
            {
                var label = element.IsSubscribe == true ? "Subscribe" : element.Kind.ToString();
                writer.WriteLine($"  {label}: {Safe(element.Title ?? element.Id)}");
                writer.WriteLine($"  Visible:     {DescribeWindow(element.Window)}");
                if (element.Destination is not null) writer.WriteLine($"  Destination: {Safe(DescribeDestination(element.Destination))}");
                var layout = element.Layout;
                if (layout.Left is not null || layout.Top is not null || layout.Width is not null || layout.Height is not null)
                    writer.WriteLine(FormattableString.Invariant($"  Layout:      left={layout.Left:P1} top={layout.Top:P1} width={layout.Width:P1} height={layout.Height:P1} aspect={layout.AspectRatio}"));
            }
        }
        else writer.WriteLine("End screen:   none reported");
    }

    private static string DescribeWindow(PlaybackWindow window) => $"{window.Start?.ToString() ?? "?"} – {window.End?.ToString() ?? "?"}";

    private static string DescribeDestination(InteractiveDestination destination) => destination switch
    {
        VideoDestination video => $"Video {video.Id}",
        PlaylistDestination playlist => $"Playlist {playlist.Id}",
        ChannelDestination channel => $"Channel {channel.Id}",
        ExternalLinkDestination link => link.TargetUrl.AbsoluteUri,
        RecommendedVideoDestination recommendation => $"{(recommendation.Selection == VideoRecommendationKind.BestForViewer ? "Best for viewer" : "Most recent upload")}{(recommendation.SelectedVideoId is { } selected ? $": {selected}" : "")}",
        VideoCorrectionsDestination => "Video corrections",
        _ => destination.Url?.ToString() ?? "Unsupported destination"
    };

    public static void RenderVideoSuggestions(VideoSuggestions suggestions, TextWriter writer)
    {
        writer.WriteLine($"Video:        {Safe(suggestions.VideoId.Value)}");

        writer.WriteLine();
        writer.WriteLine("Autoplay:");
        if (suggestions.Autoplay is { } autoplay)
        {
            RenderAutoplayDetails(autoplay, writer);
        }
        else
        {
            writer.WriteLine("  none reported");
        }

        if (suggestions.LinkedVideo is { } linked)
        {
            writer.WriteLine();
            writer.WriteLine("Linked video:");
            writer.WriteLine($"  ID:         {Safe(linked.VideoId.Value)}");
            if (!string.IsNullOrWhiteSpace(linked.Title))
                writer.WriteLine($"  Title:      {Safe(linked.Title)}");
            writer.WriteLine($"  URL:        {Safe(linked.Url.AbsoluteUri)}");
        }

        if (suggestions.FeaturedPromotions.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"Featured promotions ({suggestions.FeaturedPromotions.Count}):");
            foreach (var promo in suggestions.FeaturedPromotions)
            {
                writer.WriteLine($"  {promo.Kind}: {Safe(promo.Title ?? promo.Id)}");
                if (promo.Window != default)
                    writer.WriteLine($"  Visible:    {DescribeWindow(promo.Window)}");
                if (promo.Destination is not null)
                    writer.WriteLine($"  Target:     {Safe(DescribeDestination(promo.Destination))}");
            }
        }

        writer.WriteLine();
        RenderVideoInteractivity(new VideoInteractivity(suggestions.Cards, suggestions.EndScreen), writer);

        writer.WriteLine();
        if (suggestions.AfterVideo is { } afterVideo)
        {
            writer.WriteLine($"After video ({afterVideo.Items.Count}){(string.IsNullOrWhiteSpace(afterVideo.Title) ? "" : $" — {Safe(afterVideo.Title)}")}:");
            RenderVideoSuggestionItemsTable(afterVideo.Items, writer);
        }
        else
        {
            writer.WriteLine("After video:  none reported");
        }

        writer.WriteLine();
        var sidebar = suggestions.Sidebar;
        writer.WriteLine($"Sidebar ({sidebar.Items.Count}{(sidebar.HasMore ? "+" : "")}):");
        if (sidebar.Filters.Count > 0)
        {
            var filterLabels = sidebar.Filters.Select(f => f.IsSelected ? $"[{Safe(f.Title)}]" : Safe(f.Title));
            writer.WriteLine($"Filters:      {string.Join(", ", filterLabels)}");
        }
        if (sidebar.Items.Count > 0)
            RenderVideoSuggestionItemsTable(sidebar.Items, writer);
        else
            writer.WriteLine("  none reported");
        RenderContinuation(sidebar.Next?.Export(), writer);
    }

    public static void RenderVideoSuggestionsAt(VideoSuggestionsAtResult result, TextWriter writer)
    {
        writer.WriteLine($"Video:        {Safe(result.VideoId.Value)}");
        writer.WriteLine($"Position:     {result.Active.Position}");
        if (!result.Active.HasAny)
        {
            writer.WriteLine("No timed creator suggestions active at this timestamp.");
            return;
        }

        if (result.Active.ActiveCards.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"Active cards ({result.Active.ActiveCards.Count}):");
            foreach (var card in result.Active.ActiveCards)
                writer.WriteLine($"  - {Safe(card.Title ?? card.Teaser?.Text ?? card.Id)}{(card.Destination is not null ? $" -> {Safe(DescribeDestination(card.Destination))}" : "")}");
        }

        if (result.Active.ScheduledTeasers.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"Scheduled card teasers ({result.Active.ScheduledTeasers.Count}):");
            foreach (var card in result.Active.ScheduledTeasers)
                writer.WriteLine($"  - {Safe(card.Teaser?.Text ?? card.Title ?? card.Id)}");
        }

        if (result.Active.EndScreenElements.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"End screen elements ({result.Active.EndScreenElements.Count}):");
            foreach (var element in result.Active.EndScreenElements)
                writer.WriteLine($"  - {element.Kind}: {Safe(element.Title ?? element.Id)}{(element.Destination is not null ? $" -> {Safe(DescribeDestination(element.Destination))}" : "")}");
        }

        if (result.Active.FeaturedPromotions.Count > 0)
        {
            writer.WriteLine();
            writer.WriteLine($"Featured promotions ({result.Active.FeaturedPromotions.Count}):");
            foreach (var promo in result.Active.FeaturedPromotions)
                writer.WriteLine($"  - {promo.Kind}: {Safe(promo.Title ?? promo.Id)}{(promo.Destination is not null ? $" -> {Safe(DescribeDestination(promo.Destination))}" : "")}");
        }
    }

    public static void RenderVideoAutoplay(VideoAutoplayResult result, TextWriter writer)
    {
        writer.WriteLine($"Video:        {Safe(result.VideoId.Value)}");
        if (result.Autoplay is null)
        {
            writer.WriteLine("Autoplay:     none reported");
            return;
        }

        RenderAutoplayDetails(result.Autoplay, writer);
    }

    public static void RenderVideoAfterVideo(VideoAfterVideoResult result, TextWriter writer)
    {
        writer.WriteLine($"Video:        {Safe(result.VideoId.Value)}");
        if (result.AfterVideo is null || result.AfterVideo.Items.Count == 0)
        {
            writer.WriteLine("After video:  none reported");
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.AfterVideo.Title))
            writer.WriteLine($"Title:        {Safe(result.AfterVideo.Title)}");
        writer.WriteLine();
        RenderVideoSuggestionItemsTable(result.AfterVideo.Items, writer);
    }

    public static void RenderVideoSuggestionItems(
        IReadOnlyList<VideoSuggestionItem> items,
        string? next,
        TextWriter writer)
    {
        if (items.Count == 0)
        {
            writer.WriteLine("No sidebar suggestions found.");
        }
        else
        {
            RenderVideoSuggestionItemsTable(items, writer);
        }

        RenderContinuation(next, writer);
    }

    private static void RenderAutoplayDetails(AutoplaySuggestion autoplay, TextWriter writer)
    {
        if (!string.IsNullOrWhiteSpace(autoplay.Label))
            writer.WriteLine($"  Label:      {Safe(autoplay.Label)}");
        writer.WriteLine($"  ID:         {Safe(autoplay.Video.Id.Value)}");
        writer.WriteLine($"  Title:      {Safe(autoplay.Video.Title)}");
        writer.WriteLine($"  Channel:    {Safe(autoplay.Video.Channel.Title)}");
        if (autoplay.Video.Duration is { } dur)
            writer.WriteLine($"  Duration:   {FormatDuration(dur)}");
        if (autoplay.Countdown is { } countdown)
            writer.WriteLine($"  Countdown:  {countdown.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)}s");
        if (autoplay.FullscreenCountdown is { } fsCountdown)
            writer.WriteLine($"  Fullscreen: {fsCountdown.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture)}s");
        if (autoplay.PlaylistId is { } pid)
            writer.WriteLine($"  Playlist:   {Safe(pid.Value)}");
        if (autoplay.IsEnabled is { } enabled)
            writer.WriteLine($"  Enabled:    {(enabled ? "Yes" : "No")}");
    }

    private static void RenderVideoSuggestionItemsTable(IReadOnlyList<VideoSuggestionItem> items, TextWriter writer)
    {
        var headers = new[] { "Kind", "ID", "Title", "Channel", "Length/Items" };
        var rows = new List<IReadOnlyList<string>>(items.Count);
        foreach (var item in items)
        {
            switch (item)
            {
                case SuggestedVideo sv:
                    var kindLabel = sv.Video.IsShort ? "short" : sv.Video.LiveState == LiveBroadcastState.Live ? "live" : "video";
                    var title = string.IsNullOrWhiteSpace(sv.ShelfTitle) ? sv.Video.Title : $"[{sv.ShelfTitle}] {sv.Video.Title}";
                    rows.Add([kindLabel, sv.Video.Id.Value, title, sv.Video.Channel.Title, FormatDuration(sv.Video.Duration)]);
                    break;
                case SuggestedPlaylist sp:
                    var pKind = sp.Playlist.Kind == PlaylistKind.Mix ? "mix" : "playlist";
                    var pTitle = string.IsNullOrWhiteSpace(sp.ShelfTitle) ? sp.Playlist.Title : $"[{sp.ShelfTitle}] {sp.Playlist.Title}";
                    var count = sp.Playlist.ItemCount is { } c ? $"{c.ToString(CultureInfo.InvariantCulture)} videos" : "-";
                    rows.Add([pKind, sp.Playlist.Id.Value, pTitle, sp.Playlist.Author?.Title ?? "-", count]);
                    break;
            }
        }
        RenderTable(headers, rows, writer);
    }

    public static void RenderChannelSummary(Channel channel, TextWriter writer)
    {
        writer.WriteLine($"ID:           {Safe(channel.Id.Value)}");
        writer.WriteLine($"Title:        {Safe(channel.Title)}");
        writer.WriteLine($"Handle:       {Safe(channel.Handle)}");
        writer.WriteLine($"Subscribers:  {channel.SubscriberCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Verified:     {(channel.IsVerified ? "Yes" : "No")}");
    }

    public static void RenderChannel(Channel channel, TextWriter writer)
    {
        RenderChannelSummary(channel, writer);
        writer.WriteLine();
        writer.WriteLine("Description:");
        writer.WriteLine(SanitizeText(channel.Description));
    }

    public static void RenderPlaylistSummary(Playlist playlist, TextWriter writer)
    {
        writer.WriteLine($"ID:           {Safe(playlist.Id.Value)}");
        writer.WriteLine($"Title:        {Safe(playlist.Title)}");
        writer.WriteLine($"Kind:         {playlist.Kind}");
        var authorText = playlist.Author is { } author
            ? string.IsNullOrWhiteSpace(author.Handle) ? author.Title : $"{author.Title} ({author.Handle})"
            : null;
        writer.WriteLine($"Author:       {Safe(authorText)}");
        writer.WriteLine($"Item Count:   {playlist.ItemCount?.ToString(CultureInfo.InvariantCulture) ?? (playlist.IsInfinite ? "Infinite" : "-")}");
        if (playlist.ViewCount is { } views)
            writer.WriteLine($"Views:        {views.ToString(CultureInfo.InvariantCulture)}");
        if (!string.IsNullOrWhiteSpace(playlist.LastUpdatedText))
            writer.WriteLine($"Updated:      {Safe(playlist.LastUpdatedText)}");
        writer.WriteLine($"Privacy:      {Safe(playlist.Privacy?.ToString())}");
        if (playlist.UnavailableItemCount is > 0)
            writer.WriteLine($"Unavailable:  {playlist.UnavailableItemCount.Value.ToString(CultureInfo.InvariantCulture)} hidden");
        if (playlist.IsSaved is { } isSaved)
            writer.WriteLine($"Saved:        {(isSaved ? "Yes" : "No")}");
        var flags = new List<string>();
        if (playlist.IsEditable) flags.Add("editable");
        if (playlist.CanReorder) flags.Add("reorderable");
        if (playlist.CanDelete) flags.Add("deletable");
        if (playlist.IsInfinite) flags.Add("infinite");
        if (flags.Count > 0)
            writer.WriteLine($"Flags:        {string.Join(", ", flags)}");
        if (playlist.Views.Count > 0)
            writer.WriteLine($"Sort / Views: {string.Join(", ", playlist.Views.Select(v => v.IsSelected ? $"{Safe(v.Title)}*" : Safe(v.Title)))}");
    }

    public static void RenderPlaylist(Playlist playlist, TextWriter writer)
    {
        RenderPlaylistSummary(playlist, writer);
        if (string.IsNullOrEmpty(playlist.Description)) return;
        writer.WriteLine();
        writer.WriteLine("Description:");
        writer.WriteLine(SanitizeText(playlist.Description));
    }

    public static void RenderPosts(IReadOnlyList<Post> items, string? next, TextWriter writer)
    {
        var headers = new[] { "ID", "Author", "Published", "Likes", "Comments", "Attachment", "Text" };
        var rows = items.Select(post => (IReadOnlyList<string>)
        [
            post.Id.Value,
            post.Author.Title,
            string.IsNullOrWhiteSpace(post.PublishedText) ? "-" : post.PublishedText,
            post.LikeCount?.ToString(CultureInfo.InvariantCulture) ?? "-",
            post.CommentCount?.ToString(CultureInfo.InvariantCulture) ?? "-",
            DescribeAttachmentShort(post.Attachment),
            SingleLinePreview(post.Text)
        ]).ToList();

        RenderTable(headers, rows, writer);
        RenderContinuation(next, writer);
    }

    public static void RenderPostSummary(Post post, TextWriter writer)
    {
        writer.WriteLine($"ID:           {Safe(post.Id.Value)}");
        writer.WriteLine($"Author:       {Safe(post.Author.Title)} ({Safe(post.Author.Id.Value)})");
        writer.WriteLine($"URL:          {Safe(post.Url.AbsoluteUri)}");
        writer.WriteLine($"Published:    {Safe(string.IsNullOrWhiteSpace(post.PublishedText) ? "-" : post.PublishedText)}");
        writer.WriteLine($"Likes:        {post.LikeCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        writer.WriteLine($"Comments:     {post.CommentCount?.ToString(CultureInfo.InvariantCulture) ?? "-"}");
        var badges = new List<string>();
        if (post.IsEdited) badges.Add("edited");
        if (post.IsMembersOnly) badges.Add("members-only");
        if (post.IsLiked) badges.Add("liked");
        if (post.IsDisliked) badges.Add("disliked");
        if (badges.Count > 0)
            writer.WriteLine($"Flags:        {string.Join(", ", badges)}");
        if (post.Attachment is not null)
            writer.WriteLine($"Attachment:   {DescribeAttachmentShort(post.Attachment)}");
    }

    public static void RenderPost(Post post, TextWriter writer)
    {
        RenderPostSummary(post, writer);
        if (!string.IsNullOrWhiteSpace(post.Text))
        {
            writer.WriteLine();
            writer.WriteLine(SanitizeText(post.Text));
        }

        if (post.Attachment is not null)
        {
            writer.WriteLine();
            RenderPostAttachment(post.Attachment, writer);
        }
    }

    private static void RenderPostAttachment(PostAttachment attachment, TextWriter writer)
    {
        switch (attachment)
        {
            case ImagePostAttachment image:
                writer.WriteLine("Image:");
                if (image.Images.Count > 0)
                    writer.WriteLine($"  {Safe(image.Images[^1].Url.AbsoluteUri)}");
                break;

            case MultiImagePostAttachment gallery:
                writer.WriteLine($"Images ({gallery.Images.Count}):");
                for (var i = 0; i < gallery.Images.Count; i++)
                {
                    var variant = gallery.Images[i];
                    if (variant.Count > 0)
                        writer.WriteLine($"  {i + 1}. {Safe(variant[^1].Url.AbsoluteUri)}");
                }
                break;

            case PollPostAttachment poll:
                writer.WriteLine($"Poll ({(poll.IsImagePoll ? "image" : "text")}{(poll.TotalVotesText is not null ? $", {Safe(poll.TotalVotesText)}" : "")}):");
                foreach (var choice in poll.Choices)
                {
                    var marker = choice.IsSelected ? " [selected]" : string.Empty;
                    var pct = choice.VotePercentage is not null ? $" ({Safe(choice.VotePercentage)})" : string.Empty;
                    writer.WriteLine($"  {choice.Index + 1}. {Safe(choice.Text)}{pct}{marker}");
                }
                break;

            case QuizPostAttachment quiz:
                writer.WriteLine($"Quiz{(quiz.TotalVotesText is not null ? $" ({Safe(quiz.TotalVotesText)})" : "")}:");
                foreach (var choice in quiz.Choices)
                {
                    var marker = choice.IsSelected ? " [selected]" : string.Empty;
                    var correct = choice.IsCorrect == true ? " [correct]" : string.Empty;
                    var pct = choice.VotePercentage is not null ? $" ({Safe(choice.VotePercentage)})" : string.Empty;
                    writer.WriteLine($"  {choice.Index + 1}. {Safe(choice.Text)}{pct}{correct}{marker}");
                    if (!string.IsNullOrWhiteSpace(choice.Explanation))
                        writer.WriteLine($"     Explanation: {Safe(choice.Explanation)}");
                }
                break;

            case VideoPostAttachment video:
                writer.WriteLine($"Video: {Safe(video.Video.Title)} [{Safe(video.Video.Id.Value)}] ({FormatDuration(video.Video.Duration)})");
                writer.WriteLine($"  {Safe(video.Video.Url.AbsoluteUri)}");
                break;

            case PlaylistPostAttachment playlist:
                writer.WriteLine($"Playlist: {Safe(playlist.Playlist.Title)} [{Safe(playlist.Playlist.Id.Value)}]");
                writer.WriteLine($"  {Safe(playlist.Playlist.Url.AbsoluteUri)}");
                break;

            case SharedPostAttachment shared:
                writer.WriteLine($"Shared post by {Safe(shared.OriginalPost.Author.Title)} [{Safe(shared.OriginalPost.Id.Value)}]:");
                if (!string.IsNullOrWhiteSpace(shared.OriginalPost.Text))
                    writer.WriteLine($"  {Safe(shared.OriginalPost.Text)}");
                if (shared.OriginalPost.Attachment is not null)
                    writer.WriteLine($"  Attachment: {DescribeAttachmentShort(shared.OriginalPost.Attachment)}");
                break;

            case UnknownPostAttachment unknown:
                writer.WriteLine($"Attachment: {Safe(unknown.RendererName)}");
                break;
        }
    }

    private static string DescribeAttachmentShort(PostAttachment? attachment) => attachment switch
    {
        null => "-",
        ImagePostAttachment => "image",
        MultiImagePostAttachment gallery => $"images ({gallery.Images.Count})",
        PollPostAttachment poll => poll.IsImagePoll ? $"image poll ({poll.Choices.Count})" : $"poll ({poll.Choices.Count})",
        QuizPostAttachment quiz => $"quiz ({quiz.Choices.Count})",
        VideoPostAttachment video => $"video ({video.Video.Id.Value})",
        PlaylistPostAttachment playlist => $"playlist ({playlist.Playlist.Id.Value})",
        SharedPostAttachment shared => $"shared ({shared.OriginalPost.Id.Value})",
        UnknownPostAttachment unknown => unknown.RendererName,
        _ => "attachment"
    };

    private static string FormatPostDetails(Post post)
    {
        var parts = new List<string>();
        if (post.LikeCount is { } likes) parts.Add($"Likes: {likes.ToString(CultureInfo.InvariantCulture)}");
        if (post.CommentCount is { } comments) parts.Add($"Comments: {comments.ToString(CultureInfo.InvariantCulture)}");
        if (post.Attachment is not null) parts.Add(DescribeAttachmentShort(post.Attachment));
        return parts.Count > 0 ? string.Join(", ", parts) : "-";
    }

    private static string SingleLinePreview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "-";

        var singleLine = text.Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace('\n', ' ')
            .Replace('\r', ' ')
            .Trim();
        return singleLine.Length <= 80 ? singleLine : singleLine[..77] + "...";
    }

    public static void RenderProfile(Profile profile, TextWriter writer)
    {
        writer.WriteLine($"Channel ID:   {Safe(profile.ChannelId?.Value)}");
        writer.WriteLine($"Display Name: {Safe(profile.DisplayName)}");
        writer.WriteLine($"Handle:       {Safe(profile.Handle)}");
    }

    public static void RenderTranscriptTracks(IReadOnlyList<TranscriptTrack> tracks, TextWriter writer)
    {
        var headers = new[] { "ID", "Language", "Name", "Auto-Generated" };
        var rows = tracks.Select(track => (IReadOnlyList<string>)
            [track.Id.Value, track.LanguageCode, track.DisplayName, track.IsAutoGenerated ? "Yes" : "No"]).ToList();

        RenderTable(headers, rows, writer);
    }

    public static void RenderTranscript(Transcript transcript, TextWriter writer)
    {
        foreach (var cue in transcript.Cues)
            writer.WriteLine($"[{FormatTimestamp(cue.Start)}] {SingleLine(cue.Text)}");
    }

    public static void RenderSuggestions(IReadOnlyList<string> suggestions, TextWriter writer)
    {
        foreach (var suggestion in suggestions) writer.WriteLine(SingleLine(suggestion));
    }

    private static string SingleLine(string? text) =>
        Ansi.SingleLine(text ?? "-").Replace('\u2028', ' ').Replace('\u2029', ' ');

    public static void RenderPlaylistCreate(PlaylistCreateResult result, TextWriter writer)
    {
        writer.WriteLine($"✓ Created playlist {Safe(result.Id.Value)}");
    }




    public static void RenderRatingAction(RatingActionResult result, TextWriter writer)
    {
        writer.WriteLine($"✓ {(result.Success ? "Rating updated" : "Rating failed")}: {Safe(result.VideoId.Value)} — {result.Rating}");
    }

    public static void RenderRatingGet(RatingGetResult result, TextWriter writer)
    {
        writer.WriteLine($"Video ID: {Safe(result.VideoId.Value)}");
        writer.WriteLine($"Rating:   {result.Rating}");
    }

    internal static string FormatDuration(TimeSpan? duration)
    {
        if (duration is null) return "-";
        var d = duration.Value;
        return d.TotalHours >= 1
            ? $"{(int)d.TotalHours}:{d.Minutes:D2}:{d.Seconds:D2}"
            : $"{d.Minutes}:{d.Seconds:D2}";
    }

    private static string FormatTimestamp(TimeSpan? value)
    {
        if (value is null) return "00:00";
        var time = value.Value;
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2}"
            : $"{time.Minutes:D2}:{time.Seconds:D2}";
    }

    private static string SanitizeText(string text)
    {
        StringBuilder? sanitized = null;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (!char.IsControl(ch))
            {
                sanitized?.Append(ch);
                continue;
            }
            sanitized ??= new StringBuilder(text.Length).Append(text.AsSpan(0, i));
            sanitized.Append(ch is '\r' or '\n' or '\t' ? ch : ' ');
        }
        return sanitized?.ToString() ?? text;
    }
}