using System.CommandLine;
using Spectre.Console;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;

namespace YoutubeAPI.Cli.Commands;

internal static class CommandRuntime
{
    private static readonly AsyncLocal<PendingOutput?> PendingText = new();

    internal static YouTubeClient CreateClient(GlobalOptions options) => ClientFactory.Create(options);

    internal static bool IsInteractive(GlobalOptions options) =>
        !options.NoInteractive && options.Format == "text" &&
        !Console.IsInputRedirected && !Console.IsOutputRedirected && !Console.IsErrorRedirected;

    internal static void SetNetworkAction(
        Command command,
        OptionDefinitions definitions,
        Func<ParseResult, GlobalOptions, CancellationToken, Task<int>> action,
        Func<ParseResult, string>? confirmation = null)
    {
        command.SetAction(async (result, cancellationToken) =>
        {
            PaginationOptions.ValidateScope(result);
            var options = definitions.Parse(result);
            var interactive = IsInteractive(options);

            if (confirmation is not null && !options.Yes)
            {
                var question = confirmation(result);
                if (!interactive)
                    throw new ArgumentException("Confirmation is required. Re-run with --yes to proceed without a prompt.");

                Console.Error.Write($"{Ansi.SingleLine(question)} [y/N] ");
                var answer = (await Console.In.ReadLineAsync(cancellationToken))?.Trim();
                if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
                    throw new OperationCanceledException("No changes made.", cancellationToken);
            }

            if (!interactive || options.Quiet)
                return await action(result, options, cancellationToken);

            var console = Ansi.CreateErrorConsole(options.NoColor);
            if (!console.Profile.Capabilities.Ansi)
                return await action(result, options, cancellationToken);

            var pending = new PendingOutput();
            int exitCode;
            PendingText.Value = pending;
            try
            {
                exitCode = await console.Status().StartAsync("Contacting YouTube…",
                    _ => action(result, options, cancellationToken));
            }
            finally
            {
                PendingText.Value = null;
            }

            pending.Render?.Invoke(Console.Out);
            return exitCode;
        });
    }

    internal static void WriteText(Action<TextWriter> render)
    {
        if (PendingText.Value is { } pending)
            pending.Render += render;
        else
            render(Console.Out);
    }

    private sealed class PendingOutput
    {
        internal Action<TextWriter>? Render { get; set; }
    }
}
