# YoutubeAPI

A .NET 10 library for reading YouTube metadata and using supported account features. It is NativeAOT- and trimming-compatible and has no runtime package dependencies. It is not a downloader or muxer.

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

`YouTubeClient` exposes five operation clients: `Videos`, `Search`, `Channels`, `Playlists`, and `Account`. Video operations also expose comments as `Videos.Comments`.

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

Destructive operations such as `account history clear`, `playlist delete`, and `video comments delete` require `--yes` when confirmation is unavailable or disabled (including redirected/non-interactive use). The client reports stream metadata and URLs but does not download or mux media.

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

## Channels and playlists

`Channels.GetAsync` returns full channel metadata. Channel references may be IDs, handles, or URLs. Enumerate channel videos and playlists lazily:

```csharp
await foreach (var video in yt.Channels.GetVideosAsync("@handle", cancellationToken: cancellationToken))
    Console.WriteLine(video.Title);

await foreach (var playlist in yt.Channels.GetPlaylistsAsync("@handle", cancellationToken))
    Console.WriteLine(playlist.Title);
```

`Playlists.GetAsync` fetches playlist metadata. `Playlists.GetItemsAsync` enumerates playlist occurrences, including unavailable entries. An item is an occurrence, not just a video; its nullable `PlaylistItem.Id` identifies that occurrence for removal:

```csharp
await foreach (var item in yt.Playlists.GetItemsAsync(playlistId, cancellationToken))
{
    if (item.Id is { } itemId)
        await yt.Playlists.RemoveItemAsync(playlistId, itemId, cancellationToken);
}
```

`Playlists.CreateAsync` can take `initialVideos` as `IEnumerable<VideoId>`; playlist creation and mutations require authenticated permissions.

## Stream manifests and transcripts

`Videos.GetStreamManifestAsync(videoId)` returns stream metadata, including available audio, video, and muxed stream information and caption tracks. The library exposes manifest data; it does not download media or mux audio/video. Enumerate `Videos.GetTranscriptTracksAsync(videoId)` to discover tracks, then fetch a transcript with `Videos.GetTranscriptAsync(videoId, trackId)`.

## Optional cookie authentication

Unauthenticated metadata and search do not require credentials. Account actions such as subscribing, rating, commenting, and history access require an authenticated session and appropriate YouTube permissions. For local use, load cookies from a private Netscape-format cookie file:

```csharp
using YoutubeAPI;

var cookieText = await File.ReadAllTextAsync("/private/path/youtube-cookies.txt");
var authentication = YouTubeCookieAuthentication.FromNetscape(cookieText);
using var yt = new YouTubeClient(new YouTubeClientOptions { Authentication = authentication });
```

Treat the cookie file and authentication object as secrets: keep the file out of source control, restrict its permissions, and never log its contents. Do not print cookie values or request headers. The library does not require environment variables for authentication.

## Account, ratings, comments, and history

Use `Account.GetProfileAsync` and the home, subscriptions, subscribed-channels, and history feed methods as needed. Subscribe and unsubscribe through `Channels`, for example `await yt.Channels.SubscribeAsync("@handle")` or `await yt.Channels.SubscribeAsync(ChannelReference.FromId(channelId))`, and the corresponding `UnsubscribeAsync` overloads. History can be read, removed one entry at a time with `RemoveHistoryEntryAsync`, or cleared with `ClearHistoryAsync`. These are explicit actions; the client does not automatically change account state.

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

The default `YouTubeClient` creates and owns its HTTP transport. If you pass an `HttpClient`, you own that transport's lifetime and should dispose it yourself; the client uses it but does not take ownership. The library exposes `IYouTubeClient`, `IVideosClient`, `ISearchClient`, `IChannelsClient`, `IPlaylistsClient`, `IAccountClient`, and `ICommentsClient` for consumers that want to depend on abstractions. For example:

```csharp
using var http = new HttpClient();
using IYouTubeClient client = new YouTubeClient(http);
```

Models expose flattened, shared read-only interfaces such as `IVideo` and `IChannel` for consumers that only need common metadata. Models returned by a live client may additionally have bound convenience methods (for example, `Video.GetTranscriptAsync`). These bindings are runtime-only and ignored by JSON serialization: the model data itself can be serialized, but a deserialized or detached model does not retain its originating client and its bound convenience methods cannot work. After disposing the client, use the model's data as a detached value; perform further operations through a live client instead.

Comment models returned with a live client retain in-memory action tokens for mutations. A deserialized/detached comment has no client or those tokens, so refetch it before attempting mutations. For translation, explicitly call `client.Videos.Comments.TranslateAsync(comment.Id, comment.Text, cancellationToken: cancellationToken)` on a fresh client; the convenience method on a bound comment requires its originating client to remain available.

See [CHANGELOG.md](CHANGELOG.md) for notable changes.
