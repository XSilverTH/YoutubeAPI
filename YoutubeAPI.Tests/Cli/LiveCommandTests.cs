using System.Globalization;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Tests.Cli;

public sealed class LiveCommandTests
{
    private const string SampleVideoId = "jfKfPfyJRdk";

    [Theory]
    [InlineData("30s", 30)]
    [InlineData("5m", 300)]
    [InlineData("1h", 3600)]
    [InlineData("00:02:30", 150)]
    [InlineData("45", 45)]
    public void ParseDurationAcceptsHumanAndClockFormats(string input, double expectedSeconds)
    {
        var parsed = LiveCommands.ParseDuration(input, "--live-duration");
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), parsed);
    }

    [Theory]
    [InlineData("top", LiveChatMode.TopChat)]
    [InlineData("all", LiveChatMode.LiveChat)]
    [InlineData("live", LiveChatMode.LiveChat)]
    public void ParseChatModeMapsSupportedValues(string input, LiveChatMode expected)
    {
        Assert.Equal(expected, LiveCommands.ParseChatMode(input));
    }

    [Fact]
    public void CliJsonContextSerializesLiveModelsAndPolymorphicChatEvents()
    {
        var status = new LiveStatusSnapshot(
            new VideoId(SampleVideoId),
            LiveBroadcastState.Live,
            false,
            null,
            DateTimeOffset.Parse("2026-08-19T12:00:00Z", CultureInfo.InvariantCulture),
            null,
            7451,
            TimeSpan.FromSeconds(10),
            null,
            true);

        var statusJson = JsonSerializer.Serialize(status, CliJsonContext.Default.LiveStatusSnapshot);
        using (var doc = JsonDocument.Parse(statusJson))
        {
            Assert.Equal("Live", doc.RootElement.GetProperty("state").GetString());
            Assert.Equal(7451, doc.RootElement.GetProperty("concurrentViewers").GetInt64());
        }

        LiveChatEvent sc = new LiveChatSuperChat(
            "sc_1",
            DateTimeOffset.Parse("2026-08-19T12:05:00Z", CultureInfo.InvariantCulture),
            TimeSpan.FromMinutes(5),
            new LiveChatAuthor(null, "Donor", [], [], false, false, true, false),
            "Keep it up!",
            [new LiveChatMessageRun("Keep it up!")],
            "$10.00",
            10m,
            "$",
            new LiveChatColors(HeaderBackground: "#FF00BFA5"));

        var chatJson = JsonSerializer.Serialize(sc, CliJsonContext.Default.LiveChatEvent);
        using (var doc = JsonDocument.Parse(chatJson))
        {
            Assert.Equal("superChat", doc.RootElement.GetProperty("kind").GetString());
            Assert.Equal("$10.00", doc.RootElement.GetProperty("amountText").GetString());
        }

        var archiveResult = new LiveChatArchiveResult(new VideoId(SampleVideoId), "/tmp/chat.ndjson");
        var archiveJson = JsonSerializer.Serialize(archiveResult, CliJsonContext.Default.LiveChatArchiveResult);
        Assert.Contains("/tmp/chat.ndjson", archiveJson);
    }

    [Fact]
    public void TableFormatterRendersLiveDetailsStatusManifestAndChatEvents()
    {
        var video = new Video(
            new VideoId(SampleVideoId),
            "Lofi Live",
            new ChannelSummary(new ChannelId("UCSJ4gkVC6NrvII8umztf0Ow"), "Lofi Girl", "@LofiGirl",
                new Uri("https://www.youtube.com/channel/UCSJ4gkVC6NrvII8umztf0Ow"), [], true, null),
            null,
            new Uri($"https://www.youtube.com/watch?v={SampleVideoId}"),
            [],
            "Started streaming",
            null,
            false,
            new VideoStatistics(7451, 1000, null),
            "Chill beats",
            [],
            null,
            LiveBroadcastState.Live)
        {
            LiveDetails = new LiveBroadcastDetails(
                LiveBroadcastState.Live,
                ConcurrentViewers: 7451,
                IsDvrEnabled: true,
                LatencyMode: LiveLatencyMode.Low,
                HasLiveChat: true)
        };

        using var writer = new StringWriter();
        TableFormatter.RenderVideo(video, writer);
        var videoText = writer.ToString();
        Assert.Contains("Watching:     7451", videoText);
        Assert.Contains("DVR:          Enabled", videoText);
        Assert.Contains("Latency:      Low", videoText);
        Assert.Contains("Live Chat:    Live", videoText);

        using var chatWriter = new StringWriter();
        TableFormatter.RenderLiveChatEvent(
            new LiveChatTextMessage("1", null, TimeSpan.FromSeconds(12),
                new LiveChatAuthor(null, "Host", [], [], true, false, false, true),
                "Hello!", [new LiveChatMessageRun("Hello!")]),
            chatWriter);
        Assert.Contains("[0:12] Host [OWNER]: Hello!", chatWriter.ToString());
    }

    [Fact]
    public void DownloadProgressDisplayRendersWaitingForLiveAndRecordedDuration()
    {
        var waiting = new DownloadBatchProgress(DownloadState.WaitingForLive, 0, null, 0, 0, 1, 1,
        [
            new DownloadProgress(new VideoId(SampleVideoId), DownloadState.WaitingForLive)
        ]);
        Assert.Contains("Waiting for live broadcast", DownloadProgressDisplay.Render(waiting, singleVideo: true));

        var recording = new DownloadBatchProgress(DownloadState.Downloading, 2048, null, 0, 0, 1, 1,
        [
            new DownloadProgress(new VideoId(SampleVideoId), DownloadState.Downloading, 2048, null, 1024, null, 95, TimeSpan.FromSeconds(75))
        ]);
        var rendered = DownloadProgressDisplay.Render(recording, singleVideo: true);
        Assert.Contains("00:01:15", rendered);
        Assert.Contains("itag 95", rendered);
    }
}
