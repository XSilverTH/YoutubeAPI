using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Hype;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class HypeFreeTransportTests
{
    private const string VideoUrl = "https://youtu.be/vid00000001";
    private const string ActionPath = "/youtubei/v1/pdg/get_pdg_buy_flow";

    [Fact]
    public async Task AvailabilityDoesNotSubmitAndSendingUsesFreshAction()
    {
        var handler = new HypeHandler();
        using var transport = new HttpClient(handler);
        using var client = SignedInClient(transport);

        Assert.True(await client.Hype.IsFreeHypeAvailableAsync(VideoUrl));
        Assert.Equal(1, handler.NextRequests);
        Assert.Equal(0, handler.MutationRequests);

        var result = await client.Hype.HypeFreeAsync(VideoUrl);

        Assert.Equal(FreeHypeStatus.Confirmed, result.Status);
        Assert.Equal("Synthetic completion", result.ConfirmationText);
        Assert.Equal("Synthetic allowance", result.RemainingAllowanceText);
        Assert.Equal(2, handler.NextRequests);
        Assert.Equal(1, handler.MutationRequests);
        Assert.Equal("gzip", handler.ContentEncoding);
        using var document = JsonDocument.Parse(handler.DecompressedBody!);
        var root = document.RootElement;
        Assert.Equal(2, root.EnumerateObject().Count());
        Assert.Equal("synthetic-action-value-2", root.GetProperty("params").GetString());
        var context = root.GetProperty("context");
        Assert.Equal("synthetic-click-value-2", context.GetProperty("clickTracking").GetProperty("clickTrackingParams").GetString());
        Assert.Equal("WEB", context.GetProperty("client").GetProperty("clientName").GetString());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("path")]
    [InlineData("renderer")]
    public async Task UnrecognizedActionDoesNotSubmit(string variation)
    {
        var action = ReadFixture("HypeFreeAction.json");
        var handler = new HypeHandler
        {
            NextResponse = variation switch
            {
                "path" => action.Replace(ActionPath, "/youtubei/v1/other", StringComparison.Ordinal),
                "renderer" => action.Replace("menuServiceItemRenderer", "menuNavigationItemRenderer", StringComparison.Ordinal),
                _ => "{}"
            }
        };
        using var transport = new HttpClient(handler);
        using var client = SignedInClient(transport);

        Assert.Equal(FreeHypeStatus.Unavailable, (await client.Hype.HypeFreeAsync(VideoUrl)).Status);
        Assert.Equal(1, handler.NextRequests);
        Assert.Equal(0, handler.MutationRequests);
    }

    [Fact]
    public async Task LoggedOutWatchResponseCannotSubmitEvenIfItContainsAnAction()
    {
        var action = ReadFixture("HypeFreeAction.json").TrimStart();
        var handler = new HypeHandler
        {
            NextResponse = "{\"responseContext\":{\"mainAppWebResponseContext\":{\"loggedOut\":true}}," + action[1..]
        };
        using var transport = new HttpClient(handler);
        using var client = SignedInClient(transport);

        await Assert.ThrowsAsync<AuthenticationExpiredException>(() => client.Hype.HypeFreeAsync(VideoUrl));
        Assert.Equal(0, handler.MutationRequests);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("malformed")]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("redirect")]
    public async Task AmbiguousMutationIsNotRetriedAndInvalidatesWatchMetadata(string variation)
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new HypeHandler { MutationOutcome = variation, Cancellation = cancellation };
        using var transport = new HttpClient(handler);
        using var client = SignedInClient(transport);

        var video = await client.Videos.GetAsync(VideoUrl);
        Assert.Equal(9, video.HypeBadge?.Rank);
        var result = await client.Hype.HypeFreeAsync(VideoUrl, cancellation.Token);
        Assert.Equal(FreeHypeStatus.Indeterminate, result.Status);
        Assert.Equal(1, handler.MutationRequests);
        Assert.Null((await client.Videos.GetAsync(VideoUrl)).HypeBadge);
        Assert.Equal(3, handler.NextRequests);
    }

    private static string ReadFixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static YouTubeClient SignedInClient(HttpClient transport) => new(transport, new YouTubeClientOptions
    {
        Authentication = YouTubeCookieAuthentication.FromNetscape(".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n"),
        EnableExperimentalFastStartup = false
    });

    private sealed class HypeHandler : HttpMessageHandler
    {
        public string? NextResponse { get; init; }
        public string? MutationOutcome { get; init; }
        public CancellationTokenSource? Cancellation { get; init; }
        public int NextRequests { get; private set; }
        public int MutationRequests { get; private set; }
        public string? ContentEncoding { get; private set; }
        public string? DecompressedBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
                return Respond("<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"test-version\"</html>", "text/html");

            var path = request.RequestUri!.AbsolutePath;
            if (path == "/youtubei/v1/player")
                return Respond(ReadFixture("HypeWatchPlayer.json"));
            if (path == "/youtubei/v1/next")
            {
                NextRequests++;
                if (MutationOutcome is not null && NextRequests == 1)
                    return Respond(ReadFixture("HypeWatchNext.json"));
                var action = NextResponse ?? ReadFixture("HypeFreeAction.json");
                return Respond(action.Replace("synthetic-action-value", $"synthetic-action-value-{NextRequests}", StringComparison.Ordinal)
                    .Replace("synthetic-click-value", $"synthetic-click-value-{NextRequests}", StringComparison.Ordinal));
            }
            if (path != ActionPath)
                throw new InvalidOperationException($"Unexpected path: {path}");

            MutationRequests++;
            ContentEncoding = request.Content!.Headers.ContentEncoding.Single();
            await using var input = await request.Content.ReadAsStreamAsync(cancellationToken);
            await using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            DecompressedBody = await reader.ReadToEndAsync(cancellationToken);
            return MutationOutcome switch
            {
                "empty" => Respond("{}"),
                "malformed" => Respond("{"),
                "timeout" => throw new TaskCanceledException("Synthetic timeout"),
                "cancel" => CancelInFlight(),
                "redirect" => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect)
                {
                    Headers = { Location = new Uri("https://elsewhere.invalid/") }
                },
                _ => Respond(ReadFixture("HypeFreeCompletion.json"))
            };
        }

        private HttpResponseMessage CancelInFlight()
        {
            Cancellation!.Cancel();
            Cancellation.Token.ThrowIfCancellationRequested();
            return Respond("{}");
        }

        private static HttpResponseMessage Respond(string body, string contentType = "application/json") =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, contentType) };
    }
}
