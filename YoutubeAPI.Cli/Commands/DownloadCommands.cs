using System.CommandLine;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.Streams;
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
        var storyboards = new Option<bool>("--storyboards") { Description = "Write storyboard sheets and metadata as a ZIP sidecar." };
        var writeMetadata = new Option<bool>("--write-metadata") { Description = "Write full video metadata to a .info.json sidecar." };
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
        var videoCodec = new Option<string?>("--video-codec") { Description = "Filter video streams by codec (e.g. avc1, vp9, av1)." };
        var audioCodec = new Option<string?>("--audio-codec") { Description = "Filter audio streams by codec (e.g. opus, mp4a, aac)." };
        var videoItag = new Option<int?>("--video-itag") { Description = "Select a specific video stream by itag." };
        var audioItag = new Option<int?>("--audio-itag") { Description = "Select a specific audio stream by itag." };
        var overwrite = new Option<bool>("--overwrite") { Description = "Replace existing files." };
        var skipExisting = new Option<bool>("--skip-existing") { Description = "Skip existing files." };
        var failFast = new Option<bool>("--fail-fast") { Description = "Stop scheduling downloads after a failure." };
        var liveFromStart = new Option<bool>("--live-from-start") { Description = "Record live streams from the start of the DVR window when available." };
        var waitForLive = new Option<bool>("--wait-for-live") { Description = "Wait for upcoming live streams or premieres to start before recording." };
        var liveDuration = new Option<string?>("--live-duration") { Description = "Maximum duration to record a live stream (e.g. 30s, 5m, 00:10:00)." };
        var writeLiveChat = new Option<bool>("--write-live-chat") { Description = "Archive live chat (or live chat replay for ended streams) to a .live_chat.ndjson sidecar." };
        var liveChatMode = new Option<string>("--live-chat-mode") { DefaultValueFactory = _ => "all", Description = "Chat view when archiving live chat: top or all." };
        command.Arguments.Add(targets);
        command.Options.Add(quality); command.Options.Add(audio); command.Options.Add(audioFormat); command.Options.Add(subtitles);
        command.Options.Add(subtitleLanguageOption);
        command.Options.Add(thumbnail); command.Options.Add(storyboards); command.Options.Add(embedSubs); command.Options.Add(embedThumbnail);
        command.Options.Add(thumbnail); command.Options.Add(writeMetadata); command.Options.Add(embedSubs); command.Options.Add(embedThumbnail);
        command.Options.Add(output); command.Options.Add(outputDir); command.Options.Add(concurrency); command.Options.Add(retries);
        command.Options.Add(keepPartial);
        command.Options.Add(ffmpeg); command.Options.Add(playlist); command.Options.Add(noPlaylist); command.Options.Add(preferMuxed);
        command.Options.Add(noFallback); command.Options.Add(videoCodec); command.Options.Add(audioCodec);
        command.Options.Add(videoItag); command.Options.Add(audioItag);
        command.Options.Add(overwrite); command.Options.Add(skipExisting); command.Options.Add(failFast);
        command.Options.Add(liveFromStart); command.Options.Add(waitForLive); command.Options.Add(liveDuration);
        command.Options.Add(writeLiveChat); command.Options.Add(liveChatMode);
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
            var audioOnly = parse.GetValue(audio) || format is not null;
            var requestedVideoCodec = parse.GetResult(videoCodec) is { Implicit: false }
                ? RequireNonEmpty(parse.GetValue(videoCodec), "--video-codec")
                : null;
            var requestedAudioCodec = parse.GetResult(audioCodec) is { Implicit: false }
                ? RequireNonEmpty(parse.GetValue(audioCodec), "--audio-codec")
                : null;
            var requestedVideoItag = parse.GetValue(videoItag);
            var requestedAudioItag = parse.GetValue(audioItag);
            if (requestedVideoItag <= 0) throw new ArgumentException("--video-itag must be positive.");
            if (requestedAudioItag <= 0) throw new ArgumentException("--audio-itag must be positive.");
            if (audioOnly && (requestedVideoCodec is not null || requestedVideoItag is not null))
                throw new ArgumentException("--video-codec and --video-itag cannot be used with --audio-only or --audio-format.");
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
            var interactive = IsInteractive(global);
            Func<string, CancellationToken, Task<bool>>? prompt = null;
            if (interactive && !global.Yes && !playlistSpecified && !chooseVideo)
                prompt = async (value, ct) =>
                {
                    Console.Error.Write($"Treat ambiguous target '{value}' as a playlist? [y/N] ");
                    var answer = await Console.In.ReadLineAsync(ct);
                    return string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase) || string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
                };
            var sources = await DownloadTargets.ResolveAsync(sourceArgs, playlistSpecified ? choosePlaylist : chooseVideo ? false : null, prompt, token);
            var ffmpegPath = DownloadRunner.ResolveFfmpegPath(parse.GetValue(ffmpeg), config);
            var languages = parse.GetValue(subtitleLanguageOption)?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (languages is { Length: 0 })
                throw new ArgumentException("--sub-langs requires at least one language tag.");
            IReadOnlyList<string>? subtitleLanguages = languages ?? (parse.GetValue(subtitles) ? AllSubtitleLanguages : null);
            var fromStart = parse.GetValue(liveFromStart);
            var waitLive = parse.GetValue(waitForLive);
            var liveDurRaw = parse.GetValue(liveDuration);
            TimeSpan? maxLiveDuration = liveDurRaw is null ? null : LiveCommands.ParseDuration(liveDurRaw, "--live-duration");
            var archiveChat = parse.GetValue(writeLiveChat);
            var chatMode = LiveCommands.ParseChatMode(parse.GetValue(liveChatMode) ?? "all");
            var liveOptions = fromStart || waitLive || maxLiveDuration.HasValue || archiveChat
                ? new LiveDownloadOptions
                {
                    FromStart = fromStart,
                    WaitForLive = waitLive,
                    MaxDuration = maxLiveDuration,
                    WriteLiveChat = archiveChat,
                    LiveChatMode = chatMode
                }
                : null;
            var downloadOptions = new DownloadOptions
            {
                Mode = audioOnly ? DownloadMode.AudioOnly : DownloadMode.Combined,
                MaxHeight = maxHeight,
                AudioFormat = format == "native" ? null : format,
                PreferMuxed = parse.GetValue(preferMuxed),
                AllowMuxedFallback = !parse.GetValue(noFallback),
                VideoFilter = BuildVideoFilter(requestedVideoCodec, requestedVideoItag),
                AudioFilter = BuildAudioFilter(requestedAudioCodec, requestedAudioItag),
                FfmpegPath = ffmpegPath,
                OutputTemplate = DownloadRunner.MakeTemplate(parse.GetValue(output), parse.GetValue(outputDir)),
                ConflictPolicy = replace ? DownloadConflictPolicy.Overwrite : skip ? DownloadConflictPolicy.Skip : DownloadConflictPolicy.Rename,
                SubtitleLanguages = subtitleLanguages,
                WriteThumbnail = parse.GetValue(thumbnail),
                WriteStoryboards = parse.GetValue(storyboards),
                WriteMetadata = parse.GetValue(writeMetadata),
                EmbedSubtitles = parse.GetValue(embedSubs),
                EmbedThumbnail = parse.GetValue(embedThumbnail),
                KeepPartialOnInterruption = parse.GetValue(keepPartial),
                MaxRetries = retryCount,
                Live = liveOptions
            };
            using var client = CreateClient(global);
            return await DownloadRunner.ExecuteAsync(
                client,
                sources,
                downloadOptions,
                new DownloadBatchOptions { Concurrency = count, FailFast = parse.GetValue(failFast) },
                global,
                interactive,
                token);
        });
        return command;
    }

    private static string RequireNonEmpty(string? value, string optionName) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"{optionName} cannot be empty.")
            : value.Trim();

    internal static Func<IVideoStreamInfo, bool>? BuildVideoFilter(string? codec, int? itag)
    {
        if (codec is null && itag is null) return null;
        return stream =>
            (itag is null || stream.Itag == itag.Value)
            && (codec is null || MatchesVideoCodec(stream, codec));
    }

    internal static Func<IAudioStreamInfo, bool>? BuildAudioFilter(string? codec, int? itag)
    {
        if (codec is null && itag is null) return null;
        return stream =>
            (itag is null || stream.Itag == itag.Value)
            && (codec is null || MatchesAudioCodec(stream, codec));
    }

    private static bool MatchesVideoCodec(IVideoStreamInfo stream, string requested)
    {
        var candidate = stream.VideoCodec ?? stream.Codecs ?? stream.MimeType;
        return requested.Trim().ToLowerInvariant() switch
        {
            "av1" or "av01" => Contains(candidate, "av01") || Contains(candidate, "av1"),
            "vp9" or "vp09" => Contains(candidate, "vp09") || Contains(candidate, "vp9"),
            "avc" or "avc1" or "h264" or "h.264" => Contains(candidate, "avc1") || Contains(candidate, "avc"),
            var other => Contains(candidate, other)
        };
    }

    private static bool MatchesAudioCodec(IAudioStreamInfo stream, string requested)
    {
        var candidate = stream.AudioCodec ?? stream.Codecs ?? stream.MimeType;
        return requested.Trim().ToLowerInvariant() switch
        {
            "aac" or "mp4a" => Contains(candidate, "mp4a") || Contains(candidate, "aac"),
            var other => Contains(candidate, other)
        };
    }

    private static bool Contains(string? value, string token) =>
        value is not null && value.Contains(token, StringComparison.OrdinalIgnoreCase);
}
