# Unreleased

- Added video storyboard manifests, timestamp-based seek previews, original sheet downloads, and ZIP archives. Metadata and original sheets do not require ffmpeg; PNG extraction does.
- Added `ytapi video storyboards` commands and the `ytapi download --storyboards` archive sidecar.
- Added regional Hype leaderboards, topic charts, and watch-page rank badges. Signed-in sessions can check for and send a free Hype. The CLI exposes these operations under `ytapi hype`.
- Added `Channels.GetFeaturedChannelsAsync`, `GetFeaturedChannelsPageAsync`, and `ytapi channel featured-channels` to list featured channels from a channel's Home tab.

## Interactive video metadata

- `Video.Interactivity` exposes YouTube information cards, their teasers, and timed end screen elements with typed destinations. Video metadata retrieval does not make additional requests.
- `ytapi video interactive` displays the metadata as text or JSON. `--save` uses the library's archive API to write a versioned JSON manifest and optional images without fetching linked resources.

# Migration guide: library API redesign

This is an application migration runbook for the resource-centric library API. It documents source-breaking changes and replacement paths; it is not a release announcement. The CLI was adapted only as required and is not redesigned here. No publication or live-service behavior is implied.

## 1. Update client setup and ownership

The nine top-level service clients have become five resources: `Videos`, `Channels`, `Playlists`, `Search`, and `Account`. `Ratings`, `Suggestions`, `Comments`, and `Feeds` are no longer top-level client properties; use the route table below.

```csharp
// Before
using var yt = new YouTubeClient(options);
var video = await yt.Videos.GetAsync(new VideoId("dQw4w9WgXcQ"));
```

```csharp
// After: strings accept an ID or URL where the overload is listed
using var yt = new YouTubeClient(options);
var video = await yt.Videos.GetAsync("https://www.youtube.com/watch?v=dQw4w9WgXcQ");
```

Both `YouTubeClient(YouTubeClientOptions? options = null)` and `YouTubeClient(HttpClient httpClient, YouTubeClientOptions? options = null)` are available. The supplied `HttpClient` remains caller-owned and is not disposed by the client. Because the overloads are unrelated reference types, `new YouTubeClient(null)` is ambiguous; use `new YouTubeClient()` or `new YouTubeClient(options: null)`. `IYouTubeClient` exposes `IVideosClient`, `IChannelsClient`, `IPlaylistsClient`, `ISearchClient`, and `IAccountClient`; use these interfaces, including nested `ICommentsClient` at `yt.Videos.Comments`, for DI and fakes. Concrete `YouTubeRatingsClient`, `YouTubeSuggestionsClient`, and `YouTubeFeedsClient` are removed; `YouTubeCommentsClient` remains but is exposed through the `ICommentsClient`-typed `Videos.Comments` property. Resource properties are interface-typed rather than concrete classes.

Ordinary `YouTubeClientOptions` settings stay top-level: `Language`, `Region`, `Authentication`, `BootstrapCacheFilePath`, `BootstrapCacheTtl`, and `TimeProvider`. The five low-level settings moved under `InnerTubeOptions`:

```csharp
// Before: low-level settings were top-level options
var oldOptions = new YouTubeClientOptions { VisitorData = visitor, RolloutToken = rollout,
    ProofOfOriginToken = po, AuthUser = authUser, PageId = pageId };
```

```csharp
// After
var options = new YouTubeClientOptions {
    InnerTube = new InnerTubeOptions { VisitorData = visitor, RolloutToken = rollout,
        ProofOfOriginToken = po, AuthUser = authUser, PageId = pageId }
};
```

`Authentication` remains a named cookie-credential object (`YouTubeCookieAuthentication`), not a string or ambient browser profile. Authenticated routes require the same account/profile credentials; authentication tokens can expire, so handle authentication failures and refresh credentials as appropriate. Continuations are exportable/importable with typed `Export()` / `Import()` across client lifetimes, but are transient protocol state and may expire. Model-attached interactive operations retain their original owner association; use a client fallback if that owner is disposed (which causes `ObjectDisposedException`) or the model is detached.

## 2. Move calls to their resource routes

Every ID-taking resource method with a `string` overload accepts a parsed ID or URL; typed value types remain supported. Do not assume a `string` overload exists where the table/API does not list one.

| Old route and call | Replacement |
|---|---|
| `yt.Ratings.GetAsync(videoId)` | `yt.Videos.GetRatingAsync(videoId)` |
| `yt.Ratings.SetAsync(videoId, rating)` | `yt.Videos.RateAsync(videoId, rating)`; for a fetched video, `video.LikeAsync()`, `DislikeAsync()`, or `ClearRatingAsync()` |
| `yt.Suggestions.GetAsync(query)` | `yt.Search.GetSuggestionsAsync(query)` |
| `yt.Comments.GetThreadsPageAsync(videoId, sort)` | `yt.Videos.Comments.GetThreadsPageAsync(videoId, sort)` |
| `yt.Comments.GetThreadsPageAsync(continuation)` | `yt.Videos.Comments.GetThreadsPageAsync(continuation)` |
| `yt.Comments.GetRepliesPageAsync(continuation)` | `yt.Videos.Comments.GetRepliesPageAsync(continuation)` |
| `yt.Comments.TranslateAsync(commentId, text, language)` | `yt.Videos.Comments.TranslateAsync(commentId, text, language)` |
| `yt.Comments.CreateCommentAsync(videoId, text)` | `yt.Videos.Comments.CreateAsync(videoId, text)` |
| `yt.Comments.CreateReplyAsync(replyAction, text)` | `comment.ReplyAsync(text)` or `yt.Videos.Comments.ReplyAsync(comment, text)` |
| `yt.Comments.UpdateCommentAsync(updateAction, text)` | `comment.EditAsync(text)` or `yt.Videos.Comments.EditAsync(comment, text)` |
| `yt.Comments.DeleteCommentAsync(deleteAction)` | `comment.DeleteAsync()` or `yt.Videos.Comments.DeleteAsync(comment)` |
| `yt.Comments.PerformActionAsync(likeAction)` | `comment.LikeAsync()` / `UnlikeAsync()` or client `LikeAsync(comment)` / `UnlikeAsync(comment)` |
| `yt.Feeds.GetHomePageAsync()` | `yt.Account.GetHomeFeedPageAsync()` |
| `yt.Feeds.GetHomePageAsync(continuation)` | `yt.Account.GetHomeFeedPageAsync(continuation)` |
| `yt.Feeds.GetSubscriptionsPageAsync()` | `yt.Account.GetSubscriptionsFeedPageAsync()` |
| `yt.Feeds.GetSubscriptionsPageAsync(continuation)` | `yt.Account.GetSubscriptionsFeedPageAsync(continuation)` |
| `yt.Feeds.GetSubscribedChannelsPageAsync()` | `yt.Account.GetSubscribedChannelsPageAsync()` |
| `yt.Feeds.GetSubscribedChannelsPageAsync(continuation)` | `yt.Account.GetSubscribedChannelsPageAsync(continuation)` |
| `yt.Feeds.GetHistoryPageAsync()` | `yt.Account.GetHistoryPageAsync()` |
| `yt.Feeds.GetHistoryPageAsync(continuation)` | `yt.Account.GetHistoryPageAsync(continuation)` |
| `yt.Account.SubscribeAsync(channelId)` / `UnsubscribeAsync(channelId)` | `yt.Channels.SubscribeAsync(channel)` / `UnsubscribeAsync(channel)` or `channel.SubscribeAsync()` / `UnsubscribeAsync()` |
| New: `yt.Videos.Comments.GetThreadsAsync(videoId, sort)` | Stream threads; no direct legacy equivalent |
| New: `yt.Videos.Comments.GetRepliesAsync(continuation)` | Stream replies; legacy exposed page retrieval |
| New: `yt.Videos.Comments.GetRepliesAsync(CommentThread)` | Fetch thread replies; no direct legacy equivalent |
| New: `yt.Videos.Comments.TranslateAsync(Comment, language)` | Translate fetched comment; use legacy ID/text overload for equivalent capability |


Translate without a fetched comment using `TranslateAsync(CommentId, text, targetLanguage)` or its string-ID overload. Mutating a JSON-deserialized comment requires re-fetching it to obtain hidden action tokens. A tokenless JSON comment can still be translated by ID/text.

### Account and channel identifiers

Account subscription mutations moved to `Channels` and take `ChannelReference` or `string` (handle, URL, or channel ID), rather than only `ChannelId`. `ChannelReference.FromId(channel.Id)` explicitly converts a `ChannelId` when code needs a typed reference. `yt.Channels.GetAsync`, channel video/playlist queries, subscribe, and unsubscribe accept `ChannelReference` or string forms. Client fallbacks are `yt.Channels.GetVideosAsync(channel, sort)`, `GetPlaylistsAsync(channel)`, `SubscribeAsync(channel)`, and `UnsubscribeAsync(channel)`.

