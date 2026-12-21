using System.CommandLine;
using System.Globalization;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Videos;
using YoutubeAPI.Models.ValueTypes;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class StoryboardCommands
{
    internal static Command Build(OptionDefinitions definitions)
    {
        var command = new Command("storyboards", "Inspect and download a video's storyboard images.");
        var video = new Argument<string>("video") { Arity = ArgumentArity.ZeroOrOne, Description = "Video ID or URL." };
        command.Arguments.Add(video);
        SetNetworkAction(command, definitions, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(video) ?? throw new ArgumentException("A video ID or URL is required."));
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStoryboardManifestAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, manifest, CliJsonContext.Default.StoryboardManifest, RenderManifest);
            return 0;
        });
        command.Subcommands.Add(BuildInfo(definitions));
        command.Subcommands.Add(BuildSheet(definitions));
        command.Subcommands.Add(BuildPreview(definitions));
        command.Subcommands.Add(BuildArchive(definitions));
        return command;
    }

    private static Command BuildInfo(OptionDefinitions definitions)
    {
        var command = new Command("info", "Inspect a storyboard level.");
        var video = new Argument<string>("video");
        var level = new Argument<int>("level");
        command.Arguments.Add(video); command.Arguments.Add(level);
        SetNetworkAction(command, definitions, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(video)!);
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStoryboardManifestAsync(id, ct);
            var storyboard = manifest.GetLevel(parse.GetValue(level));
            if (storyboard is null) throw new ArgumentException($"Storyboard level {parse.GetValue(level)} does not exist.");
            OutputFormatter.ExecuteSingle(options, storyboard, CliJsonContext.Default.Storyboard, RenderStoryboardInfo);
            return 0;
        });
        return command;
    }

    private static Command BuildSheet(OptionDefinitions definitions)
    {
        var command = new Command("sheet", "Download an original storyboard sheet.");
        var video = new Argument<string>("video"); var level = new Argument<int>("level"); var index = new Argument<int>("index");
        var output = OutputOption("Storyboard sheet output path.");
        command.Arguments.Add(video); command.Arguments.Add(level); command.Arguments.Add(index); command.Options.Add(output);
        SetNetworkAction(command, definitions, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(video)!);
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStoryboardManifestAsync(id, ct);
            var storyboard = manifest.GetLevel(parse.GetValue(level)) ?? throw new ArgumentException("Storyboard level does not exist.");
            var sheetIndex = parse.GetValue(index);
            if (sheetIndex < 0 || sheetIndex >= storyboard.SheetCount)
                throw new ArgumentException("Storyboard sheet index is out of range.");
            var sheet = storyboard.GetSheet(sheetIndex);
            var extension = Path.GetExtension(sheet.Url.AbsolutePath);
            var path = Path.GetFullPath(parse.GetValue(output) ?? $"{id}-storyboard-{storyboard.Level}-{sheetIndex}{extension}");
            await sheet.DownloadAsync(path, ct);
            WriteFileResult(options, id, path);
            return 0;
        });
        return command;
    }

    private static Command BuildPreview(OptionDefinitions definitions)
    {
        var command = new Command("preview", "Download a storyboard frame as PNG.");
        var video = new Argument<string>("video"); var timestamp = new Argument<string>("timestamp");
        var level = new Option<int?>("--level") { Description = "Storyboard level (defaults to best)." };
        var ffmpeg = new Option<string?>("--ffmpeg-path") { Description = "Path to ffmpeg executable." };
        var output = OutputOption("PNG output path.");
        command.Arguments.Add(video); command.Arguments.Add(timestamp);
        command.Options.Add(level); command.Options.Add(ffmpeg); command.Options.Add(output);
        SetNetworkAction(command, definitions, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(video)!);
            var time = ParseTimestamp(parse.GetValue(timestamp)!);
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStoryboardManifestAsync(id, ct);
            var frame = (parse.GetValue(level) is int requested
                ? (manifest.GetLevel(requested) ?? throw new ArgumentException($"Storyboard level {requested} does not exist.")).GetFrameAt(time)
                : manifest.GetFrameAt(time)) ?? throw new ArgumentException("No storyboard frame exists at that timestamp.");
            var seconds = (decimal)time.Ticks / TimeSpan.TicksPerSecond;
            var path = Path.GetFullPath(parse.GetValue(output) ??
                string.Create(CultureInfo.InvariantCulture, $"{id}-storyboard-{seconds:0.#######}.png"));
            var executable = DownloadRunner.ResolveFfmpegPath(parse.GetValue(ffmpeg), CliConfig.Load());
            await frame.DownloadAsync(path, executable, ct);
            WriteFileResult(options, id, path);
            return 0;
        });
        return command;
    }

    private static Command BuildArchive(OptionDefinitions definitions)
    {
        var command = new Command("archive", "Download original storyboard sheets and metadata as a ZIP archive.");
        var video = new Argument<string>("video"); var output = OutputOption("ZIP archive output path.");
        command.Arguments.Add(video); command.Options.Add(output);
        SetNetworkAction(command, definitions, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(video)!);
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStoryboardManifestAsync(id, ct);
            var path = Path.GetFullPath(parse.GetValue(output) ?? $"{id}-storyboards.zip");
            await manifest.DownloadAsync(path, ct);
            WriteFileResult(options, id, path);
            return 0;
        });
        return command;
    }

    private static Option<string?> OutputOption(string description)
    {
        var option = new Option<string?>("--output") { Description = description };
        option.Aliases.Add("-o");
        return option;
    }

    internal static TimeSpan ParseTimestamp(string input)
    {
        var parts = input.Split(':');
        if (parts.Length <= 3 &&
            decimal.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds))
        {
            if (parts.Length == 1) return FromSeconds(seconds);
            if (seconds < 60 && int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            {
                if (parts.Length == 2) return FromSeconds(60m * minutes + seconds);
                if (minutes < 60 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours))
                    return FromSeconds(3600m * hours + 60m * minutes + seconds);
            }
        }
        throw InvalidTimestamp();

        static TimeSpan FromSeconds(decimal seconds) => seconds <= (decimal)TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond
            ? TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond)) : throw InvalidTimestamp();
        static ArgumentException InvalidTimestamp() => new("Timestamp must be non-negative seconds or a clock time (MM:SS or HH:MM:SS).");
    }

    private static void WriteFileResult(GlobalOptions options, VideoId id, string path) =>
        OutputFormatter.ExecuteSingle(options, new StoryboardFileResult(id, path), CliJsonContext.Default.StoryboardFileResult,
            static (file, writer) => writer.WriteLine(file.Path));

    private static void RenderManifest(StoryboardManifest manifest, TextWriter writer)
    {
        writer.WriteLine($"Video: {manifest.VideoId}");
        writer.WriteLine($"Duration: {manifest.Duration?.ToString() ?? "unknown"}");
        if (manifest.Levels.Count == 0) writer.WriteLine("No finite storyboard levels available.");
        foreach (var level in manifest.Levels) RenderStoryboard(level, writer);
        if (manifest.Live is not null) writer.WriteLine($"Live storyboard: {manifest.Live.Width}x{manifest.Live.Height}");
    }

    private static void RenderStoryboardInfo(Storyboard storyboard, TextWriter writer)
    {
        RenderStoryboard(storyboard, writer);
        writer.WriteLine($"Grid: {storyboard.Columns} columns × {storyboard.Rows} rows");
        writer.WriteLine($"Expires: {storyboard.ExpiresAt?.ToString("O", CultureInfo.InvariantCulture) ?? "not specified"}");
        writer.WriteLine($"URL template: {storyboard.UrlTemplate}");
    }

    private static void RenderStoryboard(Storyboard storyboard, TextWriter writer) =>
        writer.WriteLine($"Level {storyboard.Level}: {storyboard.Width}x{storyboard.Height}, {storyboard.FrameCount} frames, {storyboard.SheetCount} sheets, interval {storyboard.FrameInterval?.ToString() ?? "unknown"}");
}
