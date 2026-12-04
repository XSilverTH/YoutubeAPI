using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class DownloadClientTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);
    private static readonly VideoId First = VideoId.Parse("dQw4w9WgXcQ");
    private static readonly VideoId Second = VideoId.Parse("M7lc1UVf-VE");

    [Fact]
    public async Task DownloadFactoriesAreLazyAndAcceptStringAndTypedIds()
    {
        var handler = new CountingHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);
        var yielded = 0;
        async IAsyncEnumerable<VideoId> Source([EnumeratorCancellation] CancellationToken token = default)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref yielded);
            yield return First;
        }

        var typed = client.Downloads.CreateJob(First);
        var textual = client.Downloads.CreateJob(First.ToString());
        var batch = client.Downloads.CreateBatch(Source());
        var sources = client.Downloads.CreateBatch(new[] { new DownloadSource(First) });
        var strings = client.Downloads.CreateBatch(new[] { First.ToString() });

        Assert.Equal(0, handler.Requests);
        Assert.Equal(0, yielded);
        Assert.Equal(First, typed.VideoId);
        Assert.Equal(First, textual.VideoId);
        Assert.Empty(batch.Items);
        Assert.Empty(sources.Items);
        Assert.Empty(strings.Items);

        await typed.CancelAsync().WaitAsync(Bound);
        await textual.CancelAsync().WaitAsync(Bound);
        await batch.CancelAsync().WaitAsync(Bound);
        await sources.CancelAsync().WaitAsync(Bound);
        await strings.CancelAsync().WaitAsync(Bound);
        Assert.Equal(0, handler.Requests);
        Assert.Equal(0, yielded);
    }

    [Fact]
    public async Task DownloadCompletesWithFreshStockUrlAfterExperimentalMediaRefusal()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"youtube-download-{Guid.NewGuid():N}");
        try
        {
            var handler = new ExperimentalDownloadHandler();
            using var http = new HttpClient(handler);
            using var client = new YouTubeClient(http, new YouTubeClientOptions
            {
                Authentication = YouTubeCookieAuthentication.FromNetscape(
                    ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid-secret\n")
            });
            var result = await client.Downloads.DownloadAsync(First, new DownloadOptions
            {
                OutputTemplate = Path.Combine(directory, "%(id)s.%(ext)s"),
                PreferMuxed = true,
                MaxRetries = 1
            }).WaitAsync(Bound);

            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(result.Path));
            Assert.Equal(["TV:eAFgAQ", "/fast", "TV:stock", "/stock"], handler.DownloadRequests);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class ExperimentalDownloadHandler : HttpMessageHandler
    {
        public List<string> DownloadRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            switch (path)
            {
                case "/":
                    return Json("""{"INNERTUBE_API_KEY":"test-key","INNERTUBE_CONTEXT_CLIENT_VERSION":"2.20260828.01.00","jsUrl":"/s/player/test123/base.js"}""");
                case "/s/player/test123/base.js":
                    return Json("var signatureTimestamp=20111;");
                case "/youtubei/v1/next":
                    return Json("{}");
                case "/fast":
                    DownloadRequests.Add(path);
                    return new HttpResponseMessage(HttpStatusCode.Forbidden);
                case "/stock":
                    DownloadRequests.Add(path);
                    Assert.Equal("bytes=0-3", request.Headers.Range?.ToString());
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3, 4]) };
                case "/youtubei/v1/player":
                    using (var content = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)))
                    {
                        var root = content.RootElement;
                        var profile = root.GetProperty("context").GetProperty("client").GetProperty("clientName").GetString();
                        if (profile == "WEB")
                            return Json("""{"playabilityStatus":{"status":"OK"},"videoDetails":{"title":"Example video"}}""");

                        Assert.Equal("TVHTML5", profile);
                        var playerParams = root.TryGetProperty("params", out var value) ? value.GetString() : null;
                        DownloadRequests.Add($"TV:{playerParams ?? "stock"}");
                        var variant = playerParams is null ? "stock" : "fast";
                        return Json($$"""
                            {
                              "streamingData":{"formats":[
                                {"itag":18,"url":"https://rr3.googlevideo.com/{{variant}}","mimeType":"video/mp4","contentLength":"4"}
                              ]}
                            }
                            """);
                    }
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    [Fact]
    public async Task CancellingPendingBatchDoesNotEnumerateOrContactNetwork()
    {
        var handler = new CountingHandler();
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);
        var enumerations = 0;
        async IAsyncEnumerable<VideoId> Source([EnumeratorCancellation] CancellationToken token = default)
        {
            Interlocked.Increment(ref enumerations);
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            yield return First;
        }

        var batch = client.Downloads.CreateBatch(Source());
        await batch.CancelAsync().WaitAsync(Bound);
        var result = await batch.Completion.WaitAsync(Bound);

        Assert.Equal(0, enumerations);
        Assert.Equal(0, handler.Requests);
        Assert.Empty(result.Items);
        Assert.Equal(DownloadState.Cancelled, batch.Progress.State);
    }

    [Fact]
    public async Task BatchSourceFailureIsAccountedAfterCompletedOccurrencesInOrder()
    {
        var ids = new[] { First, First, Second };
        async IAsyncEnumerable<VideoId> Source([EnumeratorCancellation] CancellationToken token = default)
        {
            foreach (var id in ids)
            {
                token.ThrowIfCancellationRequested();
                yield return id;
                await Task.Yield();
            }
            throw new InvalidOperationException("source failed");
        }

        var invocation = 0;
        var batch = new DownloadBatch(Source(), id => new DownloadJob(id, (_, _) =>
        {
            Interlocked.Increment(ref invocation);
            return Task.FromResult(new DownloadResult(id, id.ToString(), false, Array.Empty<string>()));
        }), new DownloadBatchOptions { Concurrency = 1, FailFast = false });

        await batch.StartAsync().WaitAsync(Bound);
        var result = await batch.Completion.WaitAsync(Bound);

        Assert.Equal(3, invocation);
        Assert.Equal(ids, result.Items.Select(item => item.VideoId));
        Assert.All(result.Items, item => Assert.Equal(DownloadState.Completed, item.State));
        Assert.All(result.Items, item => Assert.NotNull(item.Result));
        Assert.Equal("source failed", result.SourceError?.Message);
        Assert.Equal(3, result.Completed);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Cancelled);
        Assert.Null(batch.Progress.Total);
        Assert.Equal(3, batch.Progress.Completed);
        Assert.Equal(1, batch.Progress.Failed);
        Assert.Equal(0, batch.Progress.Active);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        private int _requests;
        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
