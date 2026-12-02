using System.CommandLine;

namespace YoutubeAPI.Cli.Options;

public sealed record PaginationOptions(
    string? Continuation,
    bool HasExplicitContinuation,
    int? Limit,
    int Pages,
    bool All)
{
    private static readonly Option<string?> ContinuationOption = new("--continuation")
    {
        Description = "Opaque continuation token for pagination."
    };

    private static readonly Option<int?> LimitOption = new("--limit")
    {
        Description = "Maximum number of items to retrieve."
    };

    private static readonly Option<int> PagesOption = new("--pages")
    {
        DefaultValueFactory = _ => 1,
        Description = "Number of pages to retrieve."
    };

    private static readonly Option<bool> AllOption = new("--all")
    {
        Description = "Retrieve all available pages."
    };

    public static void AddTo(Command command)
    {
        command.Options.Add(ContinuationOption);
        command.Options.Add(LimitOption);
        command.Options.Add(PagesOption);
        command.Options.Add(AllOption);
    }


    public static void ValidateScope(ParseResult parseResult)
    {
        var command = parseResult.CommandResult.Command;
        ValidateScope(parseResult, command, ContinuationOption, "--continuation");
        ValidateScope(parseResult, command, LimitOption, "--limit");
        ValidateScope(parseResult, command, PagesOption, "--pages");
        ValidateScope(parseResult, command, AllOption, "--all");
    }

    private static void ValidateScope(ParseResult parseResult, Command command, Option option, string name)
    {
        if (!command.Options.Contains(option) && parseResult.GetResult(option) is { Implicit: false })
            throw new ArgumentException($"{name} is not valid for this command.");
    }

    public static PaginationOptions Parse(ParseResult parseResult)
    {
        var continuation = parseResult.GetValue(ContinuationOption);
        var continuationResult = parseResult.GetResult(ContinuationOption);
        var hasContinuationArgument = continuationResult is { Implicit: false };
        if (hasContinuationArgument && string.IsNullOrWhiteSpace(continuation))
            throw new ArgumentException("--continuation must not be empty.");
        var hasExplicitContinuation = hasContinuationArgument;
        var limit = parseResult.GetValue(LimitOption);
        var pages = parseResult.GetValue(PagesOption);
        var all = parseResult.GetValue(AllOption);
        var hasExplicitPages = parseResult.GetResult(PagesOption) is { Implicit: false };

        if (limit is not null && (hasExplicitPages || all))
            throw new ArgumentException("--limit cannot be combined with --pages or --all.");
        if (hasExplicitPages && all)
            throw new ArgumentException("--pages and --all are mutually exclusive.");
        if (limit is <= 0)
            throw new ArgumentException("--limit must be a positive integer.");
        if (pages <= 0)
            throw new ArgumentException("--pages must be a positive integer.");

        return new PaginationOptions(continuation, hasExplicitContinuation, limit, pages, all);
    }
}
