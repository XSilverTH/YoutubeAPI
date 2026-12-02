using System.Net;
using System.Net.Http.Headers;
using YoutubeAPI.Downloads;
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
                Assert.Equal("bytes=2-", request.Headers.Range?.ToString());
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
                Assert.Equal("bytes=2-", request.Headers.Range?.ToString());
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
    private static StreamManifest Manifest(string agent = "test-agent") => new([], [Stream()], [], [], userAgent: agent);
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
