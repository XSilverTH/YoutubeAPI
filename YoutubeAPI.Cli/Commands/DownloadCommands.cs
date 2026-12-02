using System.CommandLine;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Downloads;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class DownloadCommands
{
    private static readonly string[] AllSubtitleLanguages = ["*"];

    internal static Command Build(OptionDefinitions defs)
    {
        var command = new Command("download", "Download videos or playlists.");
        var targets = new Argument<string[]>("video-or-playlist") { Arity = ArgumentArity.OneOrMore };
        var quality = new Option<string?>("--quality") { Description = "Quality: best or a maximum height such as 720p." };
        var audio = new Option<bool>("--audio-only") { Description = "Download audio only." };
        audio.Aliases.Add("-x");
        var audioFormat = new Option<string?>("--audio-format") { Description = "Audio format: native, mp3, m4a, opus, or flac." };
        var subtitles = new Option<bool>("--subtitles") { Description = "Write subtitle sidecars (all languages unless --sub-langs is set)." };
        var subtitleLanguageOption = new Option<string?>("--sub-langs") { Description = "Write subtitle sidecars for these comma-separated language tags." };
        var thumbnail = new Option<bool>("--thumbnail") { Description = "Write thumbnail sidecar." };
        thumbnail.Aliases.Add("--write-thumbnail");
        var embedSubs = new Option<bool>("--embed-subs") { Description = "Embed downloaded subtitles." };
        var embedThumbnail = new Option<bool>("--embed-thumbnail") { Description = "Embed thumbnail." };
        var output = new Option<string?>("--output") { Description = "Output filename template." };
        output.Aliases.Add("-o");
        var outputDir = new Option<string?>("--output-dir") { Description = "Output directory." };
        var concurrency = new Option<int>("--concurrency") { Description = "Maximum simultaneous downloads.", DefaultValueFactory = _ => 2 };
        concurrency.Aliases.Add("-j");
        var retries = new Option<int>("--retries") { Description = "Maximum retries per item.", DefaultValueFactory = _ => 2 };
        var keepPartial = new Option<bool>("--keep-partial") { Description = "Keep partial files after Ctrl+C so a later run can resume." };
        var ffmpeg = new Option<string?>("--ffmpeg-path") { Description = "Path to ffmpeg executable." };
        var playlist = new Option<bool>("--playlist") { Description = "Treat ambiguous targets as playlists." };
        var noPlaylist = new Option<bool>("--no-playlist") { Description = "Treat ambiguous targets as videos." };
        var preferMuxed = new Option<bool>("--prefer-muxed") { Description = "Prefer a muxed audio/video stream." };
        var noFallback = new Option<bool>("--no-muxed-fallback") { Description = "Disable fallback to muxed streams." };
        var overwrite = new Option<bool>("--overwrite") { Description = "Replace existing files." };
        var skipExisting = new Option<bool>("--skip-existing") { Description = "Skip existing files." };
        var failFast = new Option<bool>("--fail-fast") { Description = "Stop scheduling downloads after a failure." };
        command.Arguments.Add(targets);
        command.Options.Add(quality); command.Options.Add(audio); command.Options.Add(audioFormat); command.Options.Add(subtitles);
        command.Options.Add(subtitleLanguageOption);
        command.Options.Add(thumbnail); command.Options.Add(embedSubs); command.Options.Add(embedThumbnail);
        command.Options.Add(output); command.Options.Add(outputDir); command.Options.Add(concurrency); command.Options.Add(retries);
        command.Options.Add(keepPartial);
        command.Options.Add(ffmpeg); command.Options.Add(playlist); command.Options.Add(noPlaylist); command.Options.Add(preferMuxed);
        command.Options.Add(noFallback); command.Options.Add(overwrite); command.Options.Add(skipExisting); command.Options.Add(failFast);
        command.SetAction(async (parse, token) =>
        {
            PaginationOptions.ValidateScope(parse);
            var config = CliConfig.Load();
            var global = defs.Parse(parse, config);
            var sourceArgs = parse.GetValue(targets) ?? [];
            var qualityValue = parse.GetValue(quality);
            int? maxHeight = null;
            if (qualityValue is not null && !qualityValue.Equals("best", StringComparison.OrdinalIgnoreCase))
            {
                var number = qualityValue.EndsWith('p') || qualityValue.EndsWith('P') ? qualityValue[..^1] : qualityValue;
                if (!int.TryParse(number, out var parsedHeight) || parsedHeight <= 0)
                    throw new ArgumentException("--quality must be 'best' or a positive height such as 720p.");
                maxHeight = parsedHeight;
            }
            var format = parse.GetValue(audioFormat)?.ToLowerInvariant();
            if (format is not null && format is not ("native" or "mp3" or "m4a" or "opus" or "flac"))
                throw new ArgumentException("--audio-format must be native, mp3, m4a, opus, or flac.");
            var count = parse.GetValue(concurrency);
            var retryCount = parse.GetValue(retries);
            if (count <= 0) throw new ArgumentException("--concurrency must be positive.");
            if (retryCount < 0) throw new ArgumentException("--retries cannot be negative.");
            var playlistSpecified = parse.GetResult(playlist) is { Implicit: false };
            var choosePlaylist = parse.GetValue(playlist);
            var chooseVideo = parse.GetValue(noPlaylist);
            if (playlistSpecified && chooseVideo) throw new ArgumentException("--playlist and --no-playlist are mutually exclusive.");
            var replace = parse.GetValue(overwrite);
            var skip = parse.GetValue(skipExisting);
            if (replace && skip) throw new ArgumentException("--overwrite and --skip-existing are mutually exclusive.");
            var interactive = !global.NoInteractive && global.Format == "text" && !Console.IsInputRedirected && !Console.IsOutputRedirected && !Console.IsErrorRedirected;
            Func<string, CancellationToken, Task<bool>>? prompt = null;
            if (interactive && !global.Yes && !playlistSpecified && !chooseVideo)
                prompt = async (value, ct) =>
                {
                    Console.Error.Write($"Treat ambiguous target '{value}' as a playlist? [y/N] ");
                    var answer = await Console.In.ReadLineAsync(ct);
                    return string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase) || string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
                };
            var sources = await DownloadTargets.ResolveAsync(sourceArgs, playlistSpecified ? choosePlaylist : chooseVideo ? false : null, prompt, token);
            var ffmpegPath = parse.GetValue(ffmpeg) ?? Environment.GetEnvironmentVariable("YTAPI_FFMPEG_PATH") ?? config.FfmpegPath;
            var languages = parse.GetValue(subtitleLanguageOption)?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (languages is { Length: 0 })
                throw new ArgumentException("--sub-langs requires at least one language tag.");
            IReadOnlyList<string>? subtitleLanguages = languages ?? (parse.GetValue(subtitles) ? AllSubtitleLanguages : null);
            var downloadOptions = new DownloadOptions
            {
                Mode = parse.GetValue(audio) || format is not null ? DownloadMode.AudioOnly : DownloadMode.Combined,
                MaxHeight = maxHeight,
                AudioFormat = format == "native" ? null : format,
                PreferMuxed = parse.GetValue(preferMuxed),
                AllowMuxedFallback = !parse.GetValue(noFallback),
                FfmpegPath = ffmpegPath,
                OutputTemplate = MakeTemplate(parse.GetValue(output), parse.GetValue(outputDir)),
                ConflictPolicy = replace ? DownloadConflictPolicy.Overwrite : skip ? DownloadConflictPolicy.Skip : DownloadConflictPolicy.Rename,
                SubtitleLanguages = subtitleLanguages,
                WriteThumbnail = parse.GetValue(thumbnail),
                EmbedSubtitles = parse.GetValue(embedSubs),
                EmbedThumbnail = parse.GetValue(embedThumbnail),
                KeepPartialOnInterruption = parse.GetValue(keepPartial),
                MaxRetries = retryCount
            };
            using var client = CreateClient(global);
            var batch = client.Downloads.CreateBatch(sources, downloadOptions, new DownloadBatchOptions { Concurrency = count, FailFast = parse.GetValue(failFast) });
            int? knownTotal = sources.All(static source => source.VideoId is not null) ? sources.Length : null;
            return await DownloadOutput.RunAsync(batch, global, interactive, token, singleVideo: knownTotal == 1, knownTotal: knownTotal);
        });
        return command;
    }

    private static string MakeTemplate(string? template, string? directory)
    {
        template ??= "%(title)s [%(id)s].%(ext)s";
        return directory is null ? template : Path.Combine(directory, template);
    }
}
