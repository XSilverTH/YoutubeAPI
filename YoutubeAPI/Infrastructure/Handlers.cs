using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal interface IYouTubeVideosHandler
{
    Task<Video> GetAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<VideoSuggestions> GetSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<AutoplaySuggestion?> GetAutoplayAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<PostVideoSuggestions?> GetAfterVideoSuggestionsAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(RelatedSuggestionFilter filter, CancellationToken cancellationToken);
    Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>> GetRelatedPageAsync(RelatedSuggestionsContinuation continuation, CancellationToken cancellationToken);
    Task<VideoReplayHeatmap?> GetReplayHeatmapAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<StreamManifest> GetStreamManifestAsync(VideoId videoId, bool enableExperimentalFastStartup, CancellationToken cancellationToken);
    Task<StoryboardManifest> GetStoryboardManifestAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<VideoPlaybackProgress?> GetPlaybackProgressAsync(VideoId videoId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TranscriptTrack>> GetTranscriptTracksAsync(VideoId videoId, CancellationToken cancellationToken);

    Task<Transcript> GetTranscriptAsync(VideoId videoId, TranscriptTrackId trackId,
        CancellationToken cancellationToken);
}

internal interface IYouTubeSearchHandler
{
    Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchRequest request,
        CancellationToken cancellationToken);

    Task<Page<SearchResult, SearchContinuation>> GetPageAsync(SearchContinuation continuation,
        CancellationToken cancellationToken);
}

internal interface IYouTubeSuggestionsHandler
{
    Task<IReadOnlyList<string>> GetAsync(string query, CancellationToken cancellationToken);
}

internal interface IYouTubeChannelsHandler
{
    Task<Channel> GetAsync(ChannelReference channel, CancellationToken cancellationToken);

    Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(ChannelReference channel,
        ChannelVideoSort sort, CancellationToken cancellationToken);

    Task<Page<VideoSummary, ChannelVideosContinuation>> GetVideosPageAsync(ChannelVideosContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(ChannelReference channel,
        ChannelVideoSort sort, CancellationToken cancellationToken);

    Task<Page<VideoSummary, ChannelLiveStreamsContinuation>> GetLiveStreamsPageAsync(
        ChannelLiveStreamsContinuation continuation, CancellationToken cancellationToken);

    Task<Video?> GetActiveLiveStreamAsync(ChannelReference channel, CancellationToken cancellationToken);

    Task<IReadOnlyList<VideoSummary>> GetActiveLiveStreamsAsync(ChannelReference channel,
        CancellationToken cancellationToken);

    Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(ChannelReference channel,
        CancellationToken cancellationToken);

    Task<Page<PlaylistSummary, ChannelPlaylistsContinuation>> GetPlaylistsPageAsync(
        ChannelPlaylistsContinuation continuation, CancellationToken cancellationToken);

    Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        ChannelReference channel, CancellationToken cancellationToken);

    Task<Page<ChannelSummary, FeaturedChannelsContinuation>> GetFeaturedChannelsPageAsync(
        FeaturedChannelsContinuation continuation, CancellationToken cancellationToken);

    Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(ChannelReference channel,
        CancellationToken cancellationToken);

    Task<Page<Post, ChannelPostsContinuation>> GetPostsPageAsync(ChannelPostsContinuation continuation,
        CancellationToken cancellationToken);
}

internal interface IYouTubePostsHandler
{
    Task<Post> GetAsync(PostId postId, CancellationToken cancellationToken);

    Task<Page<Post, ChannelPostsContinuation>> GetChannelPostsPageAsync(ChannelReference channel,
        CancellationToken cancellationToken);

    Task<Page<Post, ChannelPostsContinuation>> GetChannelPostsPageAsync(ChannelPostsContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(PostId postId, CommentSort sort,
        CancellationToken cancellationToken);

    Task<Page<CommentThread, PostCommentThreadsContinuation>> GetCommentsPageAsync(
        PostCommentThreadsContinuation continuation, CancellationToken cancellationToken);

    Task<Comment> CreateCommentAsync(PostId postId, string text, CancellationToken cancellationToken);

    Task PerformActionAsync(string action, CancellationToken cancellationToken);
}

internal interface IYouTubePlaylistsHandler
{
    Task<Playlist> GetAsync(PlaylistId playlistId, CancellationToken cancellationToken);

    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistId playlistId,
        CancellationToken cancellationToken);

    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistView view,
        CancellationToken cancellationToken);

    Task<Page<PlaylistItem, PlaylistItemsContinuation>> GetItemsPageAsync(PlaylistItemsContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(CancellationToken cancellationToken);

    Task<Page<PlaylistSummary, OwnedPlaylistsContinuation>> GetMinePageAsync(OwnedPlaylistsContinuation continuation,
        CancellationToken cancellationToken);

    Task<PlaylistId> CreateAsync(CreatePlaylistRequest request, CancellationToken cancellationToken);
    Task UpdateAsync(PlaylistId playlistId, UpdatePlaylistRequest request, CancellationToken cancellationToken);
    Task DeleteAsync(PlaylistId playlistId, CancellationToken cancellationToken);
    Task AddVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AddedPlaylistItem>> AddVideosAsync(PlaylistId playlistId, IReadOnlyList<VideoId> videoIds, bool allowDuplicates, CancellationToken cancellationToken);
    Task AddPlaylistAsync(PlaylistId playlistId, PlaylistId sourcePlaylistId, CancellationToken cancellationToken);
    Task RemoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken);
    Task RemoveItemsAsync(PlaylistId playlistId, IReadOnlyList<PlaylistItemId> itemIds, CancellationToken cancellationToken);
    Task RemoveVideoAsync(PlaylistId playlistId, VideoId videoId, CancellationToken cancellationToken);
    Task RemoveVideosAsync(PlaylistId playlistId, IReadOnlyList<VideoId> videoIds, CancellationToken cancellationToken);
    Task MoveItemBeforeAsync(PlaylistId playlistId, PlaylistItemId itemId, PlaylistItemId beforeItemId, CancellationToken cancellationToken);
    Task MoveItemAfterAsync(PlaylistId playlistId, PlaylistItemId itemId, PlaylistItemId afterItemId, CancellationToken cancellationToken);
    Task MoveItemToTopAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken);
    Task MoveItemToBottomAsync(PlaylistId playlistId, PlaylistItemId itemId, CancellationToken cancellationToken);
    Task MoveItemAsync(PlaylistId playlistId, PlaylistItemId itemId, int targetPosition, CancellationToken cancellationToken);
    Task<IReadOnlyList<AddedPlaylistItem>> EditAsync(PlaylistId playlistId, IReadOnlyList<PlaylistEditOperation> operations, CancellationToken cancellationToken);
    Task SaveAsync(PlaylistId playlistId, CancellationToken cancellationToken);
    Task UnsaveAsync(PlaylistId playlistId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PlaylistMembership>> GetMembershipsAsync(IReadOnlyList<VideoId> videoIds, CancellationToken cancellationToken);
}

internal interface IYouTubeCommentsHandler
{
    Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(VideoId videoId, CommentSort sort,
        CancellationToken cancellationToken);

    Task<Page<CommentThread, CommentThreadsContinuation>> GetThreadsPageAsync(CommentThreadsContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<Comment, CommentRepliesContinuation>> GetRepliesPageAsync(CommentRepliesContinuation continuation,
        CancellationToken cancellationToken);

    Task<string> TranslateAsync(CommentId commentId, string text, string? targetLanguage,
        CancellationToken cancellationToken);

    Task<string> TranslateAsync(Comment comment, string? targetLanguage, CancellationToken cancellationToken);

    Task PerformActionAsync(string action, CancellationToken cancellationToken);

    Task<Comment> CreateCommentAsync(VideoId videoId, string text, CancellationToken cancellationToken);

    Task<Comment> CreateReplyAsync(string replyAction, string text, CancellationToken cancellationToken);

    Task<Comment> UpdateCommentAsync(string updateAction, string text, CancellationToken cancellationToken);
}

internal interface IYouTubeFeedsHandler
{
    Task<Page<FeedItem, HomeContinuation>> GetHomePageAsync(CancellationToken cancellationToken);

    Task<Page<FeedItem, HomeContinuation>> GetHomePageAsync(HomeContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsPageAsync(CancellationToken cancellationToken);

    Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsPageAsync(SubscriptionsContinuation continuation,
        CancellationToken cancellationToken);

    Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(
        CancellationToken cancellationToken);

    Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(
        SubscribedChannelsContinuation continuation, CancellationToken cancellationToken);

    Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(CancellationToken cancellationToken);

    Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(HistoryContinuation continuation,
        CancellationToken cancellationToken);
}

internal interface IYouTubeAccountHandler
{
    Task<Profile> GetProfileAsync(CancellationToken cancellationToken);
    Task SubscribeAsync(ChannelReference channel, CancellationToken cancellationToken);
    Task UnsubscribeAsync(ChannelReference channel, CancellationToken cancellationToken);
    Task RemoveHistoryEntryAsync(HistoryEntryId entryId, CancellationToken cancellationToken);
    Task ClearHistoryAsync(CancellationToken cancellationToken);
}

internal interface IYouTubeNotificationsHandler
{
    Task<int> GetUnreadCountAsync(CancellationToken cancellationToken);
    Task<Page<Notification, NotificationsContinuation>> GetPageAsync(CancellationToken cancellationToken);

    Task<Page<Notification, NotificationsContinuation>> GetPageAsync(
        NotificationsContinuation continuation,
        CancellationToken cancellationToken);

    Task PerformActionAsync(NotificationAction action, CancellationToken cancellationToken);
}

internal interface IYouTubeRatingsHandler
{
    Task<VideoRating> GetAsync(VideoId videoId, CancellationToken cancellationToken);
    Task SetAsync(VideoId videoId, VideoRating rating, CancellationToken cancellationToken);
}