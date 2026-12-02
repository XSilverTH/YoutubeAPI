using System.CommandLine;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;

namespace YoutubeAPI.Cli.Commands;

public static class ConfigCommands
{
    public static Command Build(OptionDefinitions defs)
    {
        var command = new Command("config", "Manage ytapi configuration.");
        var show = new Command("show", "Show effective configuration.");
        show.SetAction(parse =>
        {
            var saved = CliConfig.Load();
            var options = defs.Parse(parse, saved);
            var ffmpegPath = Environment.GetEnvironmentVariable("YTAPI_FFMPEG_PATH") ?? saved.FfmpegPath;
            var shown = new CliConfig
            {
                Cookies = options.CookiesPath,
                Hl = options.Language,
                Gl = options.Region,
                Format = defs.GetPreferredFormat(parse, saved),
                FfmpegPath = NormalizeFfmpegPath(ffmpegPath),
                Pretty = options.Pretty
            };
            OutputFormatter.ExecuteSingle(options, shown, CliJsonContext.Default.CliConfig,
                (_, writer) =>
                {
                    writer.WriteLine($"Cookies: {Ansi.SingleLine(shown.Cookies ?? "(not set)")}");
                    writer.WriteLine($"HL: {Ansi.SingleLine(shown.Hl ?? "en")}");
                    writer.WriteLine($"GL: {Ansi.SingleLine(shown.Gl ?? "US")}");
                    writer.WriteLine($"Format: {Ansi.SingleLine(shown.Format ?? "auto")}");
                    writer.WriteLine($"Pretty: {shown.Pretty}");
                    writer.WriteLine($"FFmpeg path: {Ansi.SingleLine(shown.FfmpegPath ?? "(not set)")}");
                });
            return 0;
        });
        command.Subcommands.Add(show);

        var path = new Command("path", "Print the configuration file path.");
        path.SetAction(parse =>
        {
            var options = ResolveOptions(parse, defs, LoadForPath());
            OutputFormatter.ExecuteSingle(options, CliConfig.GetPath(), CliJsonContext.Default.String,
                (value, writer) => writer.WriteLine(Ansi.SingleLine(value)));
            return 0;
        });
        command.Subcommands.Add(path);

        var keyArg = new Argument<string>("key") { Description = "Configuration key: cookies, hl, gl, format, pretty, or ffmpeg-path." };
        var valueArg = new Argument<string>("value") { Description = "Value to save." };
        var set = new Command("set", "Set a configuration value.");
        set.Arguments.Add(keyArg); set.Arguments.Add(valueArg);
        set.SetAction(parse =>
        {
            var key = parse.GetValue(keyArg)!;
            var value = parse.GetValue(valueArg);
            if (key.Length == 0) throw new ArgumentException("Configuration key is required.");
            if (key == "cookies" && !string.IsNullOrWhiteSpace(value))
                value = Path.GetFullPath(value);
            if (key == "ffmpeg-path" && !string.IsNullOrWhiteSpace(value))
                value = NormalizeFfmpegPath(value);
            var updated = Update(CliConfig.Load(), key, value);
            var options = ResolveOptions(parse, defs, updated);
            updated.Save();
            OutputFormatter.ExecuteSingle(options, updated, CliJsonContext.Default.CliConfig,
                (_, writer) => writer.WriteLine($"Set {Ansi.SingleLine(key)}."));
            return 0;
        });
        command.Subcommands.Add(set);

        var unsetKeyArg = new Argument<string>("key") { Description = "Configuration key: cookies, hl, gl, format, pretty, or ffmpeg-path." };
        var unset = new Command("unset", "Unset a configuration value.");
        unset.Arguments.Add(unsetKeyArg);
        unset.SetAction(parse =>
        {
            var key = parse.GetValue(unsetKeyArg)!;
            if (key.Length == 0) throw new ArgumentException("Configuration key is required.");
            var updated = Update(CliConfig.Load(), key, null);
            var options = ResolveOptions(parse, defs, updated);
            updated.Save();
            OutputFormatter.ExecuteSingle(options, updated, CliJsonContext.Default.CliConfig,
                (_, writer) => writer.WriteLine($"Unset {Ansi.SingleLine(key)}."));
            return 0;
        });
        command.Subcommands.Add(unset);
        return command;
    }

    private static GlobalOptions ResolveOptions(ParseResult parse, OptionDefinitions defs, CliConfig config)
    {
        if (config.Format is { } saved && Environment.GetEnvironmentVariable("YT_FORMAT") is null &&
            parse.GetResult(defs.Format) is not { Implicit: false } && !IsFormatShortcut(parse, defs) &&
            saved.ToLowerInvariant() is not ("auto" or "text" or "table" or "json" or "ndjson"))
            config = config with { Format = "auto" };
        return defs.Parse(parse, config);
    }

    private static bool IsFormatShortcut(ParseResult parse, OptionDefinitions defs) =>
        parse.GetResult(defs.Json) is { Implicit: false } ||
        parse.GetResult(defs.Ndjson) is { Implicit: false } ||
        parse.GetResult(defs.Text) is { Implicit: false };


    private static CliConfig LoadForPath()
    {
        try { return CliConfig.Load(); }
        catch (FormatException) { return new CliConfig(); }
    }

    private static CliConfig Update(CliConfig config, string key, string? value) => key switch
    {
        "cookies" => config with { Cookies = value },
        "hl" => config with { Hl = value },
        "gl" => config with { Gl = value },
        "format" => config with { Format = ValidateFormat(value) },
        "pretty" => config with { Pretty = value is null ? null : bool.TryParse(value, out var parsed) ? parsed : throw new ArgumentException("pretty must be true or false.") },
        "ffmpeg-path" => config with { FfmpegPath = value },
        _ => throw new ArgumentException($"Unknown config key '{key}'. Valid keys: cookies, hl, gl, format, pretty, ffmpeg-path.")
    };

    private static string? NormalizeFfmpegPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        return value.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0 ||
               Path.IsPathFullyQualified(value)
            ? Path.GetFullPath(value)
            : value;
    }

    private static string? ValidateFormat(string? value)
    {
        var normalized = value?.ToLowerInvariant();
        return normalized switch
        {
            null => null,
            "auto" or "text" or "json" or "ndjson" => normalized,
            "table" => "text",
            _ => throw new ArgumentException("format must be auto, text, json, or ndjson.")
        };
    }
}
