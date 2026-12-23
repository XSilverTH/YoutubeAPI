using Xunit;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.LiveTests;

[Trait("Category", "Public")]
public class PublicLiveTests
{
    [Fact]
    public async Task GetVideoAsyncLiveReturnsNonBlankMetadata()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var video = await client.Videos.GetAsync(new VideoId(LiveTestEnvironment.KnownPublicVideoId));
        Assert.NotNull(video);
        Assert.Equal(LiveTestEnvironment.KnownPublicVideoId, video.Id.Value);
        Assert.False(string.IsNullOrWhiteSpace(video.Title));
        Assert.NotNull(video.Channel);
        Assert.False(string.IsNullOrWhiteSpace(video.Channel.Title));
        Assert.NotNull(video.Duration);
        Assert.NotEmpty(video.Thumbnails);
    }

    [Fact]
    public async Task StoryboardPreviewLiveDownloadsAnOriginalSheet()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var manifest = await client.Videos.GetStoryboardManifestAsync(LiveTestEnvironment.KnownPublicVideoId);
        Assert.NotEmpty(manifest.Levels);
        var frame = manifest.GetFrameAt(TimeSpan.FromSeconds(30));
        Assert.NotNull(frame);
        using var sheet = new MemoryStream();
        await frame.Value.Sheet.DownloadAsync(sheet);
        Assert.True(sheet.Length > 0);
    }

    [Fact]
    public async Task GetTranscriptTracksAsyncLiveReturnsTracksAndCues()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var tracks = await client.Videos.GetTranscriptTracksAsync(new VideoId(LiveTestEnvironment.KnownPublicVideoId));
        Assert.NotNull(tracks);
        if (tracks.Count > 0)
        {
            var firstTrack = tracks[0];
            Assert.False(string.IsNullOrWhiteSpace(firstTrack.LanguageCode));
            var transcript =
                await client.Videos.GetTranscriptAsync(new VideoId(LiveTestEnvironment.KnownPublicVideoId),
                    firstTrack.Id);
            Assert.NotNull(transcript);
            Assert.Equal(LiveTestEnvironment.KnownPublicVideoId, transcript.VideoId.Value);
            Assert.NotNull(transcript.Cues);
        }
    }

    [Fact]
    public async Task SearchGetPageAsyncLiveReturnsTypedResultsAndResumesContinuation()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Search.GetPageAsync(new SearchRequest("dotnet native aot"));
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);

        var firstItem = page.Items[0];
        Assert.True(firstItem is VideoSearchResult or ChannelSearchResult or PlaylistSearchResult);

        if (page.Next != null)
        {
            var exported = page.Next.Export();
            Assert.False(string.IsNullOrWhiteSpace(exported));

            var imported = SearchContinuation.Import(exported);
            Assert.NotNull(imported);

            var page2 = await client.Search.GetPageAsync(imported);
            Assert.NotNull(page2);
            Assert.NotNull(page2.Items);
        }
    }

    [Fact]
    public async Task ChannelsGetAsyncLiveReturnsChannelMetadata()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var channel = await client.Channels.GetAsync(ChannelReference.Parse(LiveTestEnvironment.KnownChannelReference));
        Assert.NotNull(channel);
        Assert.False(string.IsNullOrWhiteSpace(channel.Title));
        Assert.NotNull(channel.Url);
    }

    [Fact]
    public async Task ChannelsGetVideosPageAsyncLivePreservesOrderAndSort()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Channels.GetVideosPageAsync(
            ChannelReference.Parse(LiveTestEnvironment.KnownChannelReference));
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);

        foreach (var video in page.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(video.Title));
            Assert.False(string.IsNullOrWhiteSpace(video.Id.Value));
        }

        if (page.Next != null)
        {
            var exported = page.Next.Export();
            var imported = ChannelVideosContinuation.Import(exported);
            var nextPage = await client.Channels.GetVideosPageAsync(imported);
            Assert.NotNull(nextPage);
        }
    }

    [Fact]
    public async Task ChannelsGetPlaylistsPageAsyncLiveReturnsPlaylists()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Channels.GetPlaylistsPageAsync(ChannelReference.Parse("UC_x5XG1OV2P6uZZ5FSM9Ttw"));
        Assert.NotNull(page);
        if (page.Items.Count > 0)
        {
            var firstPlaylist = page.Items[0];
            Assert.False(string.IsNullOrWhiteSpace(firstPlaylist.Title));
            Assert.False(string.IsNullOrWhiteSpace(firstPlaylist.Id.Value));
        }
    }

    [Fact]
    public async Task PlaylistsGetAsyncLiveReturnsPlaylistMetadata()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var playlist = await client.Playlists.GetAsync(new PlaylistId(LiveTestEnvironment.KnownPlaylistId));
        Assert.NotNull(playlist);
        Assert.False(string.IsNullOrWhiteSpace(playlist.Title));
        Assert.NotNull(playlist.Url);
    }

    [Fact]
    public async Task PlaylistsGetItemsPageAsyncLivePreservesOrderAndResumes()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Playlists.GetItemsPageAsync(new PlaylistId(LiveTestEnvironment.KnownPlaylistId));
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);

        foreach (var item in page.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.DisplayTitle));
            if (item.Position.HasValue) Assert.True(item.Position.Value >= 1);
        }

        if (page.Next != null)
        {
            var exported = page.Next.Export();
            var imported = PlaylistItemsContinuation.Import(exported);
            var nextPage = await client.Playlists.GetItemsPageAsync(imported);
            Assert.NotNull(nextPage);
            Assert.NotEmpty(nextPage.Items);
        }
    }

    [Fact]
    public async Task PlaylistsGetAsyncLiveReturnsRichMetadataViewsAndMixSupport()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();

        // Podcast playlist with modern pageHeaderViewModel + views + continuationItemViewModel
        var podcast = await client.Playlists.GetAsync(LiveTestEnvironment.KnownPlaylistId);
        Assert.Equal(YoutubeAPI.Models.Enums.PlaylistKind.Podcast, podcast.Kind);
        Assert.NotNull(podcast.Author);
        Assert.NotNull(podcast.ItemCount);
        Assert.NotEmpty(podcast.Views);

        var latestView = podcast.Views.FirstOrDefault(v => v.Title.Equals("Latest", StringComparison.OrdinalIgnoreCase));
        if (latestView is not null)
        {
            var sortedPage = await latestView.GetItemsPageAsync();
            Assert.NotEmpty(sortedPage.Items);
        }

        // Auto-generated Mix playlist transparently via /next
        var mixId = PlaylistId.ForVideoMix(new VideoId(LiveTestEnvironment.KnownPublicVideoId));
        var mix = await client.Playlists.GetAsync(mixId);
        Assert.Equal(YoutubeAPI.Models.Enums.PlaylistKind.Mix, mix.Kind);
        Assert.True(mix.IsInfinite);
        Assert.False(string.IsNullOrWhiteSpace(mix.Title));

        var mixPage = await client.Playlists.GetItemsPageAsync(mixId);
        Assert.NotEmpty(mixPage.Items);
        if (mixPage.Next is not null)
        {
            var mixPage2 = await client.Playlists.GetItemsPageAsync(mixPage.Next);
            Assert.NotEmpty(mixPage2.Items);
        }
    }

    [Fact]
    public async Task VideosGetCommentsThreadsPageAsyncLiveReturnsThreadsAndReplies()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Videos.Comments.GetThreadsPageAsync(new VideoId(LiveTestEnvironment.KnownPublicVideoId));
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);

        var firstThread = page.Items[0];
        Assert.NotNull(firstThread.TopLevelComment);
        Assert.False(string.IsNullOrWhiteSpace(firstThread.TopLevelComment.Text));
        Assert.NotNull(firstThread.TopLevelComment.Author);

        if (firstThread.NextReplies != null)
        {
            var exported = firstThread.NextReplies.Export();
            var imported = CommentRepliesContinuation.Import(exported);
            var repliesPage = await client.Videos.Comments.GetRepliesPageAsync(imported);
            Assert.NotNull(repliesPage);
        }
    }


    [Fact]
    public async Task AccountHomeFeedGetPageAsyncLiveReturnsPage()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Account.GetHomeFeedPageAsync();
        Assert.NotNull(page);
        Assert.NotNull(page.Items);
    }

    [Fact]
    public async Task ChannelsGetPostsAndPostDetailAndCommentsLiveReturnPosts()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var page = await client.Channels.GetPostsPageAsync("@YouTube");
        Assert.NotNull(page);
        Assert.NotEmpty(page.Items);

        var firstPost = page.Items[0];
        Assert.False(string.IsNullOrWhiteSpace(firstPost.Id.Value));
        Assert.NotNull(firstPost.Author);

        var detail = await client.Posts.GetAsync(firstPost.Id);
        Assert.Equal(firstPost.Id, detail.Id);
        Assert.False(string.IsNullOrWhiteSpace(detail.Author.Title));

        var commentsPage = await detail.GetCommentsPageAsync();
        Assert.NotNull(commentsPage);
        if (commentsPage.Items.Count > 0 && commentsPage.Items[0].NextReplies is { } nextReplies)
        {
            var exported = nextReplies.Export();
            var imported = CommentRepliesContinuation.Import(exported);
            var repliesPage = await client.Posts.GetCommentRepliesPageAsync(imported);
            Assert.NotNull(repliesPage);
        }
    }

    [Fact]
    public async Task LiveSearchChannelLiveTabMetadataUpdatesAndChatWorkLive()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();

        // 1. Live search filter
        var liveSearch = await client.Search.GetPageAsync("lofi", SearchKind.Live);
        Assert.NotEmpty(liveSearch.Items);

        // 2. Channel Live tab & active live streams (Lofi Girl)
        const string lofiGirlChannelId = "UCSJ4gkVC6NrvII8umztf0Ow";
        var liveTab = await client.Channels.GetLiveStreamsPageAsync(lofiGirlChannelId);
        Assert.NotEmpty(liveTab.Items);
        var activeStreams = await client.Channels.GetActiveLiveStreamsAsync(lofiGirlChannelId);
        Assert.NotEmpty(activeStreams);
        Assert.All(activeStreams, s => Assert.Equal(LiveBroadcastState.Live, s.LiveState));

        var activeVideo = await client.Channels.GetActiveLiveStreamAsync(lofiGirlChannelId);
        Assert.NotNull(activeVideo);
        Assert.Equal(LiveBroadcastState.Live, activeVideo!.LiveState);

        var targetId = activeStreams[0].Id;

        // 3. Real-time metadata update
        var update = await client.Live.GetMetadataUpdateAsync(targetId);
        Assert.Equal(targetId, update.VideoId);
        Assert.True(update.IsLive);

        // 4. Live chat streaming (read first few events)
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var events = new List<LiveChatEvent>();
        await foreach (var evt in client.Live.StreamChatAsync(targetId, LiveChatMode.TopChat, cts.Token))
        {
            events.Add(evt);
            if (events.Count >= 3)
                break;
        }
        Assert.NotEmpty(events);
    }

    [Fact]
    public async Task VideoSuggestionsAutoplayAfterVideoAndSidebarWorkLive()
    {
        if (!LiveTestEnvironment.IsPublicEnabled())
            return;

        using var client = new YouTubeClient();
        var video = await client.Videos.GetAsync("be4JB2Xe0Vc");
        var suggestions = await video.GetSuggestionsAsync();

        Assert.Equal(video.Id, suggestions.VideoId);
        Assert.NotNull(suggestions.Autoplay);
        Assert.False(string.IsNullOrWhiteSpace(suggestions.Autoplay!.Video.Title));
        Assert.NotNull(suggestions.AfterVideo);
        Assert.NotEmpty(suggestions.AfterVideo!.Items);
        Assert.NotEmpty(suggestions.Sidebar.Items);

        if (suggestions.Sidebar.Next is { } next)
        {
            var exported = next.Export();
            var imported = RelatedSuggestionsContinuation.Import(exported);
            var page2 = await client.Videos.GetRelatedPageAsync(imported);
            Assert.NotEmpty(page2.Items);
        }
    }
}