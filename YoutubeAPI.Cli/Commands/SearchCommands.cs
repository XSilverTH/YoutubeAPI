using System.CommandLine;
using System.CommandLine.Parsing;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Search;

namespace YoutubeAPI.Cli.Commands;

using static CommandRuntime;

internal static class SearchCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var search = new Command("search", "Search YouTube for videos, channels, and playlists.");
        var query = new Argument<string?>("query") { Arity = ArgumentArity.ZeroOrOne, Description = "Search query string." };
        var kind = new Option<string>("--kind") { DefaultValueFactory = _ => "all", Description = "Filter search results: all, video, channel, playlist, live." };
        search.Arguments.Add(query);
        search.Options.Add(kind);
        PaginationOptions.AddTo(search);
        SetNetworkAction(search, defs, (parse, globals, ct) => RunSearch(parse, globals, query, kind, ct));

        var suggestions = new Command("suggestions", "Retrieve search query auto-completion suggestions.");
        var suggestionQuery = new Argument<string>("query") { Description = "Query prefix string." };
        suggestions.Arguments.Add(suggestionQuery);
        SetNetworkAction(suggestions, defs, (parse, globals, ct) =>
        {
            if (parse.GetResult(kind) is { Implicit: false })
                throw new ArgumentException("--kind is not valid for the suggestions command.");
            return RunSuggestions(parse, globals, suggestionQuery, ct);
        });
        search.Subcommands.Add(suggestions);
        return search;
    }

    private static async Task<int> RunSearch(ParseResult result, GlobalOptions globals, Argument<string?> queryArg, Option<string> kindOpt, CancellationToken ct)
    {
        var pagination = PaginationOptions.Parse(result);
        var hasQuery = result.GetResult(queryArg) is { Implicit: false } && !string.IsNullOrWhiteSpace(result.GetValue(queryArg));
        var hasKind = result.GetResult(kindOpt) is { Implicit: false };
        SearchContinuation? continuation = null;
        SearchRequest? request = null;
        if (pagination.HasExplicitContinuation)
        {
            if (hasQuery) throw new ArgumentException("Search query cannot be specified when resuming with a continuation token.");
            if (hasKind) throw new ArgumentException("--kind cannot be specified when resuming with a continuation token.");
            continuation = SearchContinuation.Import(pagination.Continuation!);
        }
        else
        {
            var query = result.GetValue(queryArg);
            if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("Search query is required when not resuming with a continuation token.");
            var value = result.GetValue(kindOpt) ?? "all";
            var searchKind = value.ToLowerInvariant() switch
            {
                "all" => SearchKind.All, "video" => SearchKind.Video, "channel" => SearchKind.Channel, "playlist" => SearchKind.Playlist, "live" => SearchKind.Live,
                _ => throw new ArgumentException($"Invalid kind '{value}'. Valid values: all, video, channel, playlist, live.")
            };
            request = new SearchRequest(query, searchKind);
        }
        using var client = CreateClient(globals);
        await OutputFormatter.ExecuteCollectionAsync(globals, pagination,
            token => client.Search.GetPageAsync(request!, token),
            (cont, token) => client.Search.GetPageAsync(cont, token), continuation,
            CliJsonContext.Default.PageEnvelopeSearchResult, CliJsonContext.Default.SearchResult,
            TableFormatter.RenderSearchResults, cont => cont.Export(), ct);
        return 0;
    }

    private static async Task<int> RunSuggestions(ParseResult result, GlobalOptions globals, Argument<string> queryArg, CancellationToken ct)
    {
        var query = result.GetValue(queryArg);
        if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("Query prefix is required.");
        using var client = CreateClient(globals);
        var suggestions = await client.Search.GetSuggestionsAsync(query, ct);
        OutputFormatter.ExecuteList(globals, suggestions, CliJsonContext.Default.IReadOnlyListString, CliJsonContext.Default.String, TableFormatter.RenderSuggestions);
        return 0;
    }
}
