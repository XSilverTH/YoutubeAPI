# YoutubeAPI

A .NET 10 library for reading YouTube metadata, using supported account features, and downloading supported media. It is NativeAOT- and trimming-compatible. Media downloading and optional post-processing use the `YoutubeAPI.Downloads` API; ffmpeg is an optional external executable.

## Install

When the package is available from your configured NuGet source:

```sh
dotnet add package YoutubeAPI
```

To build the library package from the repository root:

```sh
dotnet pack YoutubeAPI/YoutubeAPI.csproj -c Release
```

## Quickstart

This standalone .NET 10 top-level program fetches a video by URL and prints its title. It requires no environment variables or account credentials:

```csharp
using YoutubeAPI;

using var yt = new YouTubeClient();
var video = await yt.Videos.GetAsync("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
Console.WriteLine(video.Title);
```

`YouTubeClient` exposes `Videos`, `Live`, `Search`, `Channels`, `Playlists`, `Posts`, `Hype`, `Account`, and `Downloads`. Video operations also expose comments as `Videos.Comments`, and account operations expose the notification bell as `Account.Notifications`.

## YouTube Hype

Browse the [Hype leaderboard](https://www.youtube.com/feed/hype) without signing in. Each shelf includes preview entries and, when YouTube offers a full chart, a reference you can pass back to the client:

```csharp
using YoutubeAPI;

using var yt = new YouTubeClient();
var shelves = await yt.Hype.GetLeaderboardAsync();
foreach (var shelf in shelves)
    Console.WriteLine($"{shelf.Title} ({shelf.PreviewEntries.Count} preview entries)");

if (shelves.FirstOrDefault(shelf => shelf.Chart is not null)?.Chart is { } chart)
{
    foreach (var entry in await yt.Hype.GetChartAsync(chart))
        Console.WriteLine($"{entry.Badge?.Label ?? "—"}  {entry.Title}");
}
```

YouTube determines the regional leaderboard. A badge's rank is the one shown by YouTube, not the entry's position in a topic chart. `yt.Videos.GetAsync(...)` also returns `Video.HypeBadge` when YouTube shows it on the watch page. A missing badge does not indicate how many points the video has or whether you can Hype it.

With a signed-in client, `yt.Hype.IsFreeHypeAvailableAsync(videoId)` checks for the action without submitting it. `yt.Hype.HypeFreeAsync(videoId)` sends one free Hype if offered; you can't undo it. The result distinguishes `Unavailable`, `Confirmed`, and `Indeterminate`. After an indeterminate result, check YouTube before trying again: the Hype may have counted. Any remaining-allowance text is YouTube's display text, not a numeric quota. Paid Hype is not supported.

For dependency injection, register `IHypeClient` from your `YouTubeClient.Hype` instance. `IYouTubeClient` is unchanged.

## `ytapi` command-line client

The repository also includes `YoutubeAPI.Cli`, a NativeAOT command-line client. Publish a self-contained executable for your platform, then invoke it as `ytapi`:

```sh
dotnet publish YoutubeAPI.Cli/YoutubeAPI.Cli.csproj -c Release -r linux-x64
./YoutubeAPI.Cli/bin/Release/net10.0/linux-x64/publish/ytapi video info dQw4w9WgXcQ --text
```

Replace `linux-x64` with the target runtime identifier for your platform. In a terminal, `auto` output is human-readable; when stdout is redirected it defaults to JSON. Use `--text` to force readable output, or `--json` / `--ndjson` for scripting. For example:

```sh
ytapi search "ambient music" --limit 20 --text
ytapi search "ambient music" --limit 20 --json | jq '.items[] | .video.title // .channel.title // .playlist.title'
ytapi search suggestions "ambient"
ytapi account feed subscriptions --pages 2 --json
```

Global settings can be supplied as command-line flags, environment variables, or saved config; explicit flags take precedence, then environment, then config, then defaults. `--cookies`, `--hl`, `--gl`, `--format`, and `--pretty` override `YT_COOKIES`, `YT_HL`, `YT_GL`, and `YT_FORMAT`, respectively, and saved values (`--pretty` overrides saved `pretty`). `NO_COLOR` disables color. Manage saved settings with `ytapi config set cookies /private/path/cookies.txt`, `ytapi config show`, `ytapi config unset cookies`, and `ytapi config path`. The config file is `$XDG_CONFIG_HOME/ytapi/config.json` when `XDG_CONFIG_HOME` is set to an absolute path; otherwise it is `~/.config/ytapi/config.json` on Linux/macOS and `%APPDATA%\\ytapi\\config.json` on Windows.

Cookies grant access to your account: keep the cookie file private and out of source control, and never share or log its contents. `ytapi config show` shows the configured path, not cookie contents.

Paginated commands accept `--pages` (one page by default), `--all`, `--limit`, and `--continuation`. `--limit` is an item count and cannot be combined with `--pages` or `--all`. If that limit ends partway through a fetched page, output has no continuation: the CLI cannot resume safely within that page. Otherwise, a returned continuation resumes after the last complete page; pass it back only to the same command/route, for example `ytapi search --continuation "$TOKEN"`. Preserve the token exactly; do not construct or reuse it for another route.

Destructive operations such as `account history clear`, `playlist delete`, and `video comments delete` require `--yes` when confirmation is unavailable or disabled (including redirected/non-interactive use).

### Inspect interactive video metadata

```sh
ytapi video interactive be4JB2Xe0Vc --text
ytapi video interactive be4JB2Xe0Vc --json --save ./pbs-interactive
```

`--save` writes `interactivity.json` and the supplied images without downloading any video or following any card link. Add `--no-images` to save only metadata. `video info --json` also includes the interactive metadata.
### Inspect Most replayed data

```sh
ytapi video heatmap YE7VzlLtp-4 --text
ytapi video heatmap YE7VzlLtp-4 --at 9:15.210 --text
ytapi video heatmap YE7VzlLtp-4 --json --pretty > bunny-heatmap.json
```

The text summary distinguishes YouTube's highlighted regions from the segment with the highest score. `--at` accepts seconds, `mm:ss`, or `hh:mm:ss`, with optional fractional seconds. JSON keeps the full timeline even when you inspect one timestamp. If YouTube didn't supply a heatmap, the result has `heatmap: null`; a failed request is an error.

### Browse Hype charts

```sh
ytapi hype leaderboard --text
ytapi hype chart 1 --text
ytapi hype availability VIDEO --cookies /private/path/cookies.txt
ytapi hype free VIDEO --cookies /private/path/cookies.txt
```

Pass the shelf number shown by `hype leaderboard` to `hype chart`. `VIDEO` is a video ID or URL. `hype free` asks for confirmation; use `--yes` only if you intend to submit, including in a non-interactive shell. `video info` includes the watch-page Hype badge when available.

### Download media

`ytapi download` downloads one or more videos, playlists, or live broadcasts. It accepts video IDs and supported YouTube URLs, as well as playlist targets. For active or upcoming live streams, pass `--live-from-start`, `--wait-for-live`, `--live-duration`, and `--write-live-chat` as needed.

```sh
ytapi download dQw4w9WgXcQ
ytapi download 'https://www.youtube.com/watch?v=dQw4w9WgXcQ' --quality 1080p -o '%(title)s.%(ext)s'
ytapi download dQw4w9WgXcQ --audio-only
ytapi download dQw4w9WgXcQ --audio-format mp3 --output-dir ./music
ytapi download dQw4w9WgXcQ --sub-langs en,en-US --thumbnail --embed-subs --embed-thumbnail
ytapi download 'https://www.youtube.com/playlist?list=PL4fGSI1pDJn5kI3yBM7Fp1VQ5b0QHDEjE' --concurrency 4
ytapi download dQw4w9WgXcQ M7lc1UVf-VE --fail-fast --ndjson
```

Combined audio/video is the default. `--quality 1080p` caps video height; `--prefer-muxed` prefers a combined stream when available. The default permits muxed fallback if separate audio/video processing cannot be used; `--no-muxed-fallback` disables that fallback. `-x` and `--audio-only` select audio-only mode; `--audio-format mp3` requests conversion to that format and also selects audio-only mode, so it can be used alone or with `-x`. Without a requested audio format, audio-only downloads retain a suitable native audio format. Conversion, embedding subtitles, and embedding a thumbnail require ffmpeg; when unavailable, a request requiring processing fails rather than pretending to have completed it.

At the same resolution and frame rate, the downloader prefers AV1, then VP9, then H.264 when available, rather than defaulting to the largest stream.

`--subtitles` writes sidecars for all available subtitle languages; use `--sub-langs en,en-US` to write only selected languages. `--thumbnail` writes a thumbnail sidecar. `--storyboards` writes a `.storyboards.zip` sidecar if YouTube provides finite storyboard levels. `--embed-subs` embeds the selected subtitle tracks (all by default), and `--embed-thumbnail` embeds the thumbnail; neither embed option writes a sidecar by itself. Sidecar paths are included in results.

Use `ytapi download YE7VzlLtp-4 --write-metadata` to save the video metadata, including the complete replay heatmap when available, to `<media-path>.info.json`. In library downloads, set `DownloadOptions.WriteMetadata`.

`-o` / `--output` sets the output filename template; `--output-dir` selects its directory (including a caller-controlled directory in a template). The default template is `%(title)s [%(id)s].%(ext)s`. Supported substitutions are title, video ID, and extension; substituted metadata is sanitized. Existing-file handling defaults to rename to avoid clobbering; choose `--overwrite` to replace or `--skip-existing` to leave existing files untouched. These conflict options are mutually exclusive.

`--concurrency` controls parallel video jobs (default 2); separate audio and video tracks of one job transfer together. `--fail-fast` stops starting further work after a failure. In a terminal, a single video shows preparation and then byte progress with the active stream's itag; a batch shows overall progress and a row for each active video. Redirected output defaults to JSON; `--ndjson` streams structured progress and results. Ctrl+C exits with code 130 and removes that run's partial files by default. Pass `--keep-partial` to resume a cancelled download on a later run.

ffmpeg is discovered from `--ffmpeg-path`, `YTAPI_FFMPEG_PATH`, saved configuration, the application base directory, or the executable search path. Set a persistent path with:

```sh
ytapi config set ffmpeg-path /path/to/ffmpeg
```

The playlist switches control target interpretation rather than stream selection: use `--playlist` to treat a playlist URL as a playlist or `--no-playlist` to treat ambiguous targets as videos. Without either switch, interactive use can prompt for an ambiguous target; non-interactive use selects a single video. An explicit standalone playlist URL is accepted as a playlist even without `--playlist` or `--no-playlist`. `--overwrite` and `--skip-existing` are mutually exclusive (the default conflict policy renames rather than overwriting). A format-specific audio request selects audio-only mode; combine it with neither or with `-x`, not with a video-quality request.

## Library downloads

The `YoutubeAPI.Downloads` library API supports the same pipeline independently of the CLI. A one-liner can download a video:

The `YoutubeAPI.Downloads` library API supports the same pipeline independently of the CLI. A one-liner can download a video:

```csharp
using YoutubeAPI;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;

using var yt = new YouTubeClient();
var result = await yt.Downloads.DownloadAsync(VideoId.Parse("dQw4w9WgXcQ"));
Console.WriteLine(result.Path);
```

For explicit lifecycle control, create a job, subscribe to its structured progress, start it, and await completion:

```csharp
var job = yt.Downloads.CreateJob(VideoId.Parse("dQw4w9WgXcQ"));
job.ProgressChanged += progress =>
    Console.WriteLine($"{progress.State}: {progress.BytesDownloaded}/{progress.TotalBytes}");
await job.StartAsync(cancellationToken);
var result = await job.WaitAsync(cancellationToken);
```

Playlist and arbitrary video collections can be downloaded as batches:

```csharp
var playlist = yt.Downloads.CreatePlaylist(PlaylistId.Parse("PL4fGSI1pDJn5kI3yBM7Fp1VQ5b0QHDEjE"));
await playlist.StartAsync(cancellationToken);
await playlist.WaitAsync(cancellationToken);

var batch = yt.Downloads.CreateBatch(
    new[] { VideoId.Parse("dQw4w9WgXcQ"), VideoId.Parse("M7lc1UVf-VE") },
    batchOptions: new DownloadBatchOptions { Concurrency = 3 });
await batch.StartAsync(cancellationToken);
await batch.WaitAsync(cancellationToken);
```

Jobs support pause, resume, and cancel. Pausing retains partial transfer data; on completion, `PauseAsync` has settled parts and may have produced a complete result. Restart a paused or cancelled job by creating a job again with the same options and target; `.part.json` stores transfer metadata, not stream URLs. Resumes use HTTP Range requests when supported; if the server ignores a Range request, the transfer restarts rather than appending duplicate bytes. Expired stream URLs are refreshed and retried within the configured retry limit. This is transfer resumption, not guaranteed continuation across every server or representation change. A cancellation token passed to `StartAsync` cancels the work; one passed to `WaitAsync` stops only that wait.

The library keeps resumable files by default. Set `DownloadOptions.KeepPartialOnInterruption` to `false` to discard them on cancellation or pause.


The CLI uses resource subcommands: comments are under `video comments`, ratings under `video rating` / `video rate`, suggestions under `search suggestions`, and feeds/history under `account feed` / `account history`. This reflects the command structure, rather than former top-level commands such as `comments`, `rating`, `suggestions`, and `feed`.

## IDs, URLs, and typed references

String overloads accept YouTube IDs and supported YouTube URLs where an ID/reference is expected. For example, `Videos.GetAsync("https://youtu.be/dQw4w9WgXcQ")` accepts a video URL. Prefer value types when you already have an ID: `VideoId`, `ChannelId`, `PlaylistId`, `CommentId`, and other types in `YoutubeAPI.Models.ValueTypes` make identifiers explicit. For channels, use `ChannelReference` to represent an ID, handle, or URL; `Channels.GetAsync` also accepts a string channel reference. `VideoId.Parse("dQw4w9WgXcQ")` constructs a typed ID.

## Search and paging

Search can stream results lazily across pages, or let you handle pages explicitly:

```csharp
await foreach (var result in yt.Search.GetResultsAsync("dotnet", cancellationToken: cancellationToken))
    Console.WriteLine(result);

var first = await yt.Search.GetPageAsync("dotnet", cancellationToken: cancellationToken);
if (first.Next is { } next)
{
    var second = await yt.Search.GetPageAsync(next, cancellationToken);
    var saved = next.Export();
    var restored = YoutubeAPI.Models.Continuations.SearchContinuation.Import(saved);
    var later = await yt.Search.GetPageAsync(restored, cancellationToken);
}
```

The same pattern applies to other paged operations: a page has `Items` and a route-specific nullable `Next` token. Each continuation type supports `Export()` and static `Import(string)` for persistence. Keep continuations with the corresponding route; the types prevent accidentally passing one route's token to another.

Pass `CancellationToken` to operations and async streams. Streams such as `GetResultsAsync`, channel video enumeration, playlist item enumeration, and account feeds fetch pages as you consume them; they do not eagerly load the complete result set.

## Live streams, live chat, and live recording

`YouTubeClient.Live` and fluent helpers on `Video` and `Channel` provide consumer-side live broadcast support without requiring you to manage InnerTube continuations, polling timers, or raw HLS/DASH manifests:

```csharp
using YoutubeAPI;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;

using var yt = new YouTubeClient();

// Discover live streams via search or a channel's Live tab / active broadcast
var liveResults = await yt.Search.GetPageAsync("lofi", SearchKind.Live);
var active = await yt.Channels.GetActiveLiveStreamAsync("@LofiGirl");
var allActive = await yt.Channels.GetActiveLiveStreamsAsync("@LofiGirl");

if (active is not null)
{
    Console.WriteLine($"{active.Title} — {active.LiveDetails?.ConcurrentViewers} watching");

    // Parsed HLS/DASH live stream variants (quality, codecs, bitrate, DVR window)
    var manifest = await active.GetLiveStreamManifestAsync();
    var best1080 = manifest.GetBestVideoVariant(maxHeight: 1080);

    // Stream live chat in real time (supports TopChat and LiveChat modes)
    await foreach (var evt in active.StreamLiveChatAsync(LiveChatMode.LiveChat, cancellationToken))
    {
        switch (evt)
        {
            case LiveChatTextMessage msg:
                Console.WriteLine($"{msg.Author.Name}: {msg.Message}");
                break;
            case LiveChatSuperChat sc:
                Console.WriteLine($"[{sc.AmountText}] {sc.Author.Name}: {sc.Message}");
                break;
            case LiveChatMembership member:
                Console.WriteLine($"[MEMBER] {member.Author.Name}: {member.HeaderText}");
                break;
        }
    }

    // Watch real-time viewer count, likes, and title updates
    await foreach (var update in active.WatchLiveUpdatesAsync(cancellationToken))
        Console.WriteLine($"{update.ConcurrentViewers} watching, {update.LikeCount} likes");
}
```

For upcoming broadcasts or premieres, `yt.Live.WaitUntilLiveAsync(videoId)` polls until the stream starts. For completed live streams (`Video.LiveState == LiveBroadcastState.Ended`), `yt.Live.GetChatReplayAsync(videoId, startOffset: TimeSpan.FromMinutes(10))` streams live chat replay from any playback offset. Authenticated clients can also send live chat messages with `yt.Live.SendChatMessageAsync(videoId, "Hello!")` or via a persistent `await yt.Live.ConnectChatAsync(videoId)` session.

To record a live broadcast or archive chat with `YoutubeAPI.Downloads`:

```csharp
var job = yt.Downloads.CreateJob(videoId, new DownloadOptions
{
    MaxHeight = 1080,
    Live = new LiveDownloadOptions
    {
        FromStart = true,
        WaitForLive = true,
        MaxDuration = TimeSpan.FromMinutes(30),
        WriteLiveChat = true,
        LiveChatMode = LiveChatMode.LiveChat
    }
});
await job.StartAsync(cancellationToken);
// Call await job.StopRecordingAsync() at any time to stop cleanly and finalize the recording.
var recorded = await job.WaitAsync(cancellationToken);

// Or archive live chat / live chat replay directly to NDJSON without recording video:
await yt.Downloads.ArchiveLiveChatAsync(videoId, "chat.ndjson", cancellationToken: cancellationToken);
```

In the CLI:

```sh
ytapi search "lofi" --kind live --text
ytapi channel live @LofiGirl --active --text
ytapi live status jfKfPfyJRdk --text
ytapi live streams jfKfPfyJRdk --text
ytapi live chat jfKfPfyJRdk --mode all --limit 25 --text
ytapi live chat <ended-video> --replay --from 15:00 --save chat.ndjson
ytapi live updates jfKfPfyJRdk --limit 5 --text
ytapi live wait <upcoming-video> --timeout 30m
ytapi download jfKfPfyJRdk --live-from-start --live-duration 2m --write-live-chat
```

## Channels and playlists

`Channels.GetAsync` returns full channel metadata. Channel references may be IDs, handles, or URLs. Enumerate channel videos and playlists lazily:

```csharp
await foreach (var video in yt.Channels.GetVideosAsync("@handle", cancellationToken: cancellationToken))
    Console.WriteLine(video.Title);

await foreach (var playlist in yt.Channels.GetPlaylistsAsync("@handle", cancellationToken))
    Console.WriteLine(playlist.Title);

await foreach (var post in yt.Channels.GetPostsAsync("@handle", cancellationToken))
    Console.WriteLine(post.Text);
```

Use `Channels.GetFeaturedChannelsAsync("@handle")` to enumerate the channels featured on a channel's Home tab. If the Home tab doesn't feature any channels, the sequence is empty. For manual pagination, use `GetFeaturedChannelsPageAsync` and pass `page.Next` to the same method when it isn't null.

In the CLI, use `ytapi channel featured-channels @handle` for the first page or add `--all` to fetch every page. To resume from a returned token, use `ytapi channel featured-channels --continuation "$TOKEN"` without a channel argument.

## Posts

Read standalone posts by ID or URL, enumerate a channel's posts, inspect polymorphic attachments (images, galleries, polls, quizzes, embedded videos/playlists, and shared posts), and read post comments and replies without needing to know YouTube's internal routing:

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Posts;

using var yt = new YouTubeClient();
var post = await yt.Posts.GetAsync("https://www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh");
Console.WriteLine($"{post.Author.Title}: {post.Text}");

if (post.Attachment is PollPostAttachment poll)
{
    foreach (var choice in poll.Choices)
        Console.WriteLine($"- {choice.Text} ({choice.VotePercentage ?? "?"})");
}

await foreach (var thread in post.GetCommentsAsync())
{
    Console.WriteLine(thread.TopLevelComment.Text);
    await foreach (var reply in thread.GetRepliesAsync())
        Console.WriteLine($"  {reply.Text}");
}
```

With an authenticated client, you can also react (`post.LikeAsync()`, `post.UnlikeAsync()`, `post.DislikeAsync()`, `post.UndislikeAsync()`), vote on polls (`poll.VoteAsync(0)`, `poll.UnvoteAsync()`), answer quizzes (`quiz.AnswerAsync(1)`), and create post comments (`post.CommentAsync("...")`). Home and Subscriptions feeds (`Account.GetHomeFeedAsync()`, `Account.GetSubscriptionsFeedAsync()`) also emit `PostFeedItem` entries alongside videos, channels, and playlists.

In the CLI, use `ytapi channel posts <channel>`, `ytapi post info <post>`, `ytapi post comments <post>`, `ytapi post comment <post> <text>`, `ytapi post like|unlike|dislike|undislike <post>`, `ytapi post vote <post> <1-based-choice>`, `ytapi post unvote <post>`, and `ytapi post answer <post> <1-based-choice>`.

## Playlists

`Playlists` supports standard playlists, podcasts, courses, albums, channel upload playlists, auto-generated Mixes, and personal built-in playlists (Watch Later and Liked Videos) without exposing YouTube's internal routing, prefixes, or action tokens:

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

using var yt = new YouTubeClient();

// Fetch rich playlist metadata (including kind, views, author handle, last-updated text, and sort/filter views)
var playlist = await yt.Playlists.GetAsync("https://www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4");
Console.WriteLine($"{playlist.Title} ({playlist.Kind}, {playlist.ItemCount} items)");

// Switch to any sort or filter view YouTube exposes for this playlist (e.g., "Latest", "Oldest", "Popular", "Videos", "Shorts")
var latest = playlist.Views.FirstOrDefault(v => v.Title == "Latest");
var stream = latest is not null ? latest.GetItemsAsync() : playlist.GetItemsAsync();
await foreach (var item in stream)
    Console.WriteLine($"#{item.Position} {item.DisplayTitle}");

// Mixes and channel-derived playlists work through typed PlaylistId helpers
var mixId = PlaylistId.ForVideoMix(VideoId.Parse("dQw4w9WgXcQ"));
var mix = await yt.Playlists.GetAsync(mixId);
var uploadsId = PlaylistId.ForChannelUploads(ChannelId.Parse("UC_x5XG1OV2P6uZZ5FSM9Ttw"));
```

With an authenticated client, you can create (optionally seeding videos or copying a `SourcePlaylist`), edit metadata, add/remove items by occurrence ID or video ID, reorder items (by neighbor, top, bottom, or 1-based position), batch multiple edits in one request, save/unsave other users' playlists, inspect Watch Later and Liked Videos, and check which of your playlists already contain a video:

```csharp
// Create, update, add/remove, reorder, and delete
var id = await yt.Playlists.CreateAsync("Favorites", PlaylistPrivacy.Unlisted, "Curated picks");
await yt.Playlists.UpdateAsync(id, title: "Top Favorites", privacy: PlaylistPrivacy.Private);
var added = await yt.Playlists.AddVideosAsync(id, ["dQw4w9WgXcQ", "M7lc1UVf-VE"], allowDuplicates: false);
await yt.Playlists.AddPlaylistAsync(id, "PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab");

// Bound fluent actions on PlaylistItem (no need to juggle playlist IDs or occurrence IDs manually)
await foreach (var item in yt.Playlists.GetItemsAsync(id))
{
    if (!item.IsAvailable)
        await item.RemoveAsync();
}
if (added.LastOrDefault()?.ItemId is { } lastItemId)
    await yt.Playlists.MoveItemToTopAsync(id, lastItemId);

// Combine multiple mutations into a single atomic request
await yt.Playlists.EditAsync(id, edit => edit
    .SetDescription("Updated in one call")
    .RemoveVideo("dQw4w9WgXcQ"));

// Watch Later, Liked Videos, saving playlists, and membership lookup
await yt.Playlists.AddToWatchLaterAsync("dQw4w9WgXcQ");
await yt.Playlists.RemoveFromWatchLaterAsync("dQw4w9WgXcQ");
var memberships = await yt.Playlists.GetMembershipsAsync("dQw4w9WgXcQ");
await yt.Playlists.SaveAsync("PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab");
await yt.Playlists.UnsaveAsync("PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab");
```

In the CLI, use `ytapi playlist info`, `items [--view <name>]`, `mine`, `watch-later items|add|remove`, `liked`, `create [--from-playlist ...]`, `edit`, `add [--no-duplicates]`, `add-playlist`, `remove`, `remove-video`, `move (--before|--after|--top|--bottom|--position)`, `save`, `unsave`, `memberships`, and `delete`. Playlist arguments also accept `watch-later` and `liked` aliases.

## Video suggestions (autoplay, end screen, cards, after-video, and sidebar)

`Videos.GetSuggestionsAsync` (or `video.GetSuggestionsAsync()` on an already-fetched `Video`) returns every suggestion surface on a YouTube video in one cohesive `VideoSuggestions` model—without exposing YouTube's internal endpoints or renderer structure:

- `Autoplay`: the "Up next" autoplay candidate (`Video`, `Countdown`, `FullscreenCountdown`, optional `PlaylistId`, and `GetVideoAsync()` / `GetNextSuggestionsAsync()`).
- `EndScreen`: creator-placed timed end-screen overlays shown near the end of playback (`VideoEndScreen`).
- `Cards`: creator-placed information cards shown in the top-right corner during playback (`VideoCards`).
- `FeaturedPromotions`: creator-configured in-video featured video, playlist, or channel watermark overlays (`IReadOnlyList<FeaturedPromotion>`).
- `AfterVideo`: the grid of videos and playlists shown inside the player after playback finishes (`PostVideoSuggestions`).
- `Sidebar`: related videos, Shorts, playlists, and Mixes from the sidebar, with optional topic/category `Filters` and continuation paging (`SidebarSuggestions`).
- `LinkedVideo`: a creator-linked related video attached to a YouTube Short (`RelatedVideoLink?`).

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Videos;

using var yt = new YouTubeClient();
var suggestions = await yt.Videos.GetSuggestionsAsync("be4JB2Xe0Vc");

// Autoplay ("Up next") candidate
if (suggestions.Autoplay is { } upNext)
    Console.WriteLine($"Autoplay ({upNext.Countdown?.TotalSeconds}s): {upNext.Video.Title}");

// Check every timed creator suggestion active at a playback timestamp
var active = suggestions.GetActiveAt(TimeSpan.FromSeconds(150));
if (active.HasAny)
    Console.WriteLine($"{active.ActiveCards.Count} cards, {active.EndScreenElements.Count} end-screen elements");

// Post-playback suggestions wall
if (suggestions.AfterVideo is { } afterVideo)
{
    foreach (var rec in afterVideo.Videos)
        Console.WriteLine($"After video: {rec.Title}");
}

// Stream sidebar suggestions across pages, or filter by a topic/category chip
await foreach (var item in suggestions.GetSidebarAsync())
{
    switch (item)
    {
        case SuggestedVideo v:
            Console.WriteLine($"Sidebar video: {v.Video.Title}");
            break;
        case SuggestedPlaylist p:
            Console.WriteLine($"Sidebar playlist: {p.Playlist.Title}");
            break;
    }
}

if (suggestions.Sidebar.Filters.FirstOrDefault(f => !f.IsSelected) is { } filter)
{
    await foreach (var item in filter.GetItemsAsync())
        Console.WriteLine($"[{filter.Title}] {item}");
}
```

When you already fetched a `Video` via `Videos.GetAsync`, calling `await video.GetSuggestionsAsync()`, `video.GetAutoplayAsync()`, `video.GetAfterVideoSuggestionsAsync()`, or `video.GetRelatedAsync()` reuses the already-fetched watch data with no extra network call. Standalone `Videos.GetAutoplayAsync`, `Videos.GetAfterVideoSuggestionsAsync`, `Videos.GetRelatedPageAsync`, and `Videos.GetRelatedAsync` are also available when you only need one surface.

In the CLI:

```sh
ytapi video suggestions be4JB2Xe0Vc --text
ytapi video suggestions be4JB2Xe0Vc --at 16:45 --text
ytapi video suggestions autoplay be4JB2Xe0Vc --text
ytapi video suggestions after-video be4JB2Xe0Vc --text
ytapi video suggestions sidebar be4JB2Xe0Vc --pages 2 --text
ytapi video suggestions sidebar be4JB2Xe0Vc --filter "Related" --json
```

## Video cards and end screens

`Videos.GetAsync` includes information cards and end screens in `video.Interactivity` when YouTube returns them. It uses the same player and watch metadata requests as before. A missing collection means no metadata was returned for that feature, not necessarily that the video has none. Some cards are listed without timing or a teaser, and an end screen video ID alone does not tell you whether the creator chose it or YouTube did.

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Videos;

using var yt = new YouTubeClient();
var video = await yt.Videos.GetAsync("be4JB2Xe0Vc");

if (video.Interactivity.Cards is { } cards)
{
    foreach (var card in cards.Items)
    {
        var target = card.Destination switch
        {
            VideoDestination linked => $"Video: {linked.Id}",
            PlaylistDestination linked => $"Playlist: {linked.Id}",
            ChannelDestination linked => $"Channel: {linked.Id}",
            ExternalLinkDestination link => link.TargetUrl.AbsoluteUri,
            _ => "No supported link"
        };
        Console.WriteLine($"{card.Title ?? card.Teaser?.Text}: {target}");
    }
}
```

Call `GetVideoAsync`, `GetPlaylistAsync`, or `GetChannelAsync` on the matching destination only when the user chooses to open it. The destination uses the same client as the source video. If you read the metadata back from JSON, use the typed ID with your current client instead: for example, `await yt.Videos.GetAsync(linked.Id)`.

For a custom player, `cards.GetScheduledTeasers(position)` checks the teaser schedule separately from `cards.GetActiveCards(position)`, which checks known active cue windows. `endScreen.GetActiveElements(position)` uses each element's own interval. Positions are relative to the start of playback, and intervals include the start but exclude the end. YouTube can omit bounds or override visibility, so these queries don't predict exactly what its player will display.

Use the displayed video content box, excluding letterboxing, to position end screen elements: `Left` and `Width` are fractions of video width, `Top` and supplied `Height` are fractions of video height, and `AspectRatio` is the element's width divided by its height. `element.Layout.GetPixelBounds(videoWidth, videoHeight)` converts a complete layout to video-relative pixels.

To archive a loaded video, use the downloads client. The manifest preserves source image URLs and maps downloaded images to relative paths. It does not overwrite an existing archive.

```csharp
using System.Text.Json;
using YoutubeAPI.Downloads;

// Continue with the loaded video and client from above.
await yt.Downloads.ArchiveInteractivityAsync(video, "./pbs-interactive");

var json = JsonSerializer.Serialize(video.Interactivity,
    VideoInteractivityJsonContext.Default.VideoInteractivity);
```

Pass `includeImages: false` to archive just the metadata. To download one referenced image, pass its `Thumbnail.Url` and the desired file path to `yt.Downloads.DownloadThumbnailAsync`.
## Most replayed heatmaps

If you're already fetching video details, read `Video.ReplayHeatmap`; it uses the same watch response as other metadata and doesn't add a request. If you only need the timeline, use `Videos.GetReplayHeatmapAsync` with a `VideoId`, ID string, or supported URL.

```csharp
using System.Text.Json;
using YoutubeAPI;

using var yt = new YouTubeClient();
var video = await yt.Videos.GetAsync("https://youtu.be/YE7VzlLtp-4");

if (video.ReplayHeatmap is { } heatmap)
{
    // YouTube's highlighted moment, if supplied.
    if (heatmap.Highlights.FirstOrDefault() is { } highlight)
        Console.WriteLine($"{highlight.Label}: {highlight.Timestamp ?? highlight.Start}");

    // The highest score in the supplied timeline, computed locally.
    if (heatmap.HighestIntensitySegment is { } peak)
        Console.WriteLine($"Highest score: {peak.Start}–{peak.End}");

    var at = heatmap.GetSegmentAt(TimeSpan.FromMinutes(9));
    Console.WriteLine(at?.NormalizedIntensity is { } score ? $"{score:G}" : "No score here");

    // Plot each original interval as a bar from Start to End without resampling.
    var window = heatmap.GetSegmentsInRange(TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
    foreach (var segment in window)
        if (segment.NormalizedIntensity is { } intensity)
            Console.WriteLine(FormattableString.Invariant(
                $"{segment.Start.TotalSeconds}\t{segment.End.TotalSeconds}\t{intensity}"));

    using var archive = File.Create("bunny-heatmap.json");
    await JsonSerializer.SerializeAsync(archive, heatmap);
}
```

The score is YouTube's normalized replay intensity for this video, not a view count, a retention percentage, or private creator analytics. Scores aren't comparable between videos as absolute replay frequencies. Zero is a supplied score; `null` is missing or invalid. `Highlights` preserves the timestamps, visible ranges, and labels YouTube supplied, and a highlight can differ from or span several scored segments. `HighestIntensitySegment` ignores missing scores and returns the earliest segment on a tie.

Segments are start-inclusive and end-exclusive: a shared boundary belongs to the next segment, and gaps and the final end have no containing segment. Range queries return original segments intersecting `[start, end)` without clipping them. Use `Segments` to plot or archive the whole timeline. For NativeAOT, register `VideoReplayHeatmap` in your `System.Text.Json` source-generation context.

`Videos.GetReplayHeatmapAsync` returns `null` when YouTube supplies no usable heatmap and throws on request failure. `Video.GetReplayHeatmapAsync` reuses the metadata result or requests watch data from the attached client if that result wasn't retrieved. Availability depends on what YouTube sends; the library doesn't infer a heatmap from duration, views, or live status.

## Stream manifests and transcripts

Some videos require a JavaScript runtime for playback and downloads. Install Node.js and make sure `node` is on `PATH` before starting the application. On Linux, YoutubeAPI can also use the `jsc` shell supplied by WebKitGTK.

`Videos.GetStreamManifestAsync(videoId)` returns stream metadata, including available audio, video, and muxed stream information and caption tracks. For live broadcasts, `Live.GetStreamManifestAsync(videoId)` parses HLS and MPEG-DASH manifests into selectable `LiveVideoVariant` and `LiveAudioVariant` entries. Transcript enumeration is available through the video transcript methods. `YoutubeAPI.Downloads` supports both on-demand media downloads and live HLS stream recording (with optional ffmpeg remuxing and live chat archiving).

## Storyboards and seek previews

Fetch a storyboard manifest once for a video. Looking up successive seek positions is then local: each frame gives you the original sheet URL and a pixel rectangle to display in your player.

```csharp
using YoutubeAPI;

using var yt = new YouTubeClient();
var storyboards = await yt.Videos.GetStoryboardManifestAsync("https://youtu.be/dQw4w9WgXcQ");
// If you already have a fetched Video, use await video.GetStoryboardManifestAsync().

if (storyboards.GetFrameAt(TimeSpan.FromSeconds(30)) is { } preview)
{
    Console.WriteLine(preview.Sheet.Url);
    Console.WriteLine($"Crop: {preview.X}, {preview.Y}, {preview.Width} × {preview.Height}");
}
```

`Levels` lists all finite storyboard resolutions. Use `GetLevel(level)` to choose an exact level or `GetBestLevel(maxWidth: 160, maxHeight: 90)` to choose the largest that fits. Each level exposes its frame interval, grid, and frame and sheet counts. `Frames` and `Sheets` enumerate metadata on demand, and `GetFrame(index)` and `GetSheet(index)` use zero-based indexes. `GetFrameAt` selects the scheduled frame at or immediately before a position; it returns `null` when no preview covers that position.

```csharp
if (storyboards.GetBestLevel() is { } level)
{
    await level.GetSheet(0).DownloadAsync("original.jpg");
    if (level.GetFrameAt(TimeSpan.FromSeconds(30)) is { } preview)
        await preview.DownloadAsync("preview.png");
    await storyboards.DownloadAsync("storyboards.zip");
}
```

Each download also accepts a writable stream and leaves it open. The ZIP contains the original sheets at every finite level and `storyboard.json` with the grids, timing, and sheet paths for offline use. Only PNG extraction needs ffmpeg. It crops the requested sheet rather than downloading the video, and recently used sheet bytes are reused across frame extractions in the same client. Metadata, original sheet downloads, and ZIP archives require no image codec.

Sheet URLs are temporary; `ExpiresAt` is available when YouTube supplies an explicit expiry. If a sheet expires, fetch a new manifest and select the frame or sheet again. Some videos have no storyboards; the library does not generate substitutes. A live player template, when present, is exposed separately as `Live` because it does not describe a finite timeline. Animated hover thumbnails on video cards are not seek previews and are not returned by this API.

The CLI exposes the same operations:

```sh
ytapi video storyboards dQw4w9WgXcQ --text
ytapi video storyboards info dQw4w9WgXcQ 2 --json
ytapi video storyboards sheet dQw4w9WgXcQ 2 0 -o sheet.jpg
ytapi video storyboards preview dQw4w9WgXcQ 00:30 --level 2 -o preview.png
ytapi video storyboards archive dQw4w9WgXcQ -o storyboards.zip
```

The preview command accepts seconds or a clock time and picks the best available resolution unless you set `--level`. Standalone storyboard downloads replace the destination file and print its path (as a result object in JSON or NDJSON). Use `ytapi download --storyboards` to save the archive alongside a media download with the usual file-conflict policy.

## Optional cookie authentication

Unauthenticated metadata and search do not require credentials. Account actions such as subscribing, rating, commenting, and history access require an authenticated session and appropriate YouTube permissions. For local use, load cookies from a private Netscape-format cookie file:

```csharp
using YoutubeAPI;

var cookieText = await File.ReadAllTextAsync("/private/path/youtube-cookies.txt");
var authentication = YouTubeCookieAuthentication.FromNetscape(cookieText);
using var yt = new YouTubeClient(new YouTubeClientOptions { Authentication = authentication });
```

Treat the cookie file and authentication object as secrets: keep the file out of source control, restrict its permissions, and never log its contents. Do not print cookie values or request headers. The library does not require environment variables for authentication.

## Account, notifications, ratings, comments, and history

Use `Account.GetProfileAsync` and the home, subscriptions, subscribed-channels, and history feed methods as needed. Subscribe and unsubscribe through `Channels`, for example `await yt.Channels.SubscribeAsync("@handle")` or `await yt.Channels.SubscribeAsync(ChannelReference.FromId(channelId))`, and the corresponding `UnsubscribeAsync` overloads. History can be read, removed one entry at a time with `RemoveHistoryEntryAsync`, or cleared with `ClearHistoryAsync`. These are explicit actions; the client does not automatically change account state.

### Notifications

With an authenticated client, `Account.Notifications` provides access to YouTube's notification bell: check the unread badge count without opening the menu, page or stream notifications, inspect typed targets (`VideoNotificationTarget`, `PostNotificationTarget`, `ChannelNotificationTarget`, `PlaylistNotificationTarget`, `UrlNotificationTarget`), and act on individual notifications:

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Account;

int unread = await yt.Account.Notifications.GetUnreadCountAsync();

await foreach (var notification in yt.Account.Notifications.GetAsync())
{
    Console.WriteLine($"{(notification.IsRead ? " " : "*")} {notification.Message} ({notification.SentText})");

    if (notification.Target is VideoNotificationTarget videoTarget)
    {
        var video = await videoTarget.GetVideoAsync();
        Console.WriteLine($"  -> {video.Title}");
    }

    if (!notification.IsRead && notification.CanMarkAsRead)
        await notification.MarkAsReadAsync();
}
```

Bound `Notification` instances expose `MarkAsReadAsync()`, `HideAsync()`, and `MuteChannelAsync()` (guarded by `CanMarkAsRead`, `CanHide`, and `CanMuteChannel`), and `Account.Notifications` also accepts a `NotificationId` or raw ID string for detached/CLI workflows. From the CLI, use `ytapi account notifications` (`list`, `count`, `read <id>`, `hide <id>`, `mute <id>`).

Videos expose `GetRatingAsync` and `RateAsync` (for example, `VideoRating.Like`, `Dislike`, or `None`). Comments are available through `Videos.Comments`: fetch threads/replies, create a comment with `CreateAsync(videoId, text)`, or reply with `ReplyAsync(parentComment, text)`. Each thread has a `TopLevelComment`; use `thread.GetRepliesAsync(cancellationToken)` to enumerate its replies. Bound comment models also offer fluent actions such as `comment.ReplyAsync(text)`, `EditAsync`, `DeleteAsync`, `LikeAsync`, and `UnlikeAsync`. Check the model's `CanReply`, `CanEdit`, `CanDelete`, and `CanLike` flags before offering actions in a UI; permission depends on the specific comment and viewer.

`Video.PlaybackProgress` is metadata describing the viewer's existing playback state when YouTube supplies it. Fetching metadata does not report playback or add to watch history. Reporting playback is a separate, explicit feature based on events from your real player; the library does not automatically report playback or send watch history.

```csharp
using YoutubeAPI;
using YoutubeAPI.Models.Videos;

using var yt = new YouTubeClient();
var video = await yt.Videos.GetAsync("dQw4w9WgXcQ", cancellationToken);
var tracker = yt.Videos.CreatePlaybackTracker(video); // one tracker for this playback
await tracker.ReportPlaybackStartAsync(cancellationToken);

// Call from actual player progress/pause events; serialize and await tracker calls.
await tracker.ReportProgressAsync(position, video.Duration, isPlaying: true, cancellationToken);
// Call once when the player signals completion.
await tracker.ReportCompletedAsync(video.Duration ?? position, cancellationToken);
```

Declare `CancellationToken cancellationToken`, `TimeSpan position`, and the player event wiring in your application's surrounding context. Use one tracker per playback and await start, progress, and completion calls sequentially. If the fetched video has no playback endpoint, reporting is a no-op. Preserve the playback configuration/options and history-related settings of your application; no watch-history submission is automatic.

## Transport and model lifetime

The default `YouTubeClient` creates and owns its HTTP transport. If you pass an `HttpClient`, you own that transport's lifetime and should dispose it yourself; the client uses it but does not take ownership. The library exposes `IYouTubeClient`, `IVideosClient`, `ILiveClient`, `ISearchClient`, `IChannelsClient`, `IPlaylistsClient`, `IPostsClient`, `IAccountClient`, `INotificationsClient`, `ICommentsClient`, and `IDownloadsClient` for consumers that want to depend on abstractions. For example:

```csharp
using var http = new HttpClient();
using IYouTubeClient client = new YouTubeClient(http);
```

Models expose flattened, shared read-only interfaces such as `IVideo` and `IChannel` for consumers that only need common metadata. Models returned by a live client may additionally have bound convenience methods (for example, `Video.GetTranscriptAsync`). These bindings are runtime-only and ignored by JSON serialization: the model data itself can be serialized, but a deserialized or detached model does not retain its originating client and its bound convenience methods cannot work. After disposing the client, use the model's data as a detached value; perform further operations through a live client instead.

Comment models returned with a live client retain in-memory action tokens for mutations. A deserialized/detached comment has no client or those tokens, so refetch it before attempting mutations. For translation, explicitly call `client.Videos.Comments.TranslateAsync(comment.Id, comment.Text, cancellationToken: cancellationToken)` on a fresh client; the convenience method on a bound comment requires its originating client to remain available.

See [CHANGELOG.md](CHANGELOG.md) for notable changes.
