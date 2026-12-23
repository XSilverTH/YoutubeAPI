using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class VideoSuggestionsCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var command = new Command("suggestions",
            "Show all video suggestions: autoplay, creator cards, end screen, featured promotions, after-video grid, and sidebar.");
        var videoArg = new Argument<string?>("video")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = "Video ID or URL."
        };
        var atOption = new Option<string?>("--at")
        {
            Description = "Inspect timed creator suggestions active at a timestamp (seconds, mm:ss, or hh:mm:ss).",
            Arity = ArgumentArity.ExactlyOne
        };
        command.Arguments.Add(videoArg);
        command.Options.Add(atOption);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var raw = parse.GetValue(videoArg);
            if (string.IsNullOrWhiteSpace(raw))
                throw new ArgumentException("A video ID or URL is required.");

            var id = VideoId.Parse(raw);
            var atText = parse.GetValue(atOption);
            TimeSpan? at = atText is null ? null : VideoCommands.ParseHeatmapTimestamp(atText);

            using var client = CreateClient(options);
            var suggestions = await client.Videos.GetSuggestionsAsync(id, ct);
            if (at is { } timestamp)
            {
                var active = new VideoSuggestionsAtResult(id, suggestions.GetActiveAt(timestamp));
                OutputFormatter.ExecuteSingle(options, active, CliJsonContext.Default.VideoSuggestionsAtResult,
                    TableFormatter.RenderVideoSuggestionsAt);
                return 0;
            }

            OutputFormatter.ExecuteSingle(options, suggestions, CliJsonContext.Default.VideoSuggestions,
                TableFormatter.RenderVideoSuggestions);
            return 0;
        });

        command.Subcommands.Add(BuildAutoplay(defs));
        command.Subcommands.Add(BuildAfterVideo(defs));
        command.Subcommands.Add(BuildSidebar(defs));
        return command;
    }

    private static Command BuildAutoplay(OptionDefinitions defs)
    {
        var command = new Command("autoplay", "Show the autoplay (Up next) candidate for a video.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var autoplay = await client.Videos.GetAutoplayAsync(id, ct);
            var result = new VideoAutoplayResult(id, autoplay);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.VideoAutoplayResult,
                TableFormatter.RenderVideoAutoplay);
            return 0;
        });
        return command;
    }

    private static Command BuildAfterVideo(OptionDefinitions defs)
    {
        var command = new Command("after-video", "Show the suggestions displayed inside the player after playback finishes.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var afterVideo = await client.Videos.GetAfterVideoSuggestionsAsync(id, ct);
            var result = new VideoAfterVideoResult(id, afterVideo);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.VideoAfterVideoResult,
                TableFormatter.RenderVideoAfterVideo);
            return 0;
        });
        return command;
    }

    private static Command BuildSidebar(OptionDefinitions defs)
    {
        var command = new Command("sidebar", "List sidebar (Watch next) suggestions for a video with optional topic filtering and pagination.");
        var videoArg = new Argument<string?>("video")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = "Video ID or URL; omit when resuming with --continuation."
        };
        var filterOption = new Option<string?>("--filter")
        {
            Description = "Sidebar topic or category filter label (for example: All, Related, or a channel/topic chip)."
        };
        command.Arguments.Add(videoArg);
        command.Options.Add(filterOption);
        PaginationOptions.AddTo(command);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var pagination = PaginationOptions.Parse(parse);
            var raw = parse.GetValue(videoArg);
            var requestedFilter = parse.GetValue(filterOption);
            var explicitVideo = parse.GetResult(videoArg) is { Implicit: false } && !string.IsNullOrWhiteSpace(raw);

            VideoId? id = null;
            RelatedSuggestionsContinuation? initial = null;
            if (pagination.HasExplicitContinuation)
            {
                if (explicitVideo)
                    throw new ArgumentException("Video ID cannot be specified when resuming with a continuation token.");
                if (!string.IsNullOrWhiteSpace(requestedFilter))
                    throw new ArgumentException("--filter cannot be specified when resuming with a continuation token.");
                initial = RelatedSuggestionsContinuation.Import(pagination.Continuation!);
            }
            else
            {
                if (string.IsNullOrWhiteSpace(raw))
                    throw new ArgumentException("Video ID is required when not resuming with a continuation token.");
                id = VideoId.Parse(raw);
            }

            using var client = CreateClient(options);
            Func<CancellationToken, Task<Page<VideoSuggestionItem, RelatedSuggestionsContinuation>>> fetchFirst =
                string.IsNullOrWhiteSpace(requestedFilter)
                    ? token => client.Videos.GetRelatedPageAsync(id!.Value, token)
                    : async token =>
                    {
                        var suggestions = await client.Videos.GetSuggestionsAsync(id!.Value, token);
                        var matched = suggestions.Sidebar.Filters.FirstOrDefault(f =>
                            f.Title.Equals(requestedFilter.Trim(), StringComparison.OrdinalIgnoreCase));
                        if (matched is null)
                        {
                            var available = suggestions.Sidebar.Filters.Count > 0
                                ? $" Available filters: {string.Join(", ", suggestions.Sidebar.Filters.Select(f => f.Title))}."
                                : " YouTube did not expose topic filters for this video.";
                            throw new ArgumentException($"Filter '{requestedFilter}' was not found for video '{id.Value.Value}'.{available}");
                        }
                        return await client.Videos.GetRelatedPageAsync(matched, token);
                    };

            await OutputFormatter.ExecuteCollectionAsync(
                options,
                pagination,
                fetchFirst,
                (cont, token) => client.Videos.GetRelatedPageAsync(cont, token),
                initial,
                CliJsonContext.Default.PageEnvelopeVideoSuggestionItem,
                CliJsonContext.Default.VideoSuggestionItem,
                TableFormatter.RenderVideoSuggestionItems,
                cont => cont.Export(),
                ct);
            return 0;
        });
        return command;
    }
}
