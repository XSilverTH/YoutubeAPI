using System.CommandLine;
using System.CommandLine.Parsing;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class AccountCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var account = new Command("account", "Authenticated account operations.");
        var profile = new Command("profile", "Retrieve profile info for the authenticated user.");
        SetNetworkAction(profile, defs, async (parse, options, ct) =>
        {
            using var client = CreateClient(options);
            var value = await client.Account.GetProfileAsync(ct);
            OutputFormatter.ExecuteSingle(options, value, CliJsonContext.Default.Profile, TableFormatter.RenderProfile);
            return 0;
        });
        account.Subcommands.Add(profile);

        var feed = new Command("feed", "Retrieve the authenticated user's home or subscriptions feed.");
        var mode = new Argument<string>("mode") { Description = "Feed mode: home or subscriptions.", HelpName = "home|subscriptions" };
        feed.Arguments.Add(mode);
        PaginationOptions.AddTo(feed);
        SetNetworkAction(feed, defs, async (parse, options, ct) =>
        {
            var selectedMode = parse.GetValue(mode)?.ToLowerInvariant();
            if (selectedMode is not ("home" or "subscriptions")) throw new ArgumentException("Feed mode must be one of: home, subscriptions.");
            var pagination = PaginationOptions.Parse(parse);
            var initialHome = selectedMode == "home" && pagination.HasExplicitContinuation
                ? HomeContinuation.Import(pagination.Continuation!) : null;
            var initialSubscriptions = selectedMode == "subscriptions" && pagination.HasExplicitContinuation
                ? SubscriptionsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            if (selectedMode == "home")
            {
                var initial = initialHome;
                await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Account.GetHomeFeedPageAsync(token),
                    (cont, token) => client.Account.GetHomeFeedPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopeFeedItem,
                    CliJsonContext.Default.FeedItem, TableFormatter.RenderFeedItems, cont => cont.Export(), ct);
            }
            else
            {
                var initial = initialSubscriptions;
                await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Account.GetSubscriptionsFeedPageAsync(token),
                    (cont, token) => client.Account.GetSubscriptionsFeedPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopeFeedItem,
                    CliJsonContext.Default.FeedItem, TableFormatter.RenderFeedItems, cont => cont.Export(), ct);
            }
            return 0;
        });
        account.Subcommands.Add(feed);

        var subscriptions = new Command("subscriptions", "List channels to which the authenticated user is subscribed.");
        PaginationOptions.AddTo(subscriptions);
        SetNetworkAction(subscriptions, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var initial = pagination.HasExplicitContinuation ? SubscribedChannelsContinuation.Import(pagination.Continuation!) : null;
            using var client = CreateClient(options);
            await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Account.GetSubscribedChannelsPageAsync(token),
                (cont, token) => client.Account.GetSubscribedChannelsPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopeChannelSummary,
                CliJsonContext.Default.ChannelSummary, TableFormatter.RenderChannels, cont => cont.Export(), ct);
            return 0;
        });
        account.Subcommands.Add(subscriptions);

        var history = new Command("history", "View and manage watch history.");
        PaginationOptions.AddTo(history);
        RegisterHistoryList(history, defs);
        var list = new Command("list", "List watch history entries.");
        PaginationOptions.AddTo(list);
        RegisterHistoryList(list, defs);
        history.Subcommands.Add(list);

        var remove = new Command("remove", "Remove an entry from watch history.");
        var entry = new Argument<string>("entry-id") { Description = "History entry ID." };
        remove.Arguments.Add(entry);
        SetNetworkAction(remove, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(entry);
            if (string.IsNullOrWhiteSpace(raw)) throw new ArgumentException("History entry ID is required.");
            var id = HistoryEntryId.Parse(raw);
            using var client = CreateClient(options);
            await client.Account.RemoveHistoryEntryAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, new HistoryActionResult(true, id), CliJsonContext.Default.HistoryActionResult,
                (result, writer) => writer.WriteLine($"✓ Removed watch history entry {result.EntryId!.Value.Value}"));
            return 0;
        });
        history.Subcommands.Add(remove);

        var clear = new Command("clear", "Clear the authenticated user's entire watch history.");
        SetNetworkAction(clear, defs, async (parse, options, ct) =>
        {
            using var client = CreateClient(options);
            await client.Account.ClearHistoryAsync(ct);
            OutputFormatter.ExecuteSingle(options, new HistoryActionResult(true, Cleared: true), CliJsonContext.Default.HistoryActionResult,
                (result, writer) => writer.WriteLine("✓ Cleared watch history"));
            return 0;
        }, _ => "Clear the authenticated user's entire watch history?");
        history.Subcommands.Add(clear);
        account.Subcommands.Add(history);
        return account;
    }

    private static void RegisterHistoryList(Command command, OptionDefinitions defs) => SetNetworkAction(command, defs, async (parse, options, ct) =>
    {
        var pagination = PaginationOptions.Parse(parse);
        var initial = pagination.HasExplicitContinuation ? HistoryContinuation.Import(pagination.Continuation!) : null;
        using var client = CreateClient(options);
        await OutputFormatter.ExecuteCollectionAsync(options, pagination, token => client.Account.GetHistoryPageAsync(token),
            (cont, token) => client.Account.GetHistoryPageAsync(cont, token), initial, CliJsonContext.Default.PageEnvelopeHistoryEntry,
            CliJsonContext.Default.HistoryEntry, TableFormatter.RenderHistoryEntries, cont => cont.Export(), ct);
        return 0;
    });
}