### Feed, search, and continuation names

Initial and continuation page methods are paired as follows; continuation overloads take the corresponding continuation object returned in `Page.Next` (typed continuations support `Export()` / `Import()`):

| Account feed | Initial page | Next page | Stream all items |
|---|---|---|---|
| Home | `GetHomeFeedPageAsync()` | `GetHomeFeedPageAsync(HomeContinuation)` | `GetHomeFeedAsync()` |
| Subscriptions | `GetSubscriptionsFeedPageAsync()` | `GetSubscriptionsFeedPageAsync(SubscriptionsContinuation)` | `GetSubscriptionsFeedAsync()` |
| Subscribed channels | `GetSubscribedChannelsPageAsync()` | `GetSubscribedChannelsPageAsync(SubscribedChannelsContinuation)` | `GetSubscribedChannelsAsync()` |
| History | `GetHistoryPageAsync()` | `GetHistoryPageAsync(HistoryContinuation)` | `GetHistoryAsync()` |

Search: use `Search.GetPageAsync(query, kind)` or `GetPageAsync(SearchRequest)` for an initial page and `GetPageAsync(SearchContinuation)` for subsequent pages. `GetResultsAsync(query, kind)` and `GetResultsAsync(SearchRequest)` stream across pages. Channel videos and playlists expose initial-page, continuation-page, and async-stream forms (`GetVideosPageAsync(...)/GetVideosPageAsync(ChannelVideosContinuation)/GetVideosAsync(...)`; corresponding playlist methods use `ChannelPlaylistsContinuation`). Playlist item pages use `GetItemsPageAsync(playlistId)` and `GetItemsPageAsync(PlaylistItemsContinuation)`; stream with `GetItemsAsync(playlistId)`. Owned playlist pages use `GetMinePageAsync()` / `GetMinePageAsync(OwnedPlaylistsContinuation)` and stream with `GetMineAsync()`. Comment threads expose initial and continuation pages and an async stream; replies expose continuation page and stream forms. `GetRepliesAsync(CommentThread)` is new. Use `Page.Next` to obtain the next typed continuation. Account-feed async stream methods (`GetHomeFeedAsync`, `GetSubscriptionsFeedAsync`, `GetSubscribedChannelsAsync`, `GetHistoryAsync`) are new conveniences; legacy Feeds exposed page methods only.

Playlist creation accepts `CreatePlaylistRequest` or `(string title, PlaylistPrivacy privacy = Private, string? description = null, IEnumerable<VideoId>? initialVideos = null, ...)`. The request also exposes `InitialVideos` as an init property. Both forms can seed videos at creation. `AddVideoAsync` supports typed/string playlist and typed/string video IDs; `RemoveItemAsync` uses `PlaylistItemId`. A playlist item's occurrence ID may be null; handle that when removing.

## 3. Migrate model property and constructor usage

Full `Video`, `Channel`, and `Playlist` records are no longer wrappers around `.Summary`. Read their core properties directly (`Id`, `Title`, `Url`, `Thumbnails`, etc.): `video.Summary.Title` becomes `video.Title`, and likewise channel/playlist. `VideoSummary`, `ChannelSummary`, and `PlaylistSummary` implement the same respective read-only `IVideo`, `IChannel`, and `IPlaylist` contracts as their full models, so helpers can accept the interface when they only need shared properties.

This is a positional-record source break as well as a property move. Update constructor calls, positional patterns, tuple/deconstruction assignments, and `with` expressions to the new record constructor shape. `Video` now has positional fields `Id, Title, Channel, Duration, Url, Thumbnails, PublishedText, PublishedAt, IsShort, Statistics, Description, Keywords, UploadDate, LiveState`; `Channel` has `Id, Title, Handle, Url, Thumbnails, IsVerified, SubscriberCount, Description, Banners`; `Playlist` has `Id, Title, Url, Author, ItemCount, Thumbnails, Description, Privacy`. Remove the old nested summary argument/member and supply the flattened core fields. Record deconstruction follows these new positional fields; init-only non-positional progress remains a property. `VideoSummary` carries `PlaybackProgress` as an init property.

