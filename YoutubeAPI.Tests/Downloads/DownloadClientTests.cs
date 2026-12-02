using System.Net;
using System.Runtime.CompilerServices;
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
