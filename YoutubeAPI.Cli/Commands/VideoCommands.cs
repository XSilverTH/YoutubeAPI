using System.CommandLine;
using System.Globalization;
using System.Text.Json.Serialization.Metadata;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class VideoCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var video = new Command("video", "Video metadata, playback, transcripts, ratings, and comments.");
        video.Subcommands.Add(BuildSingle("info", "Retrieve full video metadata.", defs,
            (client, id, ct) => client.Videos.GetAsync(id, ct),
            CliJsonContext.Default.Video, TableFormatter.RenderVideo));
        video.Subcommands.Add(BuildStreams(defs));
        video.Subcommands.Add(StoryboardCommands.Build(defs));
        video.Subcommands.Add(BuildProgress(defs));
        video.Subcommands.Add(BuildInteractive(defs));
        video.Subcommands.Add(VideoSuggestionsCommands.Build(defs));
        video.Subcommands.Add(BuildReplayHeatmap(defs));
        video.Subcommands.Add(BuildTranscripts(defs));
        video.Subcommands.Add(BuildTranscript(defs));
        video.Subcommands.Add(BuildRating(defs));
        video.Subcommands.Add(BuildRate(defs));
        video.Subcommands.Add(CommentCommands.Build(defs));
        return video;
    }

    private static Command BuildSingle<T>(string name, string description, OptionDefinitions defs,
        Func<YoutubeAPI.YouTubeClient, VideoId, CancellationToken, Task<T>> fetch,
        JsonTypeInfo<T> typeInfo, Action<T, TextWriter> render)
    {
        var command = new Command(name, description);
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (result, options, ct) =>
        {
            var id = VideoId.Parse(result.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var value = await fetch(client, id, ct);
            OutputFormatter.ExecuteSingle(options, value, typeInfo, render);
            return 0;
        });
        return command;
    }

    private static Command BuildStreams(OptionDefinitions defs)
    {
        var command = new Command("streams", "Show available media streams, captions, and manifest metadata.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var bestAudio = new Option<bool>("--best-audio") { Description = "Keep only the preferred audio-only stream." };
        var quality = new Option<string?>("--quality") { Description = "Filter video streams by exact quality label (for example 720p60); a height such as 720 also works." };
        command.Arguments.Add(videoArg);
        command.Options.Add(bestAudio);
        command.Options.Add(quality);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var requestedQuality = parse.GetValue(quality);
            using var client = CreateClient(options);
            var manifest = await client.Videos.GetStreamManifestAsync(id, ct);
            if (parse.GetValue(bestAudio) || requestedQuality is not null)
            {
                var muxed = manifest.MuxedStreams;
                var videos = manifest.VideoOnlyStreams;
                var audio = manifest.AudioOnlyStreams;
                if (requestedQuality is not null)
                {
                    muxed = muxed.Where(s => MatchesQuality(s, requestedQuality)).ToArray();
                    videos = videos.Where(s => MatchesQuality(s, requestedQuality)).ToArray();
                    if (muxed.Count == 0 && videos.Count == 0)
                        throw new ResourceUnavailableException($"No video stream matching quality '{requestedQuality}' is available.");
                }
                if (parse.GetValue(bestAudio))
                {
                    var preferred = manifest.GetBestAudioStream()
                        ?? throw new ResourceUnavailableException("No audio-only stream is available.");
                    audio = [preferred];
                    if (requestedQuality is null)
                    {
                        muxed = [];
                        videos = [];
                    }
                }
                manifest = new StreamManifest(muxed, videos, audio, manifest.ClosedCaptions,
                    manifest.Duration, manifest.ExpiresAt, manifest.UserAgent, manifest.HlsManifestUrl,
                    manifest.DashManifestUrl, manifest.IsLive, manifest.AvailableAt)
                {
                    ClientProfile = manifest.ClientProfile,
                    UsedExperimentalFastStartup = manifest.UsedExperimentalFastStartup
                };
            }
            OutputFormatter.ExecuteSingle(options, manifest, CliJsonContext.Default.StreamManifest,
                TableFormatter.RenderStreamManifest);
            return 0;
        });
        return command;
    }

    private static bool MatchesQuality(IVideoStreamInfo stream, string requested)
    {
        if (string.Equals(stream.QualityLabel, requested, StringComparison.OrdinalIgnoreCase))
            return true;
        return int.TryParse(requested, out var height) && stream.Height == height;
    }

    private static Command BuildInteractive(OptionDefinitions defs)
    {
        var command = new Command("interactive", "Show interactive cards and end-screen metadata for a video.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var save = new Option<string?>("--save") { Description = "Archive interactivity.json in this directory." };
        var noImages = new Option<bool>("--no-images") { Description = "Omit image downloads when saving." };
        command.Arguments.Add(videoArg);
        command.Options.Add(save);
        command.Options.Add(noImages);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var video = await client.Videos.GetAsync(id, ct);
            if (parse.GetValue(save) is { } directory)
                await client.Downloads.ArchiveInteractivityAsync(video, directory,
                    includeImages: !parse.GetValue(noImages), cancellationToken: ct);
            OutputFormatter.ExecuteSingle(options, video.Interactivity,
                CliJsonContext.Default.VideoInteractivity, TableFormatter.RenderVideoInteractivity);
            return 0;
        });
        return command;
    }

    private static Command BuildProgress(OptionDefinitions defs)
    {
        var command = new Command("progress", "Show playback progress for a video.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var progress = await client.Videos.GetPlaybackProgressAsync(id, ct);
            var result = new VideoProgressResult(id, progress);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.VideoProgressResult,
                TableFormatter.RenderPlaybackProgress);
            return 0;
        });
        return command;
    }

    private static Command BuildReplayHeatmap(OptionDefinitions defs)
    {
        var command = new Command("heatmap", "Show YouTube's Most replayed timeline for a video.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var atOption = new Option<string?>("--at") { Description = "Inspect a timestamp (seconds, mm:ss, or hh:mm:ss).", Arity = ArgumentArity.ExactlyOne };
        command.Arguments.Add(videoArg);
        command.Options.Add(atOption);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var atText = parse.GetValue(atOption);
            TimeSpan? at = atText is null ? null : ParseHeatmapTimestamp(atText);
            using var client = CreateClient(options);
            var heatmap = await client.Videos.GetReplayHeatmapAsync(id, ct);
            var result = new VideoReplayHeatmapResult(id, heatmap, at,
                at is { } timestamp ? heatmap?.GetSegmentAt(timestamp) : null);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.VideoReplayHeatmapResult,
                ReplayHeatmapFormatter.Render);
            return 0;
        });
        return command;
    }

    internal static TimeSpan ParseHeatmapTimestamp(string value)
    {
        var parts = value.Split(':');
        const string invalid = "Timestamp must be non-negative seconds, mm:ss, or hh:mm:ss.";
        if (parts.Length > 3 ||
            !decimal.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds))
            throw new FormatException(invalid);

        if (parts.Length > 1)
        {
            if (seconds >= 60 ||
                !long.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
                throw new FormatException(invalid);
            if (parts.Length == 3)
            {
                if (minutes >= 60 ||
                    !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours))
                    throw new FormatException(invalid);
                seconds += hours * 3600m;
            }
            seconds += minutes * 60m;
        }

        if (seconds > (decimal)TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond)
            throw new FormatException("Timestamp is too large.");
        return TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
    }

    private static Command BuildTranscripts(OptionDefinitions defs) => BuildList("transcripts",
        "List available transcript tracks for a video.", defs,
        (client, id, ct) => client.Videos.GetTranscriptTracksAsync(id, ct),
        CliJsonContext.Default.IReadOnlyListTranscriptTrack, CliJsonContext.Default.TranscriptTrack,
        TableFormatter.RenderTranscriptTracks);

    private static Command BuildList<T>(string name, string description, OptionDefinitions defs,
        Func<YoutubeAPI.YouTubeClient, VideoId, CancellationToken, Task<IReadOnlyList<T>>> fetch,
        JsonTypeInfo<IReadOnlyList<T>> listInfo, JsonTypeInfo<T> itemInfo,
        Action<IReadOnlyList<T>, TextWriter> render)
    {
        var command = new Command(name, description);
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var items = await fetch(client, id, ct);
            OutputFormatter.ExecuteList(options, items, listInfo, itemInfo, render);
            return 0;
        });
        return command;
    }

    private static Command BuildTranscript(OptionDefinitions defs)
    {
        var command = new Command("transcript", "Retrieve timed cues for a transcript track.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var trackArg = new Argument<string>("track-id") { Description = "Transcript track ID." };
        command.Arguments.Add(videoArg);
        command.Arguments.Add(trackArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var track = TranscriptTrackId.Parse(parse.GetValue(trackArg)!);
            using var client = CreateClient(options);
            var transcript = await client.Videos.GetTranscriptAsync(id, track, ct);
            OutputFormatter.ExecuteSingle(options, transcript, CliJsonContext.Default.Transcript,
                TableFormatter.RenderTranscript);
            return 0;
        });
        return command;
    }

    private static Command BuildRating(OptionDefinitions defs)
    {
        var command = new Command("rating", "Show the current rating for a video.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var rating = await client.Videos.GetRatingAsync(id, ct);
            var result = new RatingGetResult(id, rating);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.RatingGetResult,
                TableFormatter.RenderRatingGet);
            return 0;
        });
        return command;
    }

    private static Command BuildRate(OptionDefinitions defs)
    {
        var command = new Command("rate", "Set a video rating (like, dislike, or none).");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var ratingArg = new Argument<string>("rating") { Description = "Rating: like, dislike, or none." };
        command.Arguments.Add(videoArg);
        command.Arguments.Add(ratingArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var rating = parse.GetValue(ratingArg)!.ToLowerInvariant() switch
            {
                "like" => VideoRating.Like,
                "dislike" => VideoRating.Dislike,
                "none" => VideoRating.None,
                _ => throw new ArgumentException("Rating must be like, dislike, or none. Valid values: like, dislike, none.")
            };
            using var client = CreateClient(options);
            await client.Videos.RateAsync(id, rating, ct);
            var result = new RatingActionResult(true, id, rating);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.RatingActionResult,
                TableFormatter.RenderRatingAction);
            return 0;
        });
        return command;
    }
}
