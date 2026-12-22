using System.Net;
using YoutubeAPI.Downloads;
using YoutubeAPI.Infrastructure;
using System.Text.Json;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class DownloadPipelineTests
{
    [Fact]
    public async Task DownloadsMuxedBytesAndRenamesActiveOrExistingOutput()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 1000, 4, "avc1,mp4a",
                640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
            var manifest = new StreamManifest([stream], [], [], []);
            var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
            var locked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var client = new HttpClient(new FakeHandler(locked, release.Task));
            var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
            var options = new DownloadOptions { OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"), PreferMuxed = true };

            var pending = Run(pipeline, id, options);
            DownloadResult second;
            try
            {
                await locked.Task.WaitAsync(TimeSpan.FromSeconds(5));
                second = await Run(pipeline, id, options).WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally { release.TrySetResult(); }
            var first = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            var third = await Run(pipeline, id, options).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(first.Path));
            Assert.NotEqual(first.Path, second.Path);
            Assert.True(File.Exists(second.Path));
            Assert.NotEqual(second.Path, third.Path);
            Assert.NotEqual(first.Path, third.Path);
            Assert.Empty(first.Sidecars);
            Assert.Empty(Directory.GetFiles(directory, "*.part*"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task WritesCompleteVideoMetadataSidecarWhenRequested()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 4, 4, "avc1,mp4a",
                640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
            var manifest = new StreamManifest([stream], [], [], []);
            var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None)
            {
                ReplayHeatmap = new VideoReplayHeatmap(id,
                    [new VideoReplaySegment(TimeSpan.Zero, TimeSpan.FromSeconds(1), 0.75)],
                    [new VideoReplayHighlight(TimeSpan.FromMilliseconds(250), Label: "Most replayed")])
            };
            using var client = new HttpClient(new FakeHandler(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                Task.CompletedTask));
            var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
            var result = await Run(pipeline, id, new DownloadOptions
            {
                OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"),
                PreferMuxed = true,
                WriteMetadata = true
            });
            var sidecar = result.Path + ".info.json";
            Assert.Contains(sidecar, result.Sidecars);
            using var document = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(sidecar));
            var root = document.RootElement;
            Assert.Equal("safe title", root.GetProperty("title").GetString());
            var heatmap = root.GetProperty("replayHeatmap");
            Assert.Equal(0.75, heatmap.GetProperty("segments")[0].GetProperty("normalizedIntensity").GetDouble());
            Assert.Equal("Most replayed", heatmap.GetProperty("highlights")[0].GetProperty("label").GetString());
            var restored = System.Text.Json.JsonSerializer.Deserialize<VideoReplayHeatmap>(
                heatmap, System.Text.Json.JsonSerializerOptions.Web);
            Assert.Equal(id, restored!.VideoId);
            Assert.Empty(Directory.GetFiles(directory, "*.part*"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task NewPipelineResumesCancelledJobFromPersistedPrefix()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-download-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 1000, 4, "avc1,mp4a",
                640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
            var manifest = new StreamManifest([stream], [], [], []);
            var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
            var options = new DownloadOptions { OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"), PreferMuxed = true };
            var output = Path.Combine(directory, "abcdefghijk.mp4");
            var partial = output + ".0.part";
            var firstChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var client = new HttpClient(new PrefixThenWaitHandler(firstChunk)))
            {
                var firstPipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
                var job = new DownloadJob(id, (current, token) => firstPipeline.RunAsync(current, options, token));
                await job.StartAsync();
                await firstChunk.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await job.PauseAsync().WaitAsync(TimeSpan.FromSeconds(5));
                await job.CancelAsync();
            }

            Assert.Empty(Directory.GetFiles(directory, "*.download.lock"));
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(partial));
            Assert.True(File.Exists(output + ".part.json"));
            using (var client = new HttpClient(new ResumeHandler()))
            {
                var secondPipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
                var result = await Run(secondPipeline, id, options);
                Assert.Equal(output, result.Path);
            }
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(output));
            Assert.False(File.Exists(output + ".part.json"));
            Assert.Empty(Directory.GetFiles(directory, "*.part*"));
            Assert.Empty(Directory.GetFiles(directory, "*.download.lock"));

            var cancelChunk = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cleanupOptions = options with { KeepPartialOnInterruption = false, ConflictPolicy = DownloadConflictPolicy.Overwrite };
            using (var client = new HttpClient(new PrefixThenWaitHandler(cancelChunk)))
            {
                var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest), TimeProvider.System);
                var job = new DownloadJob(id, (current, token) => pipeline.RunAsync(current, cleanupOptions, token));
                await job.StartAsync();
                await cancelChunk.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await job.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await job.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(output));
            Assert.False(File.Exists(partial));
            Assert.False(File.Exists(output + ".part.json"));
            Assert.Empty(Directory.GetFiles(directory, "*.download.lock"));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class PrefixThenWaitHandler(TaskCompletionSource firstChunk) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new PrefixThenWaitStream(firstChunk)) });
    }

    private sealed class PrefixThenWaitStream(TaskCompletionSource firstChunk) : Stream
    {
        private bool _sentPrefix;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 4;
        public override long Position { get => _sentPrefix ? 2 : 0; set => throw new NotSupportedException(); }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_sentPrefix)
            {
                _sentPrefix = true;
                buffer.Span[0] = 1;
                buffer.Span[1] = 2;
                return 2;
            }
            firstChunk.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ResumeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("bytes=2-3", request.Headers.Range?.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([3, 4]) };
            response.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(2, 3, 4);
            return Task.FromResult(response);
        }
    }


    [Fact]
    public async Task OptedInStoryboardDownloadPublishesArchiveWhenLevelsExist()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-storyboards-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 4, 4, "avc1,mp4a",
                640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
            var manifest = new StreamManifest([stream], [], [], []);
            var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
            using var sheetClient = new HttpClient(new StoryboardSheetHandler());
            using var session = new InnerTubeSession(httpClient: sheetClient);
            using var json = JsonDocument.Parse("""{"storyboards":{"playerStoryboardSpecRenderer":{"spec":"https://i.ytimg.com/sb/$L/storyboard3.jpg|10#10#1#1#1#1000#name#sig"}}}""");
            var storyboard = StoryboardParser.Parse(id, json.RootElement, new StoryboardAssets(session));
            using var client = new HttpClient(new FakeMediaHandler());
            var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest),
                TimeProvider.System, storyboardManifestResolver: (_, _) => Task.FromResult(storyboard));
            var options = new DownloadOptions
            {
                OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"),
                PreferMuxed = true,
                WriteStoryboards = true
            };

            var result = await Run(pipeline, id, options);

            var archive = Assert.Single(result.Sidecars);
            Assert.EndsWith(".storyboards.zip", archive, StringComparison.Ordinal);
            Assert.True(File.Exists(archive));
            Assert.True(new FileInfo(archive).Length > 0);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task OptedInStoryboardDownloadSkipsManifestWithoutLevels()
    {
        var directory = Path.Combine(Path.GetTempPath(), "youtubeapi-storyboards-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var id = VideoId.Parse("abcdefghijk");
            var stream = new MuxedStreamInfo(18, "https://media.test/video", "mp4", "video/mp4", 4, 4, "avc1,mp4a",
                640, 360, 30, "360p", "avc1", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_LOW");
            var manifest = new StreamManifest([stream], [], [], []);
            var video = new Video(id, "safe title", new ChannelSummary(ChannelId.Parse("UCabcdefghijabcdefghijab"), "channel", null,
                new Uri("https://youtube.test/channel"), [], false, null), TimeSpan.FromSeconds(1), new Uri("https://youtube.test/watch?v=abcdefghijk"),
                [], null, null, false, new VideoStatistics(null, null, null), "", [], null, LiveBroadcastState.None);
            var storyboardCalls = 0;
            using var client = new HttpClient(new FakeMediaHandler());
            var emptyStoryboards = new StoryboardManifest(id, TimeSpan.FromSeconds(1), [], null, null!);
            var pipeline = new DownloadPipeline(client, (_, _) => Task.FromResult(video), (_, _) => Task.FromResult(manifest),
                TimeProvider.System, storyboardManifestResolver: (_, _) =>
                {
                    storyboardCalls++;
                    return Task.FromResult(emptyStoryboards);
                });
            var options = new DownloadOptions
            {
                OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"),
                PreferMuxed = true,
                WriteStoryboards = true
            };

            var result = await Run(pipeline, id, options);

            Assert.Equal(1, storyboardCalls);
            Assert.Empty(result.Sidecars);
            Assert.Empty(Directory.GetFiles(directory, "*.storyboards.zip"));
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void OutputTemplateDoesNotAllowTitleTraversal()
    {
        var root = Path.Combine(Path.GetTempPath(), "youtubeapi-download-" + Guid.NewGuid().ToString("N"));
        var result = DownloadFiles.GetOutputPath(root, "%(title)s.%(ext)s", "../../outside", VideoId.Parse("abcdefghijk"), "mp4");
        Assert.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, result, StringComparison.Ordinal);
    }

    private static async Task<DownloadResult> Run(DownloadPipeline pipeline, VideoId id, DownloadOptions options)
    {
        var job = new DownloadJob(id, (current, token) => pipeline.RunAsync(current, options, token));
        await job.StartAsync();
        return await job.Completion;
    }

    private sealed class StoryboardSheetHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 8, 7]) });
    }

    private sealed class FakeMediaHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) });
    }

    private sealed class FakeHandler(TaskCompletionSource locked, Task release) : HttpMessageHandler
    {
        private int _requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _requests) == 1)
            {
                locked.TrySetResult();
                await release.WaitAsync(cancellationToken);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) };
        }
    }
}
