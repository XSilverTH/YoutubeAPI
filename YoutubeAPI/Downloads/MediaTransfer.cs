using System.Net;
using System.Net.Http.Headers;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Streams;

namespace YoutubeAPI.Downloads;

internal sealed class MediaTransfer(HttpClient http, TimeProvider clock, int rangeWindowBytes = 8 * 1024 * 1024)
{
    public async Task DownloadAsync(
        string partPath,
        IStreamInfo stream,
        StreamManifest manifest,
        Func<CancellationToken, Task<StreamManifest>> resolve,
        Action<long, long?> progress,
        int maxRetries,
        CancellationToken token,
        Func<CancellationToken, Task<StreamManifest>>? resolveStock = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rangeWindowBytes);
        maxRetries = Math.Max(0, maxRetries);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(partPath))!);

        var retries = 0;
        var refreshes = 0;
        long? firstRequestOffset = null;
        var expectedTotal = stream.ContentLength;
        byte[]? buffer = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (manifest.AvailableAt is DateTimeOffset availableAt && availableAt > clock.GetUtcNow())
                await Task.Delay(availableAt - clock.GetUtcNow(), clock, token).ConfigureAwait(false);

            var offset = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
            progress(offset, expectedTotal);
            if (expectedTotal is long total && offset == total)
                return;
            if (offset > expectedTotal)
            {
                File.Delete(partPath);
                offset = 0;
            }

            if (manifest.ExpiresAt is DateTimeOffset expiry && expiry <= clock.GetUtcNow())
            {
                if (refreshes++ >= maxRetries)
                    throw new HttpRequestException("The stream URL expired and could not be refreshed.");
                manifest = await resolve(token).ConfigureAwait(false);
                stream = FindStream(manifest, stream);
                continue;
            }

            try
            {
                firstRequestOffset ??= offset;
                var remaining = (expectedTotal ?? long.MaxValue) - offset;
                var requestedEnd = offset + Math.Min(remaining, rangeWindowBytes) - 1;
                var chunk = await SendRequestAsync(partPath, stream, manifest, expectedTotal, offset, requestedEnd,
                    buffer ??= new byte[81920], progress, token).ConfigureAwait(false);
                expectedTotal ??= chunk.Total;
                if (chunk.Complete)
                    return;
            }
            catch (RefreshRequiredException) when (refreshes++ < maxRetries)
            {
                // Keep the existing representation and partial file; an early refusal gets one stock attempt.
                if (manifest.UsedExperimentalFastStartup && offset == firstRequestOffset && resolveStock is not null)
                {
                    var stockManifest = await TryResolveStockAsync(resolveStock, token).ConfigureAwait(false);
                    resolveStock = null;
                    if (stockManifest is { IsLive: false } && FindMatchingStream(stockManifest, stream) is { } stockStream)
                    {
                        manifest = stockManifest;
                        stream = stockStream;
                        continue;
                    }
                }

                manifest = await resolve(token).ConfigureAwait(false);
                stream = FindStream(manifest, stream);
                continue;
            }
            catch (TaskCanceledException) when (!token.IsCancellationRequested && retries++ < maxRetries)
            {
                continue;
            }
            catch (IOException) when (retries++ < maxRetries)
            {
                continue;
            }
            catch (HttpRequestException ex) when ((ex.StatusCode is null || IsTransient(ex.StatusCode.Value)) && retries++ < maxRetries)
            {
                continue;
            }
        }
    }

    private async Task<(bool Complete, long? Total)> SendRequestAsync(
        string partPath,
        IStreamInfo stream,
        StreamManifest manifest,
        long? expectedTotal,
        long offset,
        long requestedEnd,
        byte[] buffer,
        Action<long, long?> progress,
        CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, stream.Url)
        {
            Version = http.DefaultRequestVersion,
            VersionPolicy = http.DefaultVersionPolicy
        };
        if (!string.IsNullOrEmpty(manifest.UserAgent))
            request.Headers.UserAgent.ParseAdd(manifest.UserAgent);
        // Keep small tracks on the same bounded CDN path as large ones.
        request.Headers.Range = new RangeHeaderValue(offset, requestedEnd);
        request.Headers.AcceptEncoding.ParseAdd("identity");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone)
            throw new RefreshRequiredException(response.StatusCode);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.Unit == "bytes" && range.From is null && range.To is null && range.Length is long total &&
                expectedTotal == total && offset == total)
            {
                progress(offset, total);
                return (true, total);
            }
            throw new InvalidDataException("The server rejected a range that does not match the partial file.");
        }
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentEncoding.Any(encoding => !string.Equals(encoding, "identity", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The server returned an encoded representation despite requesting identity encoding.");

        var rangeHeader = response.Content.Headers.ContentRange;
        var partial = response.StatusCode == HttpStatusCode.PartialContent;
        var segmentStart = partial ? offset : 0;
        long? segmentEnd = null;
        long? totalLength;
        if (partial)
        {
            if (rangeHeader is null || rangeHeader.Unit != "bytes" || rangeHeader.From != offset || rangeHeader.To is null ||
                rangeHeader.Length is null || rangeHeader.To >= rangeHeader.Length || rangeHeader.To > requestedEnd)
                throw new InvalidDataException("The server returned an invalid Content-Range for the partial file.");
            if (expectedTotal is long known && rangeHeader.Length != known)
                throw new InvalidDataException("The representation length changed while resuming the download.");
            segmentEnd = rangeHeader.To.Value;
            var segmentSize = rangeHeader.To.Value - offset + 1;
            if (response.Content.Headers.ContentLength is long declared && declared != segmentSize)
                throw new InvalidDataException("The response length does not match Content-Range.");
            totalLength = rangeHeader.Length;
        }
        else
        {
            if (response.Content.Headers.ContentLength is long responseLength && expectedTotal is long expected && responseLength != expected)
                throw new InvalidDataException("The response length does not match the known representation length.");
            totalLength = response.Content.Headers.ContentLength ?? expectedTotal;
        }

        var mode = segmentStart > 0 ? FileMode.Append : FileMode.Create;
        await using var output = new FileStream(partPath, mode, FileAccess.Write, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var written = segmentStart;
        var limit = segmentEnd is long end ? end + 1 : totalLength;
        while (true)
        {
            var count = await input.ReadAsync(buffer, token).ConfigureAwait(false);
            if (count == 0)
                break;
            if (limit is long maxBytes && (written > maxBytes || count > maxBytes - written))
            {
                var allowed = (int)Math.Max(0, maxBytes - written);
                if (allowed > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, allowed), token).ConfigureAwait(false);
                    written += allowed;
                    progress(written, totalLength);
                }
                await output.FlushAsync(token).ConfigureAwait(false);
                output.SetLength(segmentStart);
                throw new InvalidDataException("The server returned bytes beyond the validated response range.");
            }
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            written += count;
            progress(written, totalLength);
        }
        await output.FlushAsync(token).ConfigureAwait(false);

        if (segmentEnd is long validEnd)
        {
            var expectedSegment = validEnd - segmentStart + 1;
            if (written - segmentStart != expectedSegment)
                throw new EndOfStreamException($"The downloaded segment is truncated ({written - segmentStart} of {expectedSegment} bytes).");
            return (written == totalLength, totalLength);
        }
        if (totalLength is long expectedLength && written != expectedLength)
            throw new EndOfStreamException($"The downloaded representation is truncated ({written} of {expectedLength} bytes).");
        return (true, totalLength);
    }

    private static async Task<StreamManifest?> TryResolveStockAsync(
        Func<CancellationToken, Task<StreamManifest>> resolve, CancellationToken token)
    {
        try
        {
            return await resolve(token).ConfigureAwait(false);
        }
        catch (YouTubeException ex) when (ex is ResourceNotFoundException or ResourceUnavailableException)
        {
            return null;
        }
    }

    private static IStreamInfo FindStream(StreamManifest manifest, IStreamInfo original)
    {
        return FindMatchingStream(manifest, original)
            ?? throw new InvalidDataException($"The refreshed manifest no longer contains the same representation as itag {original.Itag}.");
    }

    private static IStreamInfo? FindMatchingStream(StreamManifest manifest, IStreamInfo original)
    {
        var candidates = manifest.MuxedStreams.Cast<IStreamInfo>()
            .Concat(manifest.VideoOnlyStreams).Concat(manifest.AudioOnlyStreams)
            .Where(candidate => candidate.Itag == original.Itag && candidate.GetType() == original.GetType());
        if (original is IAudioStreamInfo audio)
            candidates = candidates.Where(candidate => candidate is IAudioStreamInfo match &&
                string.Equals(match.AudioLanguage, audio.AudioLanguage, StringComparison.OrdinalIgnoreCase));
        if (original.ContentLength is long length)
            candidates = candidates.Where(candidate => candidate.ContentLength == length);
        return candidates.SingleOrDefault();
    }

    private static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

    private sealed class RefreshRequiredException(HttpStatusCode statusCode) :
        HttpRequestException($"The media server rejected the stream URL (HTTP {(int)statusCode}).", null, statusCode);
}
