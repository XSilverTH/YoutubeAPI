using System.Text.Json.Serialization;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Cli.Models;

public sealed record VideoReplayHeatmapResult(
    VideoId VideoId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] VideoReplayHeatmap? Heatmap,
    TimeSpan? At,
    VideoReplaySegment? SegmentAt);
