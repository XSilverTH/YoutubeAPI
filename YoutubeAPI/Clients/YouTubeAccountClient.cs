using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Clients;

public interface IAccountClient
{
    Task<Profile> GetProfileAsync(CancellationToken cancellationToken = default);
    Task SubscribeAsync(ChannelId channelId, CancellationToken cancellationToken = default);
    Task UnsubscribeAsync(ChannelId channelId, CancellationToken cancellationToken = default);
    Task RemoveHistoryEntryAsync(HistoryEntryId entryId, CancellationToken cancellationToken = default);
    Task ClearHistoryAsync(CancellationToken cancellationToken = default);
    Task<Page<FeedItem, HomeContinuation>> GetHomeFeedPageAsync(CancellationToken cancellationToken = default);
    Task<Page<FeedItem, HomeContinuation>> GetHomeFeedPageAsync(HomeContinuation continuation, CancellationToken cancellationToken = default);
    Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsFeedPageAsync(CancellationToken cancellationToken = default);
    Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsFeedPageAsync(SubscriptionsContinuation continuation, CancellationToken cancellationToken = default);
    Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(CancellationToken cancellationToken = default);
    Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(SubscribedChannelsContinuation continuation, CancellationToken cancellationToken = default);
    Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(CancellationToken cancellationToken = default);
    Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(HistoryContinuation continuation, CancellationToken cancellationToken = default);
    IAsyncEnumerable<FeedItem> GetHomeFeedAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<FeedItem> GetSubscriptionsFeedAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<ChannelSummary> GetSubscribedChannelsAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<HistoryEntry> GetHistoryAsync(CancellationToken cancellationToken = default);
}

/// <summary>Provides account profile, feed, subscription, and history operations.</summary>
public sealed class YouTubeAccountClient : IAccountClient
{
    private readonly IYouTubeAccountHandler _handler;
    private readonly IYouTubeFeedsHandler _feeds;

    internal YouTubeAccountClient(IYouTubeAccountHandler handler, IYouTubeFeedsHandler feeds)
    {
        _handler = handler;
        _feeds = feeds;
    }

    public Task<Profile> GetProfileAsync(CancellationToken cancellationToken = default) => _handler.GetProfileAsync(cancellationToken);
    public Task SubscribeAsync(ChannelId channelId, CancellationToken cancellationToken = default) => _handler.SubscribeAsync(channelId, cancellationToken);
    public Task UnsubscribeAsync(ChannelId channelId, CancellationToken cancellationToken = default) => _handler.UnsubscribeAsync(channelId, cancellationToken);
    public Task RemoveHistoryEntryAsync(HistoryEntryId entryId, CancellationToken cancellationToken = default) => _handler.RemoveHistoryEntryAsync(entryId, cancellationToken);
    public Task ClearHistoryAsync(CancellationToken cancellationToken = default) => _handler.ClearHistoryAsync(cancellationToken);

    public Task<Page<FeedItem, HomeContinuation>> GetHomeFeedPageAsync(CancellationToken cancellationToken = default) => _feeds.GetHomePageAsync(cancellationToken);
    public Task<Page<FeedItem, HomeContinuation>> GetHomeFeedPageAsync(HomeContinuation continuation, CancellationToken cancellationToken = default) => _feeds.GetHomePageAsync(continuation, cancellationToken);
    public Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsFeedPageAsync(CancellationToken cancellationToken = default) => _feeds.GetSubscriptionsPageAsync(cancellationToken);
    public Task<Page<FeedItem, SubscriptionsContinuation>> GetSubscriptionsFeedPageAsync(SubscriptionsContinuation continuation, CancellationToken cancellationToken = default) => _feeds.GetSubscriptionsPageAsync(continuation, cancellationToken);
    public Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(CancellationToken cancellationToken = default) => _feeds.GetSubscribedChannelsPageAsync(cancellationToken);
    public Task<Page<ChannelSummary, SubscribedChannelsContinuation>> GetSubscribedChannelsPageAsync(SubscribedChannelsContinuation continuation, CancellationToken cancellationToken = default) => _feeds.GetSubscribedChannelsPageAsync(continuation, cancellationToken);
    public Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(CancellationToken cancellationToken = default) => _feeds.GetHistoryPageAsync(cancellationToken);
    public Task<Page<HistoryEntry, HistoryContinuation>> GetHistoryPageAsync(HistoryContinuation continuation, CancellationToken cancellationToken = default) => _feeds.GetHistoryPageAsync(continuation, cancellationToken);

    public IAsyncEnumerable<FeedItem> GetHomeFeedAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<FeedItem, HomeContinuation>(GetHomeFeedPageAsync, GetHomeFeedPageAsync, cancellationToken);

    public IAsyncEnumerable<FeedItem> GetSubscriptionsFeedAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<FeedItem, SubscriptionsContinuation>(GetSubscriptionsFeedPageAsync, GetSubscriptionsFeedPageAsync, cancellationToken);

    public IAsyncEnumerable<ChannelSummary> GetSubscribedChannelsAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<ChannelSummary, SubscribedChannelsContinuation>(GetSubscribedChannelsPageAsync, GetSubscribedChannelsPageAsync, cancellationToken);

    public IAsyncEnumerable<HistoryEntry> GetHistoryAsync(CancellationToken cancellationToken = default) =>
        PageItems.Stream<HistoryEntry, HistoryContinuation>(GetHistoryPageAsync, GetHistoryPageAsync, cancellationToken);
}