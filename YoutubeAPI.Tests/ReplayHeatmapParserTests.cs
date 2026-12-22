using System.Text.Json;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class ReplayHeatmapParserTests
{
    private static readonly VideoId Id = new("YE7VzlLtp-4");

    [Fact]
    public void ParsesCapturedWatchNextTimelineAndIndependentHighlight()
    {
        using var json = LoadFixture("ReplayHeatmapCurrent.json");
        var heatmap = Assert.IsType<VideoReplayHeatmap>(ReplayHeatmapParser.Parse(json.RootElement, Id));
        Assert.Equal(100, heatmap.Segments.Count);
        Assert.Equal(Ms(5970), heatmap.Segments[0].Duration);
        Assert.Equal(Ms(597000), heatmap.Segments[^1].End);
        Assert.Equal(0.50009204511707739, heatmap.Segments[^1].NormalizedIntensity);
        Assert.Same(heatmap.Segments[0], heatmap.HighestIntensitySegment);

        var highlight = Assert.Single(heatmap.Highlights);
        Assert.Equal(new VideoReplayHighlight(Ms(555210), Ms(549240), Ms(597000), "Most replayed", "UNKNOWN"), highlight);
        Assert.NotSame(heatmap.HighestIntensitySegment, heatmap.GetSegmentAt(highlight.Timestamp!.Value));
        Assert.Equal(new VideoReplayHeatmapMetadata(40, 4, Ms(200)), heatmap.Metadata);
        Assert.Null(heatmap.GetSegmentAt(Ms(597000)));

        var restored = JsonSerializer.Deserialize<VideoReplayHeatmap>(JsonSerializer.Serialize(heatmap));
        Assert.NotNull(restored);
        Assert.Equal(Id, restored.VideoId);
        Assert.Equal(heatmap.Segments, restored.Segments);
        Assert.Equal(heatmap.Highlights, restored.Highlights);
        Assert.Equal(heatmap.Metadata, restored.Metadata);
        Assert.Equal(heatmap.HighestIntensitySegment, restored.HighestIntensitySegment);
    }

    [Fact]
    public void ParsesLegacyPlayerBarMarkers()
    {
        // Captured SrsCEbi5N7Y marker values: https://www.trickster.dev/post/how-to-scrape-youtube-view-intensity-time-series/
        // Legacy watch-next path: https://github.com/yt-dlp/yt-dlp/pull/8299
        using var json = JsonDocument.Parse("""
            {"playerOverlays":{"playerOverlayRenderer":{"decoratedPlayerBarRenderer":{"decoratedPlayerBarRenderer":{"playerBar":{
              "multiMarkersPlayerBarRenderer":{"markersMap":[{"key":"HEATSEEKER","value":{"heatmap":{"heatmapRenderer":{
                "heatMarkers":[
                  {"heatMarkerRenderer":{"timeRangeStartMillis":0,"markerDurationMillis":8040,"heatMarkerIntensityScoreNormalized":1}},
                  {"heatMarkerRenderer":{"timeRangeStartMillis":8040,"markerDurationMillis":8040,"heatMarkerIntensityScoreNormalized":0.6048726840234977}}
                ]
              }}}}]}
            }}}}}}
            """);
        var heatmap = Assert.IsType<VideoReplayHeatmap>(ReplayHeatmapParser.Parse(json.RootElement, new VideoId("SrsCEbi5N7Y")));
        Assert.Collection(heatmap.Segments,
            segment => Assert.Equal(new VideoReplaySegment(Ms(0), Ms(8040), 1), segment),
            segment => Assert.Equal(new VideoReplaySegment(Ms(8040), Ms(8040), 0.6048726840234977), segment));
        Assert.Empty(heatmap.Highlights);
    }

    [Fact]
    public void DistinguishesGapsMissingScoresZeroAndTies()
    {
        using var json = Current("""
            "markers":[
              {"startMillis":"3","durationMillis":"5","intensityScoreNormalized":0.8},
              {"startMillis":"0","durationMillis":"3","intensityScoreNormalized":0.8},
              {"startMillis":"3","durationMillis":"2","intensityScoreNormalized":1},
              {"startMillis":"4","durationMillis":"1","intensityScoreNormalized":1},
              {"startMillis":"10","durationMillis":"2"},
              {"startMillis":"15","durationMillis":"1","intensityScoreNormalized":0},
              {"startMillis":"16","durationMillis":"2","intensityScoreNormalized":1.2},
              {"startMillis":"bad","durationMillis":"2"},
              {"startMillis":"30","durationMillis":"0"},
              {"startMillis":"922337203685477","durationMillis":"1"},
              null
            ]
            """);
        var heatmap = Assert.IsType<VideoReplayHeatmap>(ReplayHeatmapParser.Parse(json.RootElement, Id));
        Assert.Collection(heatmap.Segments,
            s => Assert.Equal(new VideoReplaySegment(Ms(0), Ms(3), 0.8), s),
            s => Assert.Equal(new VideoReplaySegment(Ms(3), Ms(5), 0.8), s),
            s => Assert.Equal(new VideoReplaySegment(Ms(10), Ms(2), null), s),
            s => Assert.Equal(new VideoReplaySegment(Ms(15), Ms(1), 0), s),
            s => Assert.Equal(new VideoReplaySegment(Ms(16), Ms(2), null), s));
        Assert.Same(heatmap.Segments[0], heatmap.HighestIntensitySegment);
        Assert.Null(heatmap.GetSegmentAt(Ms(-1)));
        Assert.Same(heatmap.Segments[0], heatmap.GetSegmentAt(Ms(0)));
        Assert.Same(heatmap.Segments[1], heatmap.GetSegmentAt(Ms(3)));
        Assert.Null(heatmap.GetSegmentAt(Ms(8)));
        Assert.Null(heatmap.GetSegmentAt(Ms(18)));
        Assert.Equal(heatmap.Segments.Take(2), heatmap.GetSegmentsInRange(Ms(2), Ms(10)));
        Assert.Empty(heatmap.GetSegmentsInRange(Ms(8), Ms(10)));
        Assert.Empty(heatmap.GetSegmentsInRange(Ms(3), Ms(3)));
        Assert.Empty(heatmap.GetSegmentsInRange(Ms(15), Ms(10)));
    }

    [Fact]
    public void PreservesRegionWithoutInventingATimestampOrScore()
    {
        using var json = Current("""
            "markers":[], "markersDecoration":{"timedMarkerDecorations":[
              {"visibleTimeRangeStartMillis":9,"visibleTimeRangeEndMillis":21,"label":{"simpleText":"Most replayed"},"icon":"UNKNOWN"},
              {"decorationTimeMillis":"bad"}
            ]}
            """);
        var heatmap = Assert.IsType<VideoReplayHeatmap>(ReplayHeatmapParser.Parse(json.RootElement, Id));
        Assert.Empty(heatmap.Segments);
        Assert.Null(heatmap.HighestIntensitySegment);
        Assert.Equal(new VideoReplayHighlight(null, Ms(9), Ms(21), "Most replayed", "UNKNOWN"), Assert.Single(heatmap.Highlights));
    }

    [Fact]
    public void ReturnsNullForPublicVideoWithoutReplayDataAndForMalformedReplayPayload()
    {
        using var unavailable = LoadFixture("ReplayHeatmapUnavailable.json");
        using var malformed = Current("""
            "markers":[null, {"startMillis":"1","durationMillis":{}}, {"startMillis":"-1","durationMillis":"2"}],
            "markersMetadata":{"heatmapMetadata":{"maxHeightDp":40}},
            "markersDecoration":{"timedMarkerDecorations":"bad"}
            """);
        Assert.Null(ReplayHeatmapParser.Parse(unavailable.RootElement, new VideoId("ciSzqTlacRM")));
        Assert.Null(ReplayHeatmapParser.Parse(malformed.RootElement, Id));
    }

    [Fact]
    public void DoesNotUseOtherEntityTypesOrAnotherVideosHeatmap()
    {
        using var json = JsonDocument.Parse("""
            {"frameworkUpdates":{"entityBatchUpdate":{"mutations":[
              {"payload":{"macroMarkersListEntity":{"markersList":{"markerType":"MARKER_TYPE_AUTO_CHAPTERS","markers":[{"startMillis":"0","durationMillis":"10"}]}}}},
              {"payload":{"macroMarkersListEntity":{"externalVideoId":"dQw4w9WgXcQ","markersList":{"markerType":"MARKER_TYPE_HEATMAP","markers":[{"startMillis":"0","durationMillis":"10","intensityScoreNormalized":1}]}}}}
            ]}}}
            """);
        Assert.Null(ReplayHeatmapParser.Parse(json.RootElement, Id));
    }

    // Public WEB watch-next captures trimmed to the fields relevant to replay parsing.
    private static JsonDocument LoadFixture(string name)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        return JsonDocument.Parse(file);
    }

    private static JsonDocument Current(string fields) =>
        JsonDocument.Parse("""{"frameworkUpdates":{"entityBatchUpdate":{"mutations":[{"payload":{"macroMarkersListEntity":{"markersList":{"markerType":"MARKER_TYPE_HEATMAP",""" +
                           fields + """}}}}]}}}""");

    private static TimeSpan Ms(long milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
