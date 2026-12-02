using System.CommandLine;
using System.CommandLine.Help;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var definitions = GlobalOptions.CreateDefinitions();
        var root = BuildRoot(definitions);
        var result = root.Parse(args);

        try
        {
            if (result.Errors.Count != 0)
            {
                WriteError(result, "UsageError", string.Join("; ", result.Errors.Select(error => error.Message)));
                return 2;
            }

            // System.CommandLine supplies the cancellation token for Ctrl+C and process termination.
            return await result.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
        }
        catch (Exception error)
        {
            var (code, type, message) = error switch
            {
                OperationCanceledException => (130, nameof(OperationCanceledException), "Operation was canceled."),
                AuthenticationRequiredException or AuthenticationExpiredException or PermissionDeniedException
                    => (3, error.GetType().Name, error.Message),
                ResourceNotFoundException or ResourceUnavailableException or CommentsUnavailableException
                    => (4, error.GetType().Name, error.Message),
                YouTubeException or HttpRequestException => (5, error.GetType().Name, error.Message),
                ArgumentException or FormatException => (2, "UsageError", error.Message),
                _ => (1, error.GetType().Name, error.Message)
            };
            WriteError(result, type, message);
            return code;
        }

        void WriteError(ParseResult parseResult, string type, string message) =>
            OutputFormatter.WriteError(definitions.GetErrorFormat(parseResult), type, message);
    }

    private static RootCommand BuildRoot(OptionDefinitions definitions)
    {
        var root = new RootCommand("Browse YouTube, download media, and manage your account from the terminal.");
        definitions.AddToCommand(root);
        root.Subcommands.Add(VideoCommands.Build(definitions));
        root.Subcommands.Add(DownloadCommands.Build(definitions));
        root.Subcommands.Add(ChannelCommands.Build(definitions));
        root.Subcommands.Add(PlaylistCommands.Build(definitions));
        root.Subcommands.Add(SearchCommands.Build(definitions));
        root.Subcommands.Add(AccountCommands.Build(definitions));
        root.Subcommands.Add(ConfigCommands.Build(definitions));

        var help = new HelpAction();
        UseHelpForGroups(root);
        return root;

        void UseHelpForGroups(Command group)
        {
            if (group.Subcommands.Count == 0)
                return;

            if (group.Action is null)
                group.SetAction(help.Invoke);

            foreach (var child in group.Subcommands)
                UseHelpForGroups(child);
        }
    }
}
