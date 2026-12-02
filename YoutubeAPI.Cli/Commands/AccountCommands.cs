using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildFeedCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var feedCmd = new Command("feed", "User feeds operations: Home, Subscriptions, Channels, and History.");

        // feed home
        var homeCmd = new Command("home", "Retrieve items from the YouTube home feed.");
        homeCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var initialContinuation = options.HasExplicitContinuation
                    ? HomeContinuation.Import(options.Continuation!)
                    : null;

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Account.GetHomeFeedPageAsync(token),
                    (cont, token) => client.Account.GetHomeFeedPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeFeedItem,
                    CliJsonContext.Default.FeedItem,
                    TableFormatter.RenderFeedItems,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        feedCmd.Subcommands.Add(homeCmd);

        // feed subscriptions
        var subsCmd = new Command("subscriptions", "Retrieve items from the authenticated user's subscriptions feed.");
        subsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var initialContinuation = options.HasExplicitContinuation
                    ? SubscriptionsContinuation.Import(options.Continuation!)
                    : null;

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Account.GetSubscriptionsFeedPageAsync(token),
                    (cont, token) => client.Account.GetSubscriptionsFeedPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeFeedItem,
                    CliJsonContext.Default.FeedItem,
                    TableFormatter.RenderFeedItems,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        feedCmd.Subcommands.Add(subsCmd);

        // feed channels
        var channelsCmd = new Command("channels", "Retrieve channels to which the authenticated user is subscribed.");
        channelsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var initialContinuation = options.HasExplicitContinuation
                    ? SubscribedChannelsContinuation.Import(options.Continuation!)
                    : null;

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Account.GetSubscribedChannelsPageAsync(token),
                    (cont, token) => client.Account.GetSubscribedChannelsPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeChannelSummary,
                    CliJsonContext.Default.ChannelSummary,
                    TableFormatter.RenderChannels,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        feedCmd.Subcommands.Add(channelsCmd);

        // feed history
        var historyCmd = new Command("history", "Retrieve the authenticated user's watch history feed.");
        historyCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var initialContinuation = options.HasExplicitContinuation
                    ? HistoryContinuation.Import(options.Continuation!)
                    : null;

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Account.GetHistoryPageAsync(token),
                    (cont, token) => client.Account.GetHistoryPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeHistoryEntry,
                    CliJsonContext.Default.HistoryEntry,
                    TableFormatter.RenderHistoryEntries,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });
        feedCmd.Subcommands.Add(historyCmd);

        return feedCmd;
    }

    // =========================================================================
    // 8. account
    // =========================================================================
    private static Command BuildAccountCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var accountCmd = new Command("account", "Account profile and subscription operations.");

        // account profile
        var profileCmd = new Command("profile", "Retrieve profile info for the authenticated user.");
        profileCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                using var client = CreateClient(options);
                var profile = await client.Account.GetProfileAsync(linked.Token);

                OutputFormatter.ExecuteSingle(
                    options,
                    profile,
                    CliJsonContext.Default.Profile,
                    TableFormatter.RenderProfile);

                return 0;
            });
        });
        accountCmd.Subcommands.Add(profileCmd);

        // account subscribe <channel-id>
        var subscribeCmd = new Command("subscribe", "Subscribe to a YouTube channel.");
        var subChannelArg = new Argument<string>("channel-id") { Description = "Channel ID to subscribe to." };
        subscribeCmd.Arguments.Add(subChannelArg);
        subscribeCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var channelRaw = parseResult.GetValue(subChannelArg);
                if (string.IsNullOrWhiteSpace(channelRaw))
                    throw new ArgumentException("Channel ID is required.");

                var channelId = ChannelId.Parse(channelRaw);
                using var client = CreateClient(options);
                await client.Channels.SubscribeAsync(ChannelReference.FromId(channelId), linked.Token);

                var result = new AccountActionResult(true, channelId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.AccountActionResult,
                    TableFormatter.RenderAccountAction);

                return 0;
            });
        });
        accountCmd.Subcommands.Add(subscribeCmd);

        // account unsubscribe <channel-id>
        var unsubscribeCmd = new Command("unsubscribe", "Unsubscribe from a YouTube channel.");
        var unsubChannelArg = new Argument<string>("channel-id") { Description = "Channel ID to unsubscribe from." };
        unsubscribeCmd.Arguments.Add(unsubChannelArg);
        unsubscribeCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var channelRaw = parseResult.GetValue(unsubChannelArg);
                if (string.IsNullOrWhiteSpace(channelRaw))
                    throw new ArgumentException("Channel ID is required.");

                var channelId = ChannelId.Parse(channelRaw);
                using var client = CreateClient(options);
                await client.Channels.UnsubscribeAsync(ChannelReference.FromId(channelId), linked.Token);

                var result = new AccountActionResult(true, channelId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.AccountActionResult,
                    TableFormatter.RenderAccountAction);

                return 0;
            });
        });
        accountCmd.Subcommands.Add(unsubscribeCmd);

        return accountCmd;
    }

    // =========================================================================
    // 9. rating
    // =========================================================================
    private static Command BuildHistoryCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var historyCmd = new Command("history", "Watch history removal and clear operations.");

        // history remove <history-entry-id>
        var removeCmd = new Command("remove", "Remove a specific entry from watch history.");
        var entryArg = new Argument<string>("history-entry-id") { Description = "History entry ID to remove." };
        removeCmd.Arguments.Add(entryArg);
        removeCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var entryRaw = parseResult.GetValue(entryArg);
                if (string.IsNullOrWhiteSpace(entryRaw))
                    throw new ArgumentException("History entry ID is required.");

                var entryId = HistoryEntryId.Parse(entryRaw);
                using var client = CreateClient(options);
                await client.Account.RemoveHistoryEntryAsync(entryId, linked.Token);

                var result = new HistoryActionResult(true, entryId);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.HistoryActionResult,
                    TableFormatter.RenderHistoryAction);

                return 0;
            });
        });
        historyCmd.Subcommands.Add(removeCmd);

        // history clear --yes
        var clearCmd = new Command("clear", "Clear the authenticated user's entire watch history.");
        var yesOpt = new Option<bool>("--yes") { Description = "Confirm clearing entire watch history." };
        clearCmd.Options.Add(yesOpt);
        clearCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var yes = parseResult.GetValue(yesOpt);
                if (!yes)
                    throw new ArgumentException("The history clear command requires the --yes flag to confirm.");

                using var client = CreateClient(options);
                await client.Account.ClearHistoryAsync(linked.Token);

                var result = new HistoryActionResult(true, Cleared: true);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.HistoryActionResult,
                    TableFormatter.RenderHistoryAction);

                return 0;
            });
        });
        historyCmd.Subcommands.Add(clearCmd);

        return historyCmd;
    }
}
