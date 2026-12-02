using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Search;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildSearchCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var searchCmd = new Command("search", "Search YouTube for videos, channels, and playlists.");
        var queryArg = new Argument<string?>("query")
            { Arity = ArgumentArity.ZeroOrOne, Description = "Search query string." };
        var kindOpt = new Option<string>("--kind")
            { DefaultValueFactory = _ => "all", Description = "Filter search results: all, video, channel, playlist." };
        searchCmd.Arguments.Add(queryArg);
        searchCmd.Options.Add(kindOpt);

        searchCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, true);

                var queryResult = parseResult.GetResult(queryArg);
                var hasExplicitQuery = queryResult is not null && !queryResult.Implicit &&
                                       !string.IsNullOrWhiteSpace(parseResult.GetValue(queryArg));

                var kindResult = parseResult.GetResult(kindOpt);
                var hasExplicitKind = kindResult is not null && !kindResult.Implicit;

                SearchContinuation? initialContinuation = null;
                SearchRequest? initialRequest = null;

                if (options.HasExplicitContinuation)
                {
                    if (hasExplicitQuery)
                        throw new ArgumentException(
                            "Search query cannot be specified when resuming with a continuation token.");
                    if (hasExplicitKind)
                        throw new ArgumentException(
                            "--kind cannot be specified when resuming with a continuation token.");

                    initialContinuation = SearchContinuation.Import(options.Continuation!);
                }
                else
                {
                    var query = parseResult.GetValue(queryArg);
                    if (string.IsNullOrWhiteSpace(query))
                        throw new ArgumentException(
                            "Search query is required when not resuming with a continuation token.");

                    var kindStr = parseResult.GetValue(kindOpt) ?? "all";
                    if (!Enum.TryParse<SearchKind>(kindStr, true, out var kind))
                        throw new ArgumentException(
                            $"Invalid kind '{kindStr}'. Valid values: all, video, channel, playlist.");

                    initialRequest = new SearchRequest(query, kind);
                }

                using var client = CreateClient(options);

                await OutputFormatter.ExecuteCollectionAsync(
                    options,
                    token => client.Search.GetPageAsync(initialRequest!, token),
                    (cont, token) => client.Search.GetPageAsync(cont, token),
                    initialContinuation,
                    CliJsonContext.Default.PageEnvelopeSearchResult,
                    CliJsonContext.Default.SearchResult,
                    TableFormatter.RenderSearchResults,
                    cont => cont.Export(),
                    linked.Token);

                return 0;
            });
        });

        return searchCmd;
    }

    // =========================================================================
    // 3. suggestions
    // =========================================================================
    private static Command BuildSuggestionsCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var suggestionsCmd = new Command("suggestions", "Retrieve search query auto-completion suggestions.");
        var queryArg = new Argument<string>("query") { Description = "Query prefix string." };
        suggestionsCmd.Arguments.Add(queryArg);

        suggestionsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var query = parseResult.GetValue(queryArg);
                if (string.IsNullOrWhiteSpace(query))
                    throw new ArgumentException("Query prefix is required.");

                using var client = CreateClient(options);
                var suggestions = await client.Search.GetSuggestionsAsync(query, linked.Token);

                OutputFormatter.ExecuteList(
                    options,
                    suggestions,
                    CliJsonContext.Default.IReadOnlyListString,
                    CliJsonContext.Default.String,
                    TableFormatter.RenderSuggestions);

                return 0;
            });
        });

        return suggestionsCmd;
    }

    // =========================================================================
    // 4. channel
    // =========================================================================
}
