using Spectre.Console;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Downloads;

namespace YoutubeAPI.Cli.Commands;

internal static class DownloadPrompt
{
    private static readonly string[] AllSubtitleLanguages = ["*"];

    private enum DownloadExtra
    {
        Subtitles,
        EmbedSubtitles,
        Thumbnail,
        EmbedThumbnail,
        Storyboards
    }

    internal static async Task<DownloadOptions> PromptOptionsAsync(
        IAnsiConsole console,
        CliConfig config,
        CancellationToken token)
    {
        var modePrompt = new SelectionPrompt<Choice<DownloadMode>>()
            .Title("Select media type:")
            .UseConverter(FormatChoice);
        modePrompt.AddChoice(new Choice<DownloadMode>(DownloadMode.Combined, "Video + Audio"));
        modePrompt.AddChoice(new Choice<DownloadMode>(DownloadMode.AudioOnly, "Audio only"));
        var mode = (await console.PromptAsync(modePrompt, token)).Value;

        int? maxHeight = null;
        string? audioFormat = null;

        if (mode == DownloadMode.Combined)
        {
            var qualityPrompt = new SelectionPrompt<Choice<int?>>()
                .Title("Select maximum video quality:")
                .UseConverter(FormatChoice);
            qualityPrompt.AddChoice(new Choice<int?>(null, "Best available"));
            qualityPrompt.AddChoice(new Choice<int?>(2160, "2160p (4K)"));
            qualityPrompt.AddChoice(new Choice<int?>(1080, "1080p"));
            qualityPrompt.AddChoice(new Choice<int?>(720, "720p"));
            qualityPrompt.AddChoice(new Choice<int?>(480, "480p"));
            qualityPrompt.AddChoice(new Choice<int?>(360, "360p"));
            maxHeight = (await console.PromptAsync(qualityPrompt, token)).Value;
        }
        else
        {
            var formatPrompt = new SelectionPrompt<Choice<string?>>()
                .Title("Select audio format:")
                .UseConverter(FormatChoice);
            formatPrompt.AddChoice(new Choice<string?>(null, "Original (native)"));
            formatPrompt.AddChoice(new Choice<string?>("mp3", "MP3"));
            formatPrompt.AddChoice(new Choice<string?>("m4a", "M4A"));
            formatPrompt.AddChoice(new Choice<string?>("opus", "Opus"));
            formatPrompt.AddChoice(new Choice<string?>("flac", "FLAC"));
            audioFormat = (await console.PromptAsync(formatPrompt, token)).Value;
        }

        var dirPrompt = new TextPrompt<string>("Output directory:")
            .DefaultValue(".")
            .AllowEmpty();
        var rawDir = await console.PromptAsync(dirPrompt, token);
        var outputDir = string.IsNullOrWhiteSpace(rawDir) || rawDir.Trim() == "." ? null : rawDir.Trim();

        var extrasPrompt = new MultiSelectionPrompt<Choice<DownloadExtra>>()
            .Title("Optional extras (optional):")
            .NotRequired()
            .InstructionsText("[grey](Press <space> to toggle, <enter> to start download)[/]")
            .UseConverter(FormatChoice);
        extrasPrompt.AddChoice(new Choice<DownloadExtra>(DownloadExtra.Subtitles, "Download subtitles (all languages)"));
        if (mode == DownloadMode.Combined)
            extrasPrompt.AddChoice(new Choice<DownloadExtra>(DownloadExtra.EmbedSubtitles, "Embed subtitles"));
        extrasPrompt.AddChoice(new Choice<DownloadExtra>(DownloadExtra.Thumbnail, "Download thumbnail"));
        extrasPrompt.AddChoice(new Choice<DownloadExtra>(DownloadExtra.Storyboards, "Download storyboard sheets and metadata"));
        if (mode == DownloadMode.Combined || audioFormat != "opus")
            extrasPrompt.AddChoice(new Choice<DownloadExtra>(DownloadExtra.EmbedThumbnail, "Embed thumbnail"));

        var selectedExtras = await console.PromptAsync(extrasPrompt, token);
        var extras = new HashSet<DownloadExtra>();
        foreach (var item in selectedExtras)
            extras.Add(item.Value);

        var embedSubtitles = extras.Contains(DownloadExtra.EmbedSubtitles);
        IReadOnlyList<string>? subtitleLanguages = extras.Contains(DownloadExtra.Subtitles) || embedSubtitles
            ? AllSubtitleLanguages
            : null;

        return new DownloadOptions
        {
            Mode = mode,
            MaxHeight = maxHeight,
            AudioFormat = audioFormat,
            FfmpegPath = DownloadRunner.ResolveFfmpegPath(null, config),
            OutputTemplate = DownloadRunner.MakeTemplate(null, outputDir),
            ConflictPolicy = DownloadConflictPolicy.Rename,
            SubtitleLanguages = subtitleLanguages,
            WriteThumbnail = extras.Contains(DownloadExtra.Thumbnail),
            WriteStoryboards = extras.Contains(DownloadExtra.Storyboards),
            EmbedSubtitles = embedSubtitles,
            EmbedThumbnail = extras.Contains(DownloadExtra.EmbedThumbnail),
            MaxRetries = 2
        };
    }

    private static string FormatChoice<T>(Choice<T> choice) =>
        Markup.Escape(Ansi.SingleLine(choice.Label));

    internal sealed record Choice<T>(T Value, string Label);
}
