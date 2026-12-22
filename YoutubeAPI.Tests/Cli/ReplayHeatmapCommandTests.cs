using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests.Cli;

public sealed class ReplayHeatmapCommandTests
{
    [Theory]
    [InlineData("12.5", 12.5)]
    [InlineData("1:02.5", 62.5)]
    [InlineData("2:01:02.5", 7262.5)]
    [InlineData("90:00", 5400)]
    public void ParsesInvariantTimestampForms(string value, double expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), VideoCommands.ParseHeatmapTimestamp(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("1:60")]
    [InlineData("1:02:60")]
    [InlineData("1,5")]
    [InlineData("1:2:3:4")]
    [InlineData("NaN")]
    [InlineData("99999999999999999999999999999")]
    public void RejectsAmbiguousOrInvalidTimestamps(string value)
    {
        Assert.Throws<FormatException>(() => VideoCommands.ParseHeatmapTimestamp(value));
    }

    [Fact]
    public void PreservesTimestampTicksAtTimelineBoundaries()
    {
        Assert.Equal(TimeSpan.FromTicks(49_999_999), VideoCommands.ParseHeatmapTimestamp("4.9999999"));
        Assert.Equal(TimeSpan.MaxValue, VideoCommands.ParseHeatmapTimestamp("922337203685.4775807"));
    }

    [Fact]
    public void TextShowsExplicitHighlightsSeparatelyFromDerivedPeakAndInspection()
    {
        var segments = new[]
        {
            new VideoReplaySegment(TimeSpan.Zero, TimeSpan.FromSeconds(10), 0.2),
            new VideoReplaySegment(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10), 0.9)
        };
        var heatmap = new VideoReplayHeatmap(VideoId.Parse("dQw4w9WgXcQ"), segments,
            [new VideoReplayHighlight(TimeSpan.FromSeconds(12), Label: "Replay")]);
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        ReplayHeatmapFormatter.Render(new VideoReplayHeatmapResult(heatmap.VideoId, heatmap, TimeSpan.FromSeconds(12), segments[1]), writer);
        var text = writer.ToString();
        Assert.Contains("Highest intensity: 0:10.000–0:20.000", text);
        Assert.Contains($"YouTube highlights:{Environment.NewLine}  0:12.000  Replay", text);
        Assert.Contains("At 0:12.000:", text);
    }

    [Fact]
    public void TextPreservesFractionalTicksAndShowsTotalHours()
    {
        var id = VideoId.Parse("dQw4w9WgXcQ");
        var moment = TimeSpan.FromHours(30) + TimeSpan.FromTicks(1);
        var heatmap = new VideoReplayHeatmap(id, [], [new VideoReplayHighlight(moment)]);
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        ReplayHeatmapFormatter.Render(new VideoReplayHeatmapResult(id, heatmap, moment, null), writer);
        Assert.Contains("At 30:00:00.0000001:", writer.ToString());
    }

    [Fact]
    public void MissingHeatmapRendersVideoIdAndNoReplayData()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var result = new VideoReplayHeatmapResult(VideoId.Parse("dQw4w9WgXcQ"), null, null, null);
        ReplayHeatmapFormatter.Render(result, writer);
        Assert.Contains("Video ID: dQw4w9WgXcQ", writer.ToString());
        Assert.Contains("No Most replayed data is available for this video.", writer.ToString());
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result, CliJsonContext.Default.VideoReplayHeatmapResult));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("heatmap").ValueKind);
    }

    [Fact]
    public void JsonRetainsTimelineAndAddsTimestampInspection()
    {
        var heatmap = new VideoReplayHeatmap(VideoId.Parse("dQw4w9WgXcQ"),
            [new VideoReplaySegment(TimeSpan.Zero, TimeSpan.FromSeconds(5), 0.75)],
            [new VideoReplayHighlight(TimeSpan.FromSeconds(2), Label: "Replay")]);
        var result = new VideoReplayHeatmapResult(heatmap.VideoId, heatmap, TimeSpan.FromSeconds(2), heatmap.GetSegmentAt(TimeSpan.FromSeconds(2)));
        var json = JsonSerializer.Serialize(result, CliJsonContext.Default.VideoReplayHeatmapResult);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Single(root.GetProperty("heatmap").GetProperty("segments").EnumerateArray());
        Assert.Single(root.GetProperty("heatmap").GetProperty("highlights").EnumerateArray());
        Assert.Equal("00:00:02", root.GetProperty("at").GetString());
        Assert.Equal(0.75, root.GetProperty("segmentAt").GetProperty("normalizedIntensity").GetDouble());
    }
}
