using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.ValueTypes;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class HypeCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var root = new Command("hype", "Browse Hype leaderboards and explicitly send free Hype.");

        var leaderboard = new Command("leaderboard", "List Hype leaderboard shelves; use a one-based shelf number with 'hype chart'.");
        SetNetworkAction(leaderboard, defs, async (_, options, ct) =>
        {
            using var client = CreateClient(options);
            var shelves = await client.Hype.GetLeaderboardAsync(ct);
            var output = shelves.Select((shelf, index) => new HypeShelfOutput(index + 1, shelf.Title,
                shelf.PreviewEntries, shelf.Chart is not null)).ToArray();
            OutputFormatter.ExecuteSingle(options, output, CliJsonContext.Default.HypeShelfOutputArray,
                TableFormatter.RenderHypeShelves);
            return 0;
        });
        root.Subcommands.Add(leaderboard);

        var chart = new Command("chart", "Show the full chart for a one-based shelf number from 'hype leaderboard'.");
        var shelfArg = new Argument<int>("shelf") { Description = "One-based shelf number shown by 'hype leaderboard'." };
        chart.Arguments.Add(shelfArg);
        SetNetworkAction(chart, defs, async (parse, options, ct) =>
        {
            var ordinal = parse.GetValue(shelfArg);
            if (ordinal < 1) throw new ArgumentException("Shelf number must be one-based (at least 1).");
            using var client = CreateClient(options);
            var shelves = await client.Hype.GetLeaderboardAsync(ct);
            if (ordinal > shelves.Count) throw new ArgumentException($"Shelf number {ordinal} is not present in the current leaderboard ({shelves.Count} shelves).");
            var shelf = shelves[ordinal - 1];
            if (shelf.Chart is null) throw new ArgumentException($"Shelf {ordinal} has no full chart.");
            var entries = await client.Hype.GetChartAsync(shelf.Chart, ct);
            OutputFormatter.ExecuteSingle(options, entries.ToArray(), CliJsonContext.Default.HypeChartEntryArray,
                TableFormatter.RenderHypeChart);
            return 0;
        });
        root.Subcommands.Add(chart);

        var availability = new Command("availability", "Check whether free Hype is currently offered for a video; does not submit Hype.");
        var availabilityVideo = new Argument<string>("video") { Description = "Video ID or URL." };
        availability.Arguments.Add(availabilityVideo);
        SetNetworkAction(availability, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(availabilityVideo)!);
            using var client = CreateClient(options);
            var available = await client.Hype.IsFreeHypeAvailableAsync(id, ct);
            var output = new HypeAvailabilityOutput(id, available);
            OutputFormatter.ExecuteSingle(options, output, CliJsonContext.Default.HypeAvailabilityOutput,
                TableFormatter.RenderHypeAvailability);
            return 0;
        });
        root.Subcommands.Add(availability);

        var free = new Command("free", "Explicitly send one free Hype to a video. This submits immediately and is not reversible.");
        var freeVideo = new Argument<string>("video") { Description = "Video ID or URL." };
        free.Arguments.Add(freeVideo);
        SetNetworkAction(free, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(freeVideo)!);
            using var client = CreateClient(options);
            var result = await client.Hype.HypeFreeAsync(id, ct);
            var output = new HypeFreeOutput(id, result.Status, result.ConfirmationText, result.RemainingAllowanceText);
            OutputFormatter.ExecuteSingle(options, output, CliJsonContext.Default.HypeFreeOutput,
                TableFormatter.RenderHypeFree);
            return 0;
        }, parse => $"Send one free Hype to video {VideoId.Parse(parse.GetValue(freeVideo)!).Value}? This cannot be undone.");
        root.Subcommands.Add(free);

        return root;
    }
}