`Comment` no longer exposes raw `LikeAction`, `UnlikeAction`, `UpdateAction`, `DeleteAction`, or `ReplyAction` strings. Its public positional booleans are `IsLiked`, `CanReply`, `CanEdit`, `CanDelete`, `CanLike` after the existing comment metadata. Change positional construction/deconstruction and patterns accordingly; the old action token is not a substitute for a bool. The tokens are internal and JSON-ignored. `CommentThread.TopLevel` is now `TopLevelComment`; update property access and positional construction/deconstruction. A `CommentThread` still carries reply count, initial replies, and optional next-replies continuation.

`Page<TItem,TContinuation>.PlaybackProgress` (the per-video dictionary side channel) was removed. `Page` is items plus `Next`; progress travels on each applicable video object: `Video`, `VideoSummary`, `VideoSearchResult`, `VideoFeedItem`, or `PlaylistItem`. Read progress from each item rather than joining by ID; wrapper progress fields themselves are unchanged.

## 4. Fluent models and stateless client fallbacks

Models obtained from the client have internal, JSON-ignored owner/action state. This state is not a primary-constructor field: it does not participate in record equality or hash codes and is not serialized. A `with` copy preserves the original owner and hidden tokens/endpoints. A manually constructed or JSON-deserialized copy is detached and has no such state. Detached-model fluent calls throw `InvalidOperationException` with guidance to use the corresponding client API.

The model conveniences and their client equivalents are:

- `Video`: details are already loaded; `GetStreamManifestAsync`, `GetTranscriptTracksAsync`, `GetTranscriptAsync`, `GetCommentsAsync`, `LikeAsync`, `DislikeAsync`, `ClearRatingAsync`, and `CreatePlaybackTracker`. Use `yt.Videos` and `yt.Videos.Comments` for fallback operations.
- `VideoSummary`: `GetDetailsAsync` and `GetStreamManifestAsync`, via `yt.Videos`.
- `Comment`: `ReplyAsync`, `EditAsync`, `DeleteAsync`, `LikeAsync`, `UnlikeAsync`, `TranslateAsync`; corresponding methods on `yt.Videos.Comments` take the model. Translation additionally has ID/text fallback.
- `CommentThread`: `GetRepliesAsync`, via `yt.Videos.Comments.GetRepliesAsync(thread)`.
- `Channel` and `ChannelSummary`: `GetVideosAsync`, `GetPlaylistsAsync`, `SubscribeAsync`, `UnsubscribeAsync`; use `yt.Channels` for fallback.
- `Playlist` and `PlaylistSummary`: `GetItemsAsync`, `AddVideoAsync`, `RemoveItemAsync`, `DeleteAsync`; use `yt.Playlists` for fallback.

Use client methods when models came from JSON, were retained beyond their owner's lifetime, or should operate using a different client/session. For mutations requiring hidden comment action tokens, the client fallback still needs a token-bearing fetched `Comment` (except translation by ID/text).

## 5. Playback tracking and stream API
`Video.PlaybackTracking` and public raw `PlaybackTrackingInfo` endpoint URLs are removed from the model contract. Create one library-owned tracker per playback and report player lifecycle events:

```csharp
// Create once per playback; callbacks report actual player event values with it.
var tracker = video.CreatePlaybackTracker();
await tracker.ReportPlaybackStartAsync(cancellationToken);
await tracker.ReportProgressAsync(position: currentPosition,
    duration: knownDuration, isPlaying: isPlaying, cancellationToken: cancellationToken);
// When playback completes:
await tracker.ReportCompletedAsync(knownDuration, cancellationToken);
```

`ReportProgressAsync(TimeSpan position, TimeSpan? duration = null, bool isPlaying = true, CancellationToken cancellationToken = default)` communicates actual position and playback state; report completion with the known duration. `CreatePlaybackTracker` is also available at `yt.Videos.CreatePlaybackTracker(video)`. Tracker methods return `Task`; they own the playback nonce and protocol requests, so callers should not recreate videostats URLs or nonce handling. If YouTube supplied no tracking endpoints, reporting gracefully does nothing. Tracker requests use the owning session's transport/auth context.

Stream manifest resolution remains available through `yt.Videos.GetStreamManifestAsync(id)` or `video.GetStreamManifestAsync()`. It returns stream/caption metadata for application playback; downloading or muxing media is not provided by this API. Transcript tracks and transcript retrieval remain under `yt.Videos` (or the video fluent methods).

## 6. Serialized DTOs, CLI output, and persisted cache

