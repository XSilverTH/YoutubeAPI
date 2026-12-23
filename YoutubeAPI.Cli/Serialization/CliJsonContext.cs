using System.Text.Json.Serialization;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Converters;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.Videos;
using YoutubeAPI.Models.Hype;

namespace YoutubeAPI.Cli.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters =
    [
        typeof(VideoIdJsonConverter),
        typeof(ChannelIdJsonConverter),
        typeof(ChannelReferenceJsonConverter),
        typeof(PlaylistIdJsonConverter),
        typeof(PlaylistItemIdJsonConverter),
        typeof(HistoryEntryIdJsonConverter),
        typeof(NotificationIdJsonConverter),
        typeof(CommentIdJsonConverter),
        typeof(PostIdJsonConverter),
        typeof(TranscriptTrackIdJsonConverter),
        typeof(CommentRepliesContinuationJsonConverter),
        typeof(RelatedSuggestionsContinuationJsonConverter),
        typeof(JsonStringEnumConverter<VideoRating>),
        typeof(JsonStringEnumConverter<PostVoteStatus>),
        typeof(JsonStringEnumConverter<SearchKind>),
        typeof(JsonStringEnumConverter<PlaylistPrivacy>),
        typeof(JsonStringEnumConverter<PlaylistKind>),
        typeof(JsonStringEnumConverter<PlaylistMembershipStatus>),
        typeof(JsonStringEnumConverter<LiveBroadcastState>),
        typeof(JsonStringEnumConverter<CommentSort>),
        typeof(JsonStringEnumConverter<ChannelVideoSort>),
        typeof(JsonStringEnumConverter<DownloadState>),
        typeof(JsonStringEnumConverter<FreeHypeStatus>),
        typeof(JsonStringEnumConverter<LiveLatencyMode>),
        typeof(JsonStringEnumConverter<LiveChatMode>),
        typeof(JsonStringEnumConverter<LiveStreamProtocol>),
    ])]
