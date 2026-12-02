using Spectre.Console;

namespace YoutubeAPI.Cli.Formatting;

internal static class Ansi
{
    internal static IAnsiConsole CreateErrorConsole(bool noColor) => AnsiConsole.Create(new AnsiConsoleSettings
    {
        Out = new AnsiConsoleOutput(Console.Error),
        ColorSystem = noColor ? ColorSystemSupport.NoColors : ColorSystemSupport.Detect
    });

    internal static void WriteError(string message)
    {
        var line = SingleLine(message);
        if (Console.IsErrorRedirected || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")))
        {
            Console.Error.WriteLine($"Error: {line}");
            return;
        }

        CreateErrorConsole(noColor: false).MarkupLine($"[red]Error:[/] {Markup.Escape(line)}");
    }

    internal static string SingleLine(string value)
    {
        if (!value.Any(char.IsControl))
            return value;

        return string.Create(value.Length, value, static (destination, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                destination[i] = char.IsControl(source[i]) ? ' ' : source[i];
        });
    }
}
