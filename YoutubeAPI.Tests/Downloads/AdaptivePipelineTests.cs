using System.Net;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class AdaptivePipelineTests
{
    [Fact]
    public async Task StartsAdaptiveTransfersTogetherAndCancelsCompanionOnFailure()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-adaptive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var companionCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new FailingAdaptiveHandler(companionCancelled));
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var videoStream = new VideoStreamInfo(399, "https://media.test/video", "mp4", "video/mp4", 1000, null,
                "avc1", 1920, 1080, 30, "1080p", "avc1");
            var audioStream = new AudioStreamInfo(251, "https://media.test/audio", "webm", "audio/webm", 128000, null,
                "opus", "opus", 48000, 2, "AUDIO_QUALITY_MEDIUM");
            var manifest = new StreamManifest([], [videoStream], [audioStream], []);
            var video = new Video(id, "adaptive", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
            var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
            var fakeFfmpeg = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            await File.WriteAllBytesAsync(fakeFfmpeg, []);
            var options = new DownloadOptions
            {
                OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"),
                AllowMuxedFallback = false,
                FfmpegPath = fakeFfmpeg
            };
            var job = new DownloadJob(id, (current, token) => pipeline.RunAsync(current, options, token));
            await job.StartAsync(deadline.Token);
            var error = await Assert.ThrowsAsync<HttpRequestException>(async () =>
                await job.Completion.WaitAsync(TimeSpan.FromSeconds(6)));
            Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
            Assert.True(companionCancelled.Task.IsCompletedSuccessfully);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private sealed class FailingAdaptiveHandler(TaskCompletionSource companionCancelled) : HttpMessageHandler
    {
        private int _requests;
        private readonly TaskCompletionSource _bothEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var requestNumber = Interlocked.Increment(ref _requests);
            if (requestNumber == 2) _bothEntered.TrySetResult();
            if (requestNumber == 1)
            {
                await _bothEntered.Task.WaitAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.BadRequest);
            }
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            catch (OperationCanceledException) { companionCancelled.TrySetResult(); throw; }
            throw new InvalidOperationException();
        }
    }
}