[JsonSerializable(typeof(HypeShelfOutput[]))]
[JsonSerializable(typeof(HypeChartEntry[]))]
[JsonSerializable(typeof(HypeAvailabilityOutput))]
[JsonSerializable(typeof(HypeFreeOutput))]
[JsonSerializable(typeof(HypeBadge))]
[JsonSerializable(typeof(Video))]
[JsonSerializable(typeof(VideoInteractivity))]
[JsonSerializable(typeof(VideoSuggestions))]
[JsonSerializable(typeof(VideoSuggestionsAtTime))]
[JsonSerializable(typeof(AutoplaySuggestion))]
[JsonSerializable(typeof(PostVideoSuggestions))]
[JsonSerializable(typeof(SidebarSuggestions))]
[JsonSerializable(typeof(RelatedSuggestionFilter))]
[JsonSerializable(typeof(VideoSuggestionItem))]
[JsonSerializable(typeof(SuggestedVideo))]
[JsonSerializable(typeof(SuggestedPlaylist))]
[JsonSerializable(typeof(FeaturedPromotion))]
[JsonSerializable(typeof(RelatedVideoLink))]
[JsonSerializable(typeof(RelatedSuggestionsContinuation))]
[JsonSerializable(typeof(VideoAutoplayResult))]
[JsonSerializable(typeof(VideoAfterVideoResult))]
[JsonSerializable(typeof(VideoSuggestionsAtResult))]
[JsonSerializable(typeof(PageEnvelope<VideoSuggestionItem>))]
[JsonSerializable(typeof(VideoSummary))]
[JsonSerializable(typeof(Channel))]
[JsonSerializable(typeof(ChannelSummary))]
[JsonSerializable(typeof(Playlist))]
[JsonSerializable(typeof(PlaylistSummary))]
[JsonSerializable(typeof(PlaylistItem))]
[JsonSerializable(typeof(PlaylistView))]
[JsonSerializable(typeof(PlaylistMembership))]
[JsonSerializable(typeof(IReadOnlyList<PlaylistMembership>))]
[JsonSerializable(typeof(List<PlaylistMembership>))]
[JsonSerializable(typeof(AddedPlaylistItem))]
[JsonSerializable(typeof(IReadOnlyList<AddedPlaylistItem>))]
[JsonSerializable(typeof(TranscriptTrack))]
[JsonSerializable(typeof(TranscriptCue))]
[JsonSerializable(typeof(Transcript))]
[JsonSerializable(typeof(SearchResult))]
[JsonSerializable(typeof(VideoSearchResult))]
[JsonSerializable(typeof(ChannelSearchResult))]
[JsonSerializable(typeof(PlaylistSearchResult))]
[JsonSerializable(typeof(FeedItem))]
[JsonSerializable(typeof(VideoFeedItem))]
[JsonSerializable(typeof(ChannelFeedItem))]
[JsonSerializable(typeof(PlaylistFeedItem))]
[JsonSerializable(typeof(PostFeedItem))]
[JsonSerializable(typeof(Post))]
[JsonSerializable(typeof(PostTextRun))]
[JsonSerializable(typeof(PostAttachment))]
[JsonSerializable(typeof(ImagePostAttachment))]
[JsonSerializable(typeof(MultiImagePostAttachment))]
[JsonSerializable(typeof(PollPostAttachment))]
[JsonSerializable(typeof(PollChoice))]
[JsonSerializable(typeof(QuizPostAttachment))]
[JsonSerializable(typeof(QuizChoice))]
[JsonSerializable(typeof(VideoPostAttachment))]
[JsonSerializable(typeof(PlaylistPostAttachment))]
[JsonSerializable(typeof(SharedPostAttachment))]
[JsonSerializable(typeof(UnknownPostAttachment))]
[JsonSerializable(typeof(CommentThread))]
[JsonSerializable(typeof(Comment))]
[JsonSerializable(typeof(CommentRepliesContinuation))]
[JsonSerializable(typeof(CommentAuthor))]
[JsonSerializable(typeof(HistoryEntry))]
[JsonSerializable(typeof(Notification))]
[JsonSerializable(typeof(NotificationTarget))]
[JsonSerializable(typeof(VideoNotificationTarget))]
[JsonSerializable(typeof(PostNotificationTarget))]
[JsonSerializable(typeof(ChannelNotificationTarget))]
[JsonSerializable(typeof(PlaylistNotificationTarget))]
[JsonSerializable(typeof(UrlNotificationTarget))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(Thumbnail))]
[JsonSerializable(typeof(VideoStatistics))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(List<TranscriptTrack>))]
[JsonSerializable(typeof(IReadOnlyList<TranscriptTrack>))]
[JsonSerializable(typeof(PageEnvelope<SearchResult>))]
[JsonSerializable(typeof(PageEnvelope<VideoSummary>))]
[JsonSerializable(typeof(PageEnvelope<PlaylistSummary>))]
[JsonSerializable(typeof(PageEnvelope<PlaylistItem>))]
[JsonSerializable(typeof(PageEnvelope<CommentThread>))]
[JsonSerializable(typeof(PageEnvelope<Comment>))]
[JsonSerializable(typeof(PageEnvelope<FeedItem>))]
[JsonSerializable(typeof(PageEnvelope<ChannelSummary>))]
[JsonSerializable(typeof(PageEnvelope<HistoryEntry>))]
[JsonSerializable(typeof(PageEnvelope<Notification>))]
[JsonSerializable(typeof(PageEnvelope<Post>))]
[JsonSerializable(typeof(NdjsonContinuationControl))]
[JsonSerializable(typeof(CliError))]
[JsonSerializable(typeof(CliErrorEnvelope))]
[JsonSerializable(typeof(PlaylistCreateResult))]
[JsonSerializable(typeof(PlaylistActionResult))]
[JsonSerializable(typeof(AccountActionResult))]
[JsonSerializable(typeof(HistoryActionResult))]
[JsonSerializable(typeof(NotificationCountResult))]
[JsonSerializable(typeof(NotificationActionResult))]
[JsonSerializable(typeof(RatingActionResult))]
[JsonSerializable(typeof(RatingGetResult))]
[JsonSerializable(typeof(StoryboardManifest))]
[JsonSerializable(typeof(Storyboard))]
[JsonSerializable(typeof(StoryboardFileResult))]
[JsonSerializable(typeof(StreamManifest))]
[JsonSerializable(typeof(MuxedStreamInfo))]
[JsonSerializable(typeof(VideoStreamInfo))]
[JsonSerializable(typeof(AudioStreamInfo))]
[JsonSerializable(typeof(ClosedCaptionTrack))]
[JsonSerializable(typeof(VideoPlaybackProgress))]
[JsonSerializable(typeof(VideoProgressResult))]
[JsonSerializable(typeof(VideoReplayHeatmapResult))]
[JsonSerializable(typeof(CliConfig))]
[JsonSerializable(typeof(CommentActionResult))]
[JsonSerializable(typeof(PostActionResult))]
[JsonSerializable(typeof(TranslateResult))]
[JsonSerializable(typeof(DownloadOutputResult))]
[JsonSerializable(typeof(DownloadOutputProgress))]
[JsonSerializable(typeof(DownloadOutputJobProgress))]
[JsonSerializable(typeof(DownloadState))]
[JsonSerializable(typeof(DownloadNdjsonLine))]
[JsonSerializable(typeof(DownloadResult))]
[JsonSerializable(typeof(LiveBroadcastDetails))]
[JsonSerializable(typeof(LiveStatusSnapshot))]
[JsonSerializable(typeof(LiveMetadataUpdate))]
[JsonSerializable(typeof(IReadOnlyList<LiveMetadataUpdate>))]
[JsonSerializable(typeof(LiveStreamManifest))]
[JsonSerializable(typeof(LiveVideoVariant))]
[JsonSerializable(typeof(LiveAudioVariant))]
[JsonSerializable(typeof(LiveMediaPlaylist))]
[JsonSerializable(typeof(LiveMediaSegment))]
[JsonSerializable(typeof(LiveChatEvent))]
[JsonSerializable(typeof(IReadOnlyList<LiveChatEvent>))]
[JsonSerializable(typeof(LiveChatTextMessage))]
[JsonSerializable(typeof(LiveChatSuperChat))]
[JsonSerializable(typeof(LiveChatSuperSticker))]
[JsonSerializable(typeof(LiveChatMembership))]
[JsonSerializable(typeof(LiveChatGiftMembership))]
[JsonSerializable(typeof(LiveChatPinnedMessage))]
[JsonSerializable(typeof(LiveChatBannerRemoved))]
[JsonSerializable(typeof(LiveChatMessageDeleted))]
[JsonSerializable(typeof(LiveChatAuthorMessagesDeleted))]
[JsonSerializable(typeof(LiveChatModeChanged))]
[JsonSerializable(typeof(LiveChatPollUpdate))]
[JsonSerializable(typeof(LiveChatPollClosed))]
[JsonSerializable(typeof(LiveChatSystemNotice))]
[JsonSerializable(typeof(LiveChatAuthor))]
[JsonSerializable(typeof(LiveChatBadge))]
[JsonSerializable(typeof(LiveChatEmoji))]
[JsonSerializable(typeof(LiveChatMessageRun))]
[JsonSerializable(typeof(LiveChatColors))]
[JsonSerializable(typeof(LiveChatPollChoice))]
[JsonSerializable(typeof(LiveChatArchiveResult))]
[JsonSerializable(typeof(LiveChatSendResult))]
[JsonSerializable(typeof(IReadOnlyList<VideoSummary>))]
public sealed partial class CliJsonContext : JsonSerializerContext;