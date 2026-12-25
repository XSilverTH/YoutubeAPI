using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Comments;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.Videos;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Infrastructure;

internal readonly record struct ModelState<T>(T Value)
{
    public bool Equals(ModelState<T> other) => true;

    public override int GetHashCode() => 0;
}

internal static class ModelBinding
{
    internal static YouTubeClient RequireClient(this ModelState<YouTubeClient?> owner)
    {
        var client = owner.Value ?? throw new InvalidOperationException(
            "This instance is not bound to a YouTubeClient. Use the corresponding YouTubeClient method instead.");
        client.ThrowIfDisposed();
        return client;
    }

    internal static T Attach<T>(YouTubeClient? owner, T item) where T : class
    {
        if (owner is null)
            return item;

        switch (item)
        {
            case Video video:
                video.Owner = new ModelState<YouTubeClient?>(owner);
                Attach(owner, video.Channel);
                foreach (var ch in video.Channels) Attach(owner, ch);
                if (video.Interactivity.Cards is { } cards)
                    foreach (var card in cards.Items)
                        if (card.Destination is { } destination) destination.Owner = new(owner);
                if (video.Interactivity.EndScreen is { } screen)
                    foreach (var element in screen.Elements)
                        if (element.Destination is { } destination) destination.Owner = new(owner);
                if (video.CachedSuggestions.Value is { } cachedSuggestions)
                    Attach(owner, cachedSuggestions);
                break;
            case VideoSuggestions suggestions:
                if (suggestions.Autoplay is { } autoplay)
                    Attach(owner, autoplay);
                if (suggestions.Cards is { } suggestionCards)
                    foreach (var card in suggestionCards.Items)
                        if (card.Destination is { } destination) destination.Owner = new(owner);
                if (suggestions.EndScreen is { } suggestionScreen)
                    foreach (var element in suggestionScreen.Elements)
                        if (element.Destination is { } destination) destination.Owner = new(owner);
                foreach (var promo in suggestions.FeaturedPromotions)
                    if (promo.Destination is { } destination) destination.Owner = new(owner);
                if (suggestions.AfterVideo is { } afterVideo)
                    Attach(owner, afterVideo);
                Attach(owner, suggestions.Sidebar);
                if (suggestions.LinkedVideo is { } linkedVideo)
                    linkedVideo.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case AutoplaySuggestion autoplaySuggestion:
                Attach(owner, autoplaySuggestion.Video);
                break;
            case PostVideoSuggestions postVideoSuggestions:
                foreach (var suggestionItem in postVideoSuggestions.Items)
                    Attach(owner, suggestionItem);
                break;
            case SidebarSuggestions sidebarSuggestions:
                sidebarSuggestions.Owner = new ModelState<YouTubeClient?>(owner);
                foreach (var suggestionItem in sidebarSuggestions.Items)
                    Attach(owner, suggestionItem);
                foreach (var filter in sidebarSuggestions.Filters)
                    filter.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case RelatedSuggestionFilter relatedFilter:
                relatedFilter.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case SuggestedVideo suggestedVideo:
                Attach(owner, suggestedVideo.Video);
                break;
            case SuggestedPlaylist suggestedPlaylist:
                Attach(owner, suggestedPlaylist.Playlist);
                break;
            case RelatedVideoLink relatedVideoLink:
                relatedVideoLink.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case VideoSummary summary:
                summary.Owner = new ModelState<YouTubeClient?>(owner);
                Attach(owner, summary.Channel);
                foreach (var ch in summary.Channels) Attach(owner, ch);
                break;
            case Channel channel:
                channel.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case ChannelSummary channelSummary:
                channelSummary.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case Playlist playlist:
                playlist.Owner = new ModelState<YouTubeClient?>(owner);
                if (playlist.Author is not null) Attach(owner, playlist.Author);
                foreach (var view in playlist.Views)
                    view.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case PlaylistSummary playlistSummary:
                playlistSummary.Owner = new ModelState<YouTubeClient?>(owner);
                if (playlistSummary.Author is not null) Attach(owner, playlistSummary.Author);
                break;
            case PlaylistItem playlistItem:
                playlistItem.Owner = new ModelState<YouTubeClient?>(owner);
                if (playlistItem.Video is not null) Attach(owner, playlistItem.Video);
                break;
            case PlaylistView playlistView:
                playlistView.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case PlaylistMembership playlistMembership:
                playlistMembership.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case VideoSearchResult videoSearch:
                Attach(owner, videoSearch.Video);
                break;
            case ChannelSearchResult channelSearch:
                Attach(owner, channelSearch.Channel);
                break;
            case PlaylistSearchResult playlistSearch:
                Attach(owner, playlistSearch.Playlist);
                break;
            case VideoFeedItem videoFeed:
                Attach(owner, videoFeed.Video);
                break;
            case ChannelFeedItem channelFeed:
                Attach(owner, channelFeed.Channel);
                break;
            case PlaylistFeedItem playlistFeed:
                Attach(owner, playlistFeed.Playlist);
                break;
            case PostFeedItem postFeed:
                Attach(owner, postFeed.Post);
                break;
            case Post post:
                post.Owner = new ModelState<YouTubeClient?>(owner);
                Attach(owner, post.Author);
                switch (post.Attachment)
                {
                    case PollPostAttachment poll:
                        foreach (var choice in poll.Choices)
                            choice.Owner = new ModelState<YouTubeClient?>(owner);
                        break;
                    case QuizPostAttachment quiz:
                        foreach (var choice in quiz.Choices)
                            choice.Owner = new ModelState<YouTubeClient?>(owner);
                        break;
                    case VideoPostAttachment videoAttachment:
                        Attach(owner, videoAttachment.Video);
                        break;
                    case PlaylistPostAttachment playlistAttachment:
                        Attach(owner, playlistAttachment.Playlist);
                        break;
                    case SharedPostAttachment sharedAttachment:
                        Attach(owner, sharedAttachment.OriginalPost);
                        break;
                }
                break;
            case HistoryEntry history:
                Attach(owner, history.Item);
                break;
            case Notification notification:
                notification.Owner = new ModelState<YouTubeClient?>(owner);
                if (notification.Target is not null)
                    notification.Target.Owner = new ModelState<YouTubeClient?>(owner);
                break;
            case CommentThread thread:
                thread.Owner = new ModelState<YouTubeClient?>(owner);
                Attach(owner, thread.TopLevelComment);
                foreach (var reply in thread.Replies) Attach(owner, reply);
                break;
            case Comment comment:
                comment.Owner = new ModelState<YouTubeClient?>(owner);
                foreach (var reply in comment.Replies) Attach(owner, reply);
                break;
            case LiveStreamManifest liveManifest:
                liveManifest.Owner = new ModelState<YouTubeClient?>(owner);
                break;
        }

        return item;
    }

    internal static Page<TItem, TContinuation> AttachPage<TItem, TContinuation>(
        YouTubeClient? owner,
        Page<TItem, TContinuation> page)
        where TItem : class
        where TContinuation : class
    {
        if (owner is null)
            return page;

        foreach (var item in page.Items)
            Attach(owner, item);
        return page;
    }
}
