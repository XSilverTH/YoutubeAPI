using System.CommandLine;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli;

public static partial class Program
{
    private static Command BuildVideoCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var videoCmd = new Command("video", "Video metadata and transcript operations.");

        // video info <video>
        var infoCmd = new Command("info", "Retrieve full video metadata.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or YouTube URL." };
        infoCmd.Arguments.Add(videoArg);
        infoCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var videoRaw = parseResult.GetValue(videoArg);
                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video identifier is required.");

                var videoId = VideoId.Parse(videoRaw);
                using var client = CreateClient(options);
                var video = await client.Videos.GetAsync(videoId, linked.Token);

                OutputFormatter.ExecuteSingle(
                    options,
                    video,
                    CliJsonContext.Default.Video,
                    TableFormatter.RenderVideo);

                return 0;
            });
        });
        videoCmd.Subcommands.Add(infoCmd);

        // video transcripts <video>
        var transcriptsCmd = new Command("transcripts", "List available transcript tracks for a video.");
        var transcriptsVideoArg = new Argument<string>("video") { Description = "Video ID or YouTube URL." };
        transcriptsCmd.Arguments.Add(transcriptsVideoArg);
        transcriptsCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var videoRaw = parseResult.GetValue(transcriptsVideoArg);
                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video identifier is required.");

                var videoId = VideoId.Parse(videoRaw);
                using var client = CreateClient(options);
                var tracks = await client.Videos.GetTranscriptTracksAsync(videoId, linked.Token);

                OutputFormatter.ExecuteList(
                    options,
                    tracks,
                    CliJsonContext.Default.IReadOnlyListTranscriptTrack,
                    CliJsonContext.Default.TranscriptTrack,
                    TableFormatter.RenderTranscriptTracks);

                return 0;
            });
        });
        videoCmd.Subcommands.Add(transcriptsCmd);

        // video transcript <video> --track <track-id>
        var transcriptCmd = new Command("transcript", "Retrieve timed cues for a specific transcript track.");
        var transcriptVideoArg = new Argument<string>("video") { Description = "Video ID or YouTube URL." };
        var trackOption = new Option<string>("--track") { Description = "Transcript track ID.", Required = true };
        transcriptCmd.Arguments.Add(transcriptVideoArg);
        transcriptCmd.Options.Add(trackOption);
        transcriptCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var videoRaw = parseResult.GetValue(transcriptVideoArg);
                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video identifier is required.");

                var trackRaw = parseResult.GetValue(trackOption);
                if (string.IsNullOrWhiteSpace(trackRaw))
                    throw new ArgumentException("--track option is required.");

                var videoId = VideoId.Parse(videoRaw);
                var trackId = TranscriptTrackId.Parse(trackRaw);
                using var client = CreateClient(options);
                var transcript = await client.Videos.GetTranscriptAsync(videoId, trackId, linked.Token);

                OutputFormatter.ExecuteSingle(
                    options,
                    transcript,
                    CliJsonContext.Default.Transcript,
                    TableFormatter.RenderTranscript);

                return 0;
            });
        });
        videoCmd.Subcommands.Add(transcriptCmd);

        return videoCmd;
    }

    private static Command BuildRatingCommand(OptionDefinitions defs, CancellationToken rootCt)
    {
        var ratingCmd = new Command("rating", "Video rating querying and modification operations.");

        // rating get <video>
        var getCmd = new Command("get", "Get the current rating given to a video.");
        var getVideoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        getCmd.Arguments.Add(getVideoArg);
        getCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var videoRaw = parseResult.GetValue(getVideoArg);
                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video ID is required.");

                var videoId = VideoId.Parse(videoRaw);
                using var client = CreateClient(options);
                var rating = await client.Videos.GetRatingAsync(videoId, linked.Token);

                var result = new RatingGetResult(videoId, rating);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.RatingGetResult,
                    TableFormatter.RenderRatingGet);

                return 0;
            });
        });
        ratingCmd.Subcommands.Add(getCmd);

        // rating set <video> <rating>
        var setCmd = new Command("set", "Set the rating (none, like, dislike) for a video.");
        var setVideoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var ratingArg = new Argument<string>("rating") { Description = "Rating: none, like, dislike." };
        setCmd.Arguments.Add(setVideoArg);
        setCmd.Arguments.Add(ratingArg);
        setCmd.SetAction(async (parseResult, ct) =>
        {
            var options = defs.Parse(parseResult);
            return await ExecuteActionAsync(options.Format, async () =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, rootCt);
                ValidateOptions(options, false);

                var videoRaw = parseResult.GetValue(setVideoArg);
                var ratingRaw = parseResult.GetValue(ratingArg);

                if (string.IsNullOrWhiteSpace(videoRaw))
                    throw new ArgumentException("Video ID is required.");
                if (string.IsNullOrWhiteSpace(ratingRaw))
                    throw new ArgumentException("Rating is required.");

                var videoId = VideoId.Parse(videoRaw);
                if (!Enum.TryParse<VideoRating>(ratingRaw, true, out var rating))
                    throw new ArgumentException($"Invalid rating '{ratingRaw}'. Valid values: none, like, dislike.");

                using var client = CreateClient(options);
                await client.Videos.RateAsync(videoId, rating, linked.Token);

                var result = new RatingActionResult(true, videoId, rating);
                OutputFormatter.ExecuteSingle(
                    options,
                    result,
                    CliJsonContext.Default.RatingActionResult,
                    TableFormatter.RenderRatingAction);

                return 0;
            });
        });
        ratingCmd.Subcommands.Add(setCmd);

        return ratingCmd;
    }
}