Interactive owner references, action tokens, and playback endpoints are `[JsonIgnore]`; adding fluent methods does not serialize client/session state or alter record equality/hash codes. A `with` expression copies hidden owner/tokens/endpoints from its source, although those values remain absent from JSON. The intentional serialized contract changes are flattened `Video`/`Channel`/`Playlist` properties, removal of nested `Summary`, removal of raw comment action tokens and playback URLs, `Comment` capability flags, `CommentThread.TopLevelComment`, per-item playback progress, and page shape without the progress dictionary. Update application DTOs, source-generated `System.Text.Json` metadata, snapshots, and CLI consumers. Migrate persisted old JSON with a schema bump or explicit transform: move/flatten old `Summary` fields, rename old thread `TopLevel` to `TopLevelComment`, move progress onto the matching video-bearing item, and strip obsolete raw action tokens/playback URLs. If a safe transform cannot reconstruct current structures, discard and re-fetch those records. Transformed/tokenless comments cannot regain action tokens; re-fetch before mutation.

Bootstrap metadata persistence is separate from model JSON: `BootstrapCacheFilePath` and `BootstrapCacheTtl` remain the ordinary options for the bootstrap cache. Preserve/use that cache through these options; it is not a continuation or playback-session store. Typed continuations intentionally support `Export()` / `Import()` across client lifetimes; they may be persisted and resumed, though tokens can expire and profile/auth context must remain appropriate.

The CLI was adapted only as needed for the library redesign. Its serialized DTO/command output is not a compatibility guarantee for application storage; audit any code that consumes CLI JSON or persisted CLI records against the changed model fields and page shape.

## 7. Additive conveniences and unchanged capabilities

Common ID-taking methods add string ID/URL overloads alongside typed IDs. This includes video get/stream/progress/transcript/rating/rate; channel get/videos/playlists/subscription actions; playlist get/delete/add-video (playlist-item listing is typed-ID); and comment thread/create/translation-by-ID methods listed above. Transcript APIs accept `TranscriptTrackId` or string track IDs. Search accepts a query string as well as `SearchRequest`. `ChannelReference.FromId(ChannelId)` bridges a raw channel ID into the richer reference type.

Paged clients provide explicit `Get...PageAsync` continuation APIs and async-enumerable convenience APIs for multi-page results. Typed continuations expose `Export()` / `Import()` for transfer across client lifetimes; validity is not indefinite. Ordinary search, feeds, channel tabs, owned playlist and playlist-item listing, comments, and video stream/transcript/progress capabilities remain represented in the new routes.

YouTube's Most replayed timeline is available on `Video.ReplayHeatmap` without an extra metadata request. Use `Videos.GetReplayHeatmapAsync` to fetch it on its own. The model preserves source segments and highlights separately from the derived highest-intensity segment. `ytapi video heatmap` supports text, JSON, and timestamp inspection; `ytapi download --write-metadata` archives the timeline in the video metadata sidecar when available.

## 8. Migration verification checklist

- [ ] Replace all top-level `Ratings`, `Suggestions`, `Comments`, and `Feeds` references with resource routes; compile against the client interfaces.
- [ ] Migrate every initial and continuation page call, plus stream consumers; verify cancellation tokens are still passed through.
- [ ] Update account subscription calls to `Channels` and handle/URL/ID `ChannelReference` inputs; use `ChannelReference.FromId` for existing `ChannelId` values.
- [ ] Update playlist creation if seeding initial videos, and migrate add/remove operations to current ID types/overloads.
- [ ] Replace `.Summary` access and update constructor calls, positional patterns, deconstruction, and `with` usage for flattened records and comment/thread records.
- [ ] Move playback progress lookup from `Page` to each video-bearing item; verify wrappers retain their own progress fields.
- [ ] Replace raw playback URL dispatch with tracker start/progress/completion reports using actual player position, duration, and playing/completion events.
- [ ] Update JSON source-generation contexts, DTO mappings, fixtures/snapshots, persisted comment and tracking data, and CLI JSON consumers; verify old tokenless comments are re-fetched before mutation.
- [ ] Keep credentials aligned to the same authenticated profile; account for token expiry, and export/import typed continuations when transferring sessions (re-fetch if expired/invalid).
- [ ] Smoke-check anonymous and authenticated flows appropriate to the app, comment translation versus mutation, and disposal/error handling. This checklist is for application verification; this guide makes no claim of live-service proof.
