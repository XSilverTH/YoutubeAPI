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

public sealed class DownloadArtifactTests
{
    [Fact]
    public async Task DownloadsMediaManualCaptionAndLargestThumbnailWithoutFfmpeg()
    {
        var directory = NewDirectory();
        try
        {
            var fixture = CreateFixture(directory, new ArtifactHandler());
            var result = await Run(fixture.Pipeline, fixture.Id, fixture.Options with
            {
                SubtitleLanguages = ["en"],
                WriteThumbnail = true
            });

            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(result.Path));
            var caption = Assert.Single(result.Sidecars, path => path.EndsWith(".en.vtt", StringComparison.Ordinal));
            var thumbnail = Assert.Single(result.Sidecars, path => path.EndsWith(".thumbnail.png", StringComparison.Ordinal));
            AssertSafeSidecar(directory, caption);
            AssertSafeSidecar(directory, thumbnail);
            Assert.Equal("manual captions", await File.ReadAllTextAsync(caption));
            Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(thumbnail));
            Assert.DoesNotContain("automatic captions", await File.ReadAllTextAsync(caption));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledSidecarLeavesNoArtifactsAndPreservesExistingOutput(bool cancel)
    {
        var directory = NewDirectory();
        try
        {
            var handler = new ArtifactHandler(failCaption: !cancel);
            var fixture = CreateFixture(directory, handler);
            var output = Path.Combine(directory, "abcdefghijk.mp4");
            var existing = new byte[] { 42, 43 };
            await File.WriteAllBytesAsync(output, existing);
            using var cancellation = new CancellationTokenSource();
            if (cancel) handler.Cancel = () => cancellation.Cancel();

            var job = new DownloadJob(fixture.Id, (current, token) => fixture.Pipeline.RunAsync(current, fixture.Options with
            {
                SubtitleLanguages = ["en"],
                WriteThumbnail = true,
                ConflictPolicy = DownloadConflictPolicy.Overwrite
            }, token));
            await job.StartAsync(cancellation.Token);
            if (cancel)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await job.Completion);
            else
                await Assert.ThrowsAsync<HttpRequestException>(async () => await job.Completion);

            Assert.Equal(existing, await File.ReadAllBytesAsync(output));
            Assert.Empty(Directory.GetFiles(directory, "*.vtt", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(directory, "*.png", SearchOption.AllDirectories));
            Assert.True(File.Exists(output + ".part.json"));
        }
        finally { Directory.Delete(directory, true); }
    }

    private static (VideoId Id, DownloadPipeline Pipeline, DownloadOptions Options) CreateFixture(string directory, HttpMessageHandler handler)
    {
        var id = VideoId.Parse("abcdefghijk");
        var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 4, 4, "avc1,mp4a",
            640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
        var manifest = new StreamManifest([stream], [], [],
        [
            new ClosedCaptionTrack("https://captions.test/manual", "en", "English", false),
            new ClosedCaptionTrack("https://captions.test/auto", "en", "English automatic", true)
        ]);
        var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
            new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
            [new Thumbnail(new Uri("https://images.test/small.jpg"), 120, 90), new Thumbnail(new Uri("https://images.test/large"), 1280, 720)], null, null, false,
            new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
        var client = new HttpClient(handler);
        var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
        return (id, pipeline, new DownloadOptions { OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"), PreferMuxed = true });
    }

    private static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-artifact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void AssertSafeSidecar(string directory, string path) =>
        Assert.StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, Path.GetFullPath(path), StringComparison.Ordinal);

    private static async Task<DownloadResult> Run(DownloadPipeline pipeline, VideoId id, DownloadOptions options)
    {
        var job = new DownloadJob(id, (current, token) => pipeline.RunAsync(current, options, token));
        await job.StartAsync();
        return await job.Completion;
    }

    private sealed class ArtifactHandler(bool failCaption = false) : HttpMessageHandler
    {
        public Action? Cancel { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "media.test") return Task.FromResult(Response([1, 2, 3, 4]));
            if (uri.Host == "captions.test")
            {
                if (uri.AbsolutePath == "/auto") return Task.FromResult(Response("automatic captions"u8.ToArray()));
                if (failCaption) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                Cancel?.Invoke();
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(Response("manual captions"u8.ToArray()));
            }
            if (uri.Host == "images.test")
            {
                Assert.Equal("/large", uri.AbsolutePath);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([9, 8, 7]) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png") } }
                });
            }
            throw new InvalidOperationException($"Unexpected request: {uri}");
        }

        private static HttpResponseMessage Response(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    }
}
