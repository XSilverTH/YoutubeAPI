using System.Net;
using System.Net.Http.Headers;
using YoutubeAPI.Downloads;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Streams;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class MediaTransferTests
{
    [Fact]
    public async Task ResumesWithMatchingRangeAndUserAgent()
    {
        var path = TemporaryPath();
        try
        {
            await File.WriteAllBytesAsync(path, [1, 2]);
            var handler = new DelegateHandler(request =>
            {
                Assert.Equal("test-agent", request.Headers.UserAgent.ToString());
                Assert.Equal("bytes=2-3", request.Headers.Range?.ToString());
                Assert.Contains(request.Headers.AcceptEncoding, value => value.Value.Equals("identity", StringComparison.OrdinalIgnoreCase));
                var response = Response(HttpStatusCode.PartialContent, [3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 3, 4);
                return response;
            });
            await Transfer(handler).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 1, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Gone)]
    public async Task RefreshesExpiredUrlAndRetriesSameItag(HttpStatusCode status)
    {
        var path = TemporaryPath();
        try
        {
            var calls = 0;
            var handler = new DelegateHandler(_ => ++calls == 1
                ? Response(status, [])
                : Response(HttpStatusCode.OK, [1, 2, 3, 4]));
            await Transfer(handler).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest("new-agent")), (_, _) => { }, 1, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
            Assert.Equal(2, calls);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task ProactivelyRefreshesExpiredManifestBeforeRequest()
    {
        var path = TemporaryPath();
        try
        {
            var calls = 0;
            var handler = new DelegateHandler(_ =>
            {
                calls++;
                return Response(HttpStatusCode.OK, [1, 2, 3, 4]);
            });
            var expired = new StreamManifest([], [Stream()], [], [], expiresAt: DateTimeOffset.UnixEpoch);
            await new MediaTransfer(new HttpClient(handler), new FixedTimeProvider(DateTimeOffset.UtcNow))
                .DownloadAsync(path, Stream(), expired, _ => Task.FromResult(Manifest()), (_, _) => { }, 1, CancellationToken.None);
            Assert.Equal(1, calls);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task IgnoresRangeByReplacingPartialFileAndRejectsMismatchedRange()
    {
        var path = TemporaryPath();
        try
        {
            await File.WriteAllBytesAsync(path, [9, 9]);
            var ignoredRange = new DelegateHandler(_ => Response(HttpStatusCode.OK, [1, 2, 3, 4]));
            await Transfer(ignoredRange).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));

            await File.WriteAllBytesAsync(path, [1, 2]);
            var badRange = new DelegateHandler(_ =>
            {
                var response = Response(HttpStatusCode.PartialContent, [3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(1, 2, 4);
                return response;
            });
            await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(badRange).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None));
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task DownloadsThreeBoundedWindows()
    {
        var path = TemporaryPath();
        try
        {
            var ranges = new List<string?>();
            var handler = new DelegateHandler(request =>
            {
                ranges.Add(request.Headers.Range?.ToString());
                var start = ranges.Count == 1 ? 0 : (ranges.Count - 1) * 2;
                var response = Response(HttpStatusCode.PartialContent, Enumerable.Range(start + 1, 2).Select(i => (byte)i).ToArray());
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, start + 1, 6);
                return response;
            });
            await new MediaTransfer(new HttpClient(handler), TimeProvider.System, rangeWindowBytes: 2)
                .DownloadAsync(path, SizedStream(6), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, await File.ReadAllBytesAsync(path));
            Assert.Collection(ranges, range => Assert.Equal("bytes=0-1", range),
                range => Assert.Equal("bytes=2-3", range), range => Assert.Equal("bytes=4-5", range));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.Gone, true)]
    public async Task EarlyExperimentalRefusalUsesStockThenReturnsToNormalRefreshes(HttpStatusCode refusal, bool resume)
    {
        var path = TemporaryPath();
        try
        {
            if (resume)
                await File.WriteAllBytesAsync(path, [1, 2]);
            var requests = new List<string>();
            var handler = new DelegateHandler(request =>
            {
                var agent = request.Headers.UserAgent.ToString();
                requests.Add(agent);
                Assert.Equal(resume ? "bytes=2-3" : "bytes=0-3", request.Headers.Range?.ToString());
                if (agent != "refreshed-agent")
                    return Response(refusal, []);
                if (!resume)
                    return Response(HttpStatusCode.OK, [1, 2, 3, 4]);
                var response = Response(HttpStatusCode.PartialContent, [3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 3, 4);
                return response;
            });
            await Transfer(handler).DownloadAsync(path, Stream(), Manifest(experimental: true),
                _ => Task.FromResult(Manifest("refreshed-agent")), (_, _) => { }, 2, CancellationToken.None,
                _ => Task.FromResult(Manifest("stock-agent")));

            Assert.Equal(["test-agent", "stock-agent", "refreshed-agent"], requests);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarlyExperimentalRefusalKeepsExistingRefreshWhenStockLacksRepresentation(bool unavailable)
    {
        var path = TemporaryPath();
        try
        {
            var requests = new List<string>();
            var handler = new DelegateHandler(request =>
            {
                var agent = request.Headers.UserAgent.ToString();
                requests.Add(agent);
                return agent == "test-agent" ? Response(HttpStatusCode.Forbidden, []) : Response(HttpStatusCode.OK, [1, 2, 3, 4]);
            });
            var stock = new StreamManifest([], [SizedStream(5)], [], [], userAgent: "wrong-length");
            var stockCalls = 0;
            await Transfer(handler).DownloadAsync(path, Stream(), Manifest(experimental: true),
                _ => Task.FromResult(Manifest("refreshed-agent")), (_, _) => { }, 1, CancellationToken.None,
                _ =>
                {
                    stockCalls++;
                    return unavailable
                        ? Task.FromException<StreamManifest>(new ResourceUnavailableException("No stock streams."))
                        : Task.FromResult(stock);
                });

            Assert.Equal(1, stockCalls);
            Assert.Equal(["test-agent", "refreshed-agent"], requests);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task ExperimentalRefusalAfterDownloadingFirstWindowUsesNormalRefresh()
    {
        var path = TemporaryPath();
        try
        {
            var requests = new List<string?>();
            var handler = new DelegateHandler(request =>
            {
                var range = request.Headers.Range?.ToString();
                requests.Add(range);
                if (requests.Count == 2)
                    return Response(HttpStatusCode.Forbidden, []);
                var first = requests.Count == 1;
                var response = Response(HttpStatusCode.PartialContent, first ? [1, 2] : [3, 4]);
                response.Content.Headers.ContentRange = first ? new ContentRangeHeaderValue(0, 1, 4) : new ContentRangeHeaderValue(2, 3, 4);
                Assert.Equal(first ? "test-agent" : "normal-agent", request.Headers.UserAgent.ToString());
                return response;
            });

            using var http = new HttpClient(handler);
            await new MediaTransfer(http, TimeProvider.System, rangeWindowBytes: 2)
                .DownloadAsync(path, Stream(), Manifest(experimental: true), _ => Task.FromResult(Manifest("normal-agent")),
                    (_, _) => { }, 1, CancellationToken.None, _ => throw new InvalidOperationException("Unexpected stock refresh."));

            Assert.Equal(["bytes=0-1", "bytes=2-3", "bytes=2-3"], requests);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ExperimentalRefusalCannotExceedRefreshBudget(int maxRetries)
    {
        var path = TemporaryPath();
        try
        {
            var requests = new List<string>();
            var handler = new DelegateHandler(request =>
            {
                requests.Add(request.Headers.UserAgent.ToString());
                return Response(HttpStatusCode.Forbidden, []);
            });
            var error = await Assert.ThrowsAnyAsync<HttpRequestException>(() => Transfer(handler).DownloadAsync(path, Stream(),
                Manifest(experimental: true), _ => throw new InvalidOperationException("Unexpected normal refresh."),
                (_, _) => { }, maxRetries, CancellationToken.None, _ => Task.FromResult(Manifest("stock-agent"))));

            Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
            if (maxRetries == 0)
                Assert.Equal("test-agent", Assert.Single(requests));
            else
                Assert.Equal(["test-agent", "stock-agent"], requests);
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task RefreshesExpiredWindowAtSameOffsetAndKeepsUserAgent()
    {
        var path = TemporaryPath();
        try
        {
            await File.WriteAllBytesAsync(path, [1, 2]);
            var requests = new List<(string? Range, string Agent)>();
            var calls = 0;
            var handler = new DelegateHandler(request =>
            {
                requests.Add((request.Headers.Range?.ToString(), request.Headers.UserAgent.ToString()));
                if (++calls == 1) return Response(HttpStatusCode.Forbidden, []);
                var response = Response(HttpStatusCode.PartialContent, [3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 3, 4);
                return response;
            });
            var resolveCalls = 0;
            await new MediaTransfer(new HttpClient(handler), TimeProvider.System, rangeWindowBytes: 2)
                .DownloadAsync(path, Stream(), Manifest(), _ => { resolveCalls++; return Task.FromResult(Manifest("refreshed-agent")); }, (_, _) => { }, 1, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
            Assert.Equal(1, resolveCalls);
            Assert.Collection(requests, request => Assert.Equal(("bytes=2-3", "test-agent"), request),
                request => Assert.Equal(("bytes=2-3", "refreshed-agent"), request));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task RejectsPartialResponseThatExtendsRequestedWindow()
    {
        var path = TemporaryPath();
        try
        {
            var handler = new DelegateHandler(_ =>
            {
                var response = Response(HttpStatusCode.PartialContent, [1, 2, 3]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 2, 4);
                return response;
            });
            await Assert.ThrowsAsync<InvalidDataException>(() => new MediaTransfer(new HttpClient(handler), TimeProvider.System, rangeWindowBytes: 2)
                .DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None));
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task IgnoredRangeReplacesPrefixWithoutRequestingAnotherWindow()
    {
        var path = TemporaryPath();
        try
        {
            await File.WriteAllBytesAsync(path, [9, 9]);
            var calls = 0;
            var handler = new DelegateHandler(_ => { calls++; return Response(HttpStatusCode.OK, [1, 2, 3, 4]); });
            await new MediaTransfer(new HttpClient(handler), TimeProvider.System, rangeWindowBytes: 2)
                .DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
            Assert.Equal(1, calls);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task SmallAudioStartsWithBoundedRange()
    {
        var path = TemporaryPath();
        try
        {
            string? range = null;
            var handler = new DelegateHandler(request =>
            {
                range = request.Headers.Range?.ToString();
                var response = Response(HttpStatusCode.PartialContent, [1, 2, 3]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 2, 3);
                return response;
            });
            var audio = new AudioStreamInfo(251, "https://example.test/audio", "webm", "audio/webm", 1,
                3, "opus", "opus", 48000, 2, null);
            await Transfer(handler).DownloadAsync(path, audio, Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal("bytes=0-2", range);
            Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    [Fact]
    public async Task UnknownLengthStartsBoundedAndLearnsTotalFromPartialResponse()
    {
        var path = TemporaryPath();
        try
        {
            string? range = null;
            var handler = new DelegateHandler(request =>
            {
                range = request.Headers.Range?.ToString();
                var response = Response(HttpStatusCode.PartialContent, [1, 2, 3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 3, 4);
                return response;
            });
            var unknown = new VideoStreamInfo(137, "https://example.test/media", "mp4", "video/mp4", 1, null, "avc1", 1, 1, 30, "1p", "avc1");
            await Transfer(handler).DownloadAsync(path, unknown, Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal("bytes=0-8388607", range);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }
    

    private static VideoStreamInfo SizedStream(long length) => new(137, "https://example.test/media", "mp4", "video/mp4", 1, length, "avc1", 1, 1, 30, "1p", "avc1");

    [Fact]
    public async Task CancellationPreservesPrefixForNextResume()
    {
        var path = TemporaryPath();
        try
        {
            using var cancellation = new CancellationTokenSource();
            var first = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new CancelAfterPrefixStream(cancellation))
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Transfer(first).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, cancellation.Token));
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(path));

            var resumed = new DelegateHandler(request =>
            {
                Assert.Equal("bytes=2-3", request.Headers.Range?.ToString());
                var response = Response(HttpStatusCode.PartialContent, [3, 4]);
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(2, 3, 4);
                return response;
            });
            await Transfer(resumed).DownloadAsync(path, Stream(), Manifest(), _ => Task.FromResult(Manifest()), (_, _) => { }, 0, CancellationToken.None);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(path));
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
    }

    private static MediaTransfer Transfer(HttpMessageHandler handler) => new(new HttpClient(handler), TimeProvider.System);
    private static string TemporaryPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"youtube-download-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "media.part");
    }
    private static VideoStreamInfo Stream() => new(137, "https://example.test/media", "mp4", "video/mp4", 1, 4, "avc1", 1, 1, 30, "1p", "avc1");
    private static StreamManifest Manifest(string agent = "test-agent", bool experimental = false) =>
        new([], [Stream()], [], [], userAgent: agent) { UsedExperimentalFastStartup = experimental };
    private static HttpResponseMessage Response(HttpStatusCode status, byte[] data) => new(status) { Content = new ByteArrayContent(data) };
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }


    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }

    private sealed class CancelAfterPrefixStream(CancellationTokenSource cancellation) : MemoryStream(new byte[] { 1, 2, 3, 4 })
    {
        private int _read;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (_read++ == 0)
            {
                buffer.Span[0] = 1;
                buffer.Span[1] = 2;
                return ValueTask.FromResult(2);
            }
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult(0);
        }
    }
}
