using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    public static async Task<int> Main(string[] args)
    {
        var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            try
            {
                // The handler is detached before cts is disposed in the finally block below.
                // ReSharper disable once AccessToDisposedClosure
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The cancellation callback may race with application shutdown.
            }
        };
        Console.CancelKeyPress += cancelHandler;

        var format = GetFormatEarly(args);

        try
        {
            var defs = GlobalOptions.CreateDefinitions();
            var rootCommand = BuildCommandTree(defs, cts.Token);

            var parseResult = rootCommand.Parse(args);
            if (parseResult.Errors.Count <= 0) return await parseResult.InvokeAsync(null, cts.Token);
            var message = string.Join("; ", parseResult.Errors.Select(e => e.Message));
            OutputFormatter.WriteError(format, "UsageError", message);
            return 2;
        }
        catch (Exception ex)
        {
            return HandleException(format, ex);
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            cts.Dispose();
        }
    }

    private static int HandleException(string format, Exception ex)
    {
        switch (ex)
        {
            case OperationCanceledException:
                OutputFormatter.WriteError(format, "OperationCanceledException", "Operation was canceled.");
                return 130;
            case AuthenticationRequiredException authenticationRequired:
                OutputFormatter.WriteError(format, nameof(AuthenticationRequiredException),
                    authenticationRequired.Message);
                return 3;
            case AuthenticationExpiredException authenticationExpired:
                OutputFormatter.WriteError(format, nameof(AuthenticationExpiredException),
                    authenticationExpired.Message);
                return 3;
            case PermissionDeniedException permissionDenied:
                OutputFormatter.WriteError(format, nameof(PermissionDeniedException), permissionDenied.Message);
                return 3;
            case ResourceNotFoundException notFound:
                OutputFormatter.WriteError(format, nameof(ResourceNotFoundException), notFound.Message);
                return 4;
            case ResourceUnavailableException unavailable:
                OutputFormatter.WriteError(format, nameof(ResourceUnavailableException), unavailable.Message);
                return 4;
            case CommentsUnavailableException commentsUnavailable:
                OutputFormatter.WriteError(format, nameof(CommentsUnavailableException), commentsUnavailable.Message);
                return 4;
            case RateLimitedException rateLimited:
                OutputFormatter.WriteError(format, nameof(RateLimitedException), rateLimited.Message);
                return 5;
            case YouTubeRequestException request:
                OutputFormatter.WriteError(format, nameof(YouTubeRequestException), request.Message);
                return 5;
            case YouTubeProtocolException protocol:
                OutputFormatter.WriteError(format, nameof(YouTubeProtocolException), protocol.Message);
                return 5;
            case HttpRequestException http:
                OutputFormatter.WriteError(format, nameof(HttpRequestException), http.Message);
                return 5;
            case YouTubeException youtube:
                OutputFormatter.WriteError(format, youtube.GetType().Name, youtube.Message);
                return 5;
            case ArgumentException argument:
                OutputFormatter.WriteError(format, "UsageError", argument.Message);
                return 2;
            case FormatException formatException:
                OutputFormatter.WriteError(format, "UsageError", formatException.Message);
                return 2;
            case InvalidOperationException invalidOperation:
                OutputFormatter.WriteError(format, "UsageError", invalidOperation.Message);
                return 2;
            default:
                OutputFormatter.WriteError(format, ex.GetType().Name, ex.Message);
                return 1;
        }
    }

    private static string GetFormatEarly(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--format", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                return args[i + 1].ToLowerInvariant();
            if (args[i].StartsWith("--format=", StringComparison.OrdinalIgnoreCase))
                return args[i][9..].ToLowerInvariant();
        }

        return "json";
    }

    private static async Task<int> ExecuteActionAsync(string format, Func<Task<int>> action)
    {
        try
        {
            return await action();
        }
        catch (Exception ex)
        {
            return HandleException(format, ex);
        }
    }

    private static RootCommand BuildCommandTree(OptionDefinitions defs, CancellationToken rootCt)
    {
        var root = new RootCommand("YouTube API CLI - Native-AOT command-line frontend for YouTube data.");
        defs.AddToCommand(root);

        // 1. video
        root.Subcommands.Add(BuildVideoCommand(defs, rootCt));

        // 2. search
        root.Subcommands.Add(BuildSearchCommand(defs, rootCt));

        // 3. suggestions
        root.Subcommands.Add(BuildSuggestionsCommand(defs, rootCt));

        // 4. channel
        root.Subcommands.Add(BuildChannelCommand(defs, rootCt));

        // 5. playlist
        root.Subcommands.Add(BuildPlaylistCommand(defs, rootCt));

        // 6. comments
        root.Subcommands.Add(BuildCommentsCommand(defs, rootCt));

        // 7. feed
        root.Subcommands.Add(BuildFeedCommand(defs, rootCt));

        // 8. account
        root.Subcommands.Add(BuildAccountCommand(defs, rootCt));

        // 9. rating
        root.Subcommands.Add(BuildRatingCommand(defs, rootCt));

        // 10. history
        root.Subcommands.Add(BuildHistoryCommand(defs, rootCt));

        return root;
    }

    private static YouTubeClient CreateClient(GlobalOptions options)
    {
        YouTubeCookieAuthentication? auth = null;
        if (!string.IsNullOrWhiteSpace(options.CookiesPath))
        {
            if (!File.Exists(options.CookiesPath))
                throw new ArgumentException($"Cookie file not found: {options.CookiesPath}");

            using var stream = File.OpenRead(options.CookiesPath);
            auth = YouTubeCookieAuthentication.FromNetscape(stream);
        }

        var clientOptions = new YouTubeClientOptions
        {
            Language = options.Language,
            Region = options.Region,
            Authentication = auth,
            InnerTube = new InnerTubeOptions
            {
                VisitorData = options.VisitorData,
                RolloutToken = options.RolloutToken,
                ProofOfOriginToken = options.ProofOfOriginToken,
                AuthUser = options.AuthUser,
                PageId = options.PageId
            }
        };

        return new YouTubeClient(clientOptions);
    }

    private static void ValidateOptions(GlobalOptions options, bool isCollection)
    {
        if (options is { All: true, HasExplicitPages: true })
            throw new ArgumentException("--all and --pages are mutually exclusive.");

        if (options.Pages <= 0) throw new ArgumentException("--pages must be a positive integer.");

        if (!string.Equals(options.Format, "json", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(options.Format, "ndjson", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(options.Format, "table", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Invalid format '{options.Format}'. Valid formats are json, ndjson, table.");

        if (isCollection) return;
        if (options.HasExplicitContinuation)
            throw new ArgumentException("--continuation is only supported for collection commands.");

        if (options.All || options.HasExplicitPages)
            throw new ArgumentException(
                "Pagination options (--pages, --all) are only supported for collection commands.");
    }
}
