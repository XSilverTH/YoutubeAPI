using System.Globalization;
using System.Net;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class PlaybackTrackerTests
{
    private const string VideoId = "dQw4w9WgXcQ";
    private const string PlayerJson = """
        {"playabilityStatus":{"status":"OK"},"videoDetails":{"videoId":"dQw4w9WgXcQ","title":"Tracker test","author":"Test channel","channelId":"UC0000000000000000000000","lengthSeconds":"120"},"playbackTracking":{"videostatsPlaybackUrl":{"baseUrl":"https://s.youtube.com/api/stats/playback?ns=yt&cpn=old&rt=89&rtn=89&keep=retained"},"videostatsWatchtimeUrl":{"baseUrl":"https://s.youtube.com/api/stats/watchtime?ns=yt&cpn=old&final=1&keep=retained"},"atrUrl":{"baseUrl":"https://s.youtube.com/api/stats/atr?ns=yt&cpn=old&keep=retained&ver=1&docid=server","elapsedMediaTimeSeconds":13}}}
        """;

    [Fact]
    public async Task AuthenticatedTrackerReportsStartProgressPausedAndCompletion()
    {
        var handler = new PlaybackHandler(PlayerJson);
        using var httpClient = new HttpClient(handler);
        var authentication = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        using var client = new YouTubeClient(httpClient, new YouTubeClientOptions { Authentication = authentication });
        var video = await client.Videos.GetAsync(VideoId);
        var tracker = video.CreatePlaybackTracker();

        await tracker.ReportPlaybackStartAsync();
        var start = Assert.Single(handler.StatsRequests, r => r.AbsolutePath.EndsWith("/playback", StringComparison.Ordinal));
        await tracker.ReportProgressAsync(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(120));
        Assert.DoesNotContain(handler.StatsRequests, r => r.AbsolutePath.EndsWith("/atr", StringComparison.Ordinal));
        await tracker.ReportProgressAsync(TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(120), isPlaying: false);
        await tracker.ReportCompletedAsync(TimeSpan.FromSeconds(120));

        var playback = handler.StatsRequests.Where(r => r.AbsolutePath.EndsWith("/playback", StringComparison.Ordinal)).ToArray();
        var watchtime = handler.StatsRequests.Where(r => r.AbsolutePath.EndsWith("/watchtime", StringComparison.Ordinal)).ToArray();
        var atr = handler.StatsRequests.Where(r => r.AbsolutePath.EndsWith("/atr", StringComparison.Ordinal)).ToArray();
        Assert.Single(playback);
        Assert.Equal(3, watchtime.Length);
        Assert.Single(atr);
        var allRequests = playback.Concat(watchtime).Concat(atr).ToArray();
        var nonce = Query(start, "cpn");
        Assert.NotEqual("old", nonce);
        Assert.All(allRequests, request => Assert.Equal(nonce, Query(request, "cpn")));
        Assert.All(allRequests, request => Assert.Equal("retained", Query(request, "keep")));
        Assert.Equal("0", Query(start, "rt"));
        Assert.Equal("0", Query(start, "rtn"));
        Assert.Single(Values(start, "rt"));
        Assert.Single(Values(start, "rtn"));
        Assert.Equal(12, double.Parse(Query(watchtime[0], "cmt")!, CultureInfo.InvariantCulture));
        Assert.Equal(12, double.Parse(Query(watchtime[0], "et")!, CultureInfo.InvariantCulture));
        Assert.Equal(0, double.Parse(Query(watchtime[0], "st")!, CultureInfo.InvariantCulture));
        Assert.Equal(120, double.Parse(Query(watchtime[0], "len")!, CultureInfo.InvariantCulture));
        Assert.Equal(15, double.Parse(Query(watchtime[1], "cmt")!, CultureInfo.InvariantCulture));
        Assert.Equal(15, double.Parse(Query(watchtime[1], "et")!, CultureInfo.InvariantCulture));
        Assert.Equal(12, double.Parse(Query(watchtime[1], "st")!, CultureInfo.InvariantCulture));
        Assert.Equal(120, double.Parse(Query(watchtime[1], "len")!, CultureInfo.InvariantCulture));
        Assert.Equal(120, double.Parse(Query(watchtime[2], "cmt")!, CultureInfo.InvariantCulture));
        Assert.Equal(120, double.Parse(Query(watchtime[2], "et")!, CultureInfo.InvariantCulture));
        Assert.Equal(15, double.Parse(Query(watchtime[2], "st")!, CultureInfo.InvariantCulture));
        Assert.Equal(120, double.Parse(Query(watchtime[2], "len")!, CultureInfo.InvariantCulture));
        Assert.Equal("paused", Query(watchtime[1], "state"));
        Assert.Equal("paused", Query(watchtime[2], "state"));
        Assert.Null(Query(watchtime[1], "final"));
        Assert.Equal("1", Query(watchtime[2], "final"));
        Assert.Null(Query(atr[0], "elapsedMediaTimeSeconds"));
        Assert.Equal("retained", Query(atr[0], "keep"));
        Assert.Equal("1", Query(atr[0], "ver"));
        Assert.Equal("server", Query(atr[0], "docid"));
        Assert.Single(Values(atr[0], "cpn"));
        Assert.All(allRequests, request => Assert.Contains("SAPISID=test-sapisid", handler.CookiesByRequest[request]));
        Assert.Equal(1, handler.BootstrapRequests);
        Assert.Equal(1, handler.PlayerRequests);
        Assert.Equal(1, handler.NextRequests);

        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => tracker.ReportProgressAsync(TimeSpan.FromSeconds(20)));
        Assert.Throws<ObjectDisposedException>(() => video.CreatePlaybackTracker());

        var otherHandler = new PlaybackHandler(PlayerJson);
        using var otherHttpClient = new HttpClient(otherHandler);
        using var otherClient = new YouTubeClient(otherHttpClient);
        var direct = otherClient.Videos.CreatePlaybackTracker(video);
        await direct.ReportPlaybackStartAsync();
        Assert.Single(otherHandler.StatsRequests);
        Assert.NotEqual(nonce, Query(otherHandler.StatsRequests[0], "cpn"));
    }

    [Fact]
    public async Task AnonymousStartReportsWithoutAuthenticationAndUntrustedEndpointsAreNotUsed()
    {
        const string invalidTracking = """
            {"playabilityStatus":{"status":"OK"},"videoDetails":{"videoId":"dQw4w9WgXcQ","title":"Tracker test","author":"Test channel","lengthSeconds":"120"},"playbackTracking":{"videostatsPlaybackUrl":{"baseUrl":"https://evil.invalid/api/stats/playback?ns=yt"},"videostatsWatchtimeUrl":{"baseUrl":"https://not-youtube.invalid/api/stats/watchtime"},"atrUrl":{"baseUrl":"https://s.youtube.com/wrong/path?elapsedMediaTimeSeconds=13","elapsedMediaTimeSeconds":13}}}
            """;
        var anonymousHandler = new PlaybackHandler(PlayerJson);
        using var anonymousHttpClient = new HttpClient(anonymousHandler);
        using var anonymousClient = new YouTubeClient(anonymousHttpClient);
        var anonymousVideo = await anonymousClient.Videos.GetAsync(VideoId);
        await anonymousVideo.CreatePlaybackTracker().ReportPlaybackStartAsync();
        var anonymousPing = Assert.Single(anonymousHandler.StatsRequests);
        Assert.DoesNotContain("SAPISID", anonymousHandler.CookiesByRequest[anonymousPing], StringComparison.Ordinal);

        var invalidHandler = new PlaybackHandler(invalidTracking);
        using var invalidHttpClient = new HttpClient(invalidHandler);
        var auth = YouTubeCookieAuthentication.FromNetscape(
            ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n");
        using var invalidClient = new YouTubeClient(invalidHttpClient, new YouTubeClientOptions { Authentication = auth });
        var invalidVideo = await invalidClient.Videos.GetAsync(VideoId);
        var invalidTracker = invalidVideo.CreatePlaybackTracker();
        await invalidTracker.ReportPlaybackStartAsync();
        await invalidTracker.ReportProgressAsync(TimeSpan.FromSeconds(14));
        await invalidTracker.ReportCompletedAsync(TimeSpan.FromSeconds(20));
        Assert.Empty(invalidHandler.StatsRequests);
        var absentHandler = new PlaybackHandler("""{"playabilityStatus":{"status":"OK"},"videoDetails":{"videoId":"dQw4w9WgXcQ","title":"Tracker test","author":"Test channel"}}""");
        using var absentHttpClient = new HttpClient(absentHandler);
        using var absentClient = new YouTubeClient(absentHttpClient, new YouTubeClientOptions { Authentication = auth });
        var absentVideo = await absentClient.Videos.GetAsync(VideoId);
        await absentVideo.CreatePlaybackTracker().ReportPlaybackStartAsync();
        Assert.Empty(absentHandler.StatsRequests);
    }

    private static string? Query(Uri uri, string name) => Values(uri, name).FirstOrDefault();

    private static string[] Values(Uri uri, string name) =>
        uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => Uri.UnescapeDataString(parts[0]) == name)
            .Select(parts => parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : string.Empty)
            .ToArray();

    private sealed class PlaybackHandler(string playerJson) : HttpMessageHandler
    {
        public int BootstrapRequests { get; private set; }
        public int PlayerRequests { get; private set; }
        public int NextRequests { get; private set; }
        public List<Uri> StatsRequests { get; } = [];
        public Dictionary<Uri, string> CookiesByRequest { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.StartsWith("/api/stats/", StringComparison.Ordinal))
            {
                StatsRequests.Add(uri);
                CookiesByRequest[uri] = request.Headers.TryGetValues("Cookie", out var cookies) ? string.Join(";", cookies) : string.Empty;
                return Json("{}");
            }

            if (uri.AbsolutePath == "/")
            {
                BootstrapRequests++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CLIENT_VERSION\":\"test-version\"</html>")
                };
            }

            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            if (uri.AbsolutePath.EndsWith("/player", StringComparison.Ordinal))
            {
                PlayerRequests++;
                return Json(playerJson);
            }
            if (uri.AbsolutePath.EndsWith("/next", StringComparison.Ordinal))
            {
                NextRequests++;
                return Json("{}");
            }

            return Json("{}");
        }

        private static HttpResponseMessage Json(string value) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(value, System.Text.Encoding.UTF8, "application/json")
        };
    }
}
