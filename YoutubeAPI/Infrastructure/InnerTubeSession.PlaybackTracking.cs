using System.Net;
using YoutubeAPI.Exceptions;

namespace YoutubeAPI.Infrastructure;

internal sealed partial class InnerTubeSession
{
    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    internal async Task SendPlaybackPingAsync(Uri uri, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", DefaultUserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "*/*");
        request.Headers.TryAddWithoutValidation("Accept-Language", _acceptLanguageHeader);
        request.Headers.TryAddWithoutValidation("Origin", BaseYouTubeUrl);
        request.Headers.TryAddWithoutValidation("Referer", $"{BaseYouTubeUrl}/");

        var visitorData = Options.InnerTube?.VisitorData;
        if (string.IsNullOrEmpty(visitorData))
            visitorData = (await GetBootstrapInfoAsync(cancellationToken).ConfigureAwait(false)).VisitorData;
        if (!string.IsNullOrEmpty(visitorData))
            request.Headers.TryAddWithoutValidation("X-Goog-Visitor-Id", visitorData);

        var cookieHeader = BuildCookieHeaderCore(uri, Options.TimeProvider.GetUtcNow()).Header;
        if (!string.IsNullOrEmpty(cookieHeader))
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);

        using var response = await HttpClient.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new YouTubeRequestException(
                $"Playback tracking request failed with status {(int)response.StatusCode} ({response.StatusCode}).",
                "playback-tracking", response.StatusCode);
    }
}
