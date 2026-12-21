using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal static class ReplayHeatmapParser
{
    private const long MaxMilliseconds = long.MaxValue / TimeSpan.TicksPerMillisecond;

    public static VideoReplayHeatmap? Parse(JsonElement root, VideoId videoId)
    {
        VideoReplayHeatmap? highlightsOnly = null;
        var mutations = root.GetPropertyOrDefault("frameworkUpdates").GetPropertyOrDefault("entityBatchUpdate")
            .GetPropertyOrDefault("mutations");
        if (mutations.ValueKind == JsonValueKind.Array)
            foreach (var mutation in mutations.EnumerateArray())
            {
                var entity = mutation.GetPropertyOrDefault("payload").GetPropertyOrDefault("macroMarkersListEntity");
                var list = entity.GetPropertyOrDefault("markersList");
                if (ReadString(list.GetPropertyOrDefault("markerType")) != "MARKER_TYPE_HEATMAP" ||
                    ReadString(entity.GetPropertyOrDefault("externalVideoId")) is { } id && id != videoId.Value)
                    continue;

                var current = ReadHeatmap(videoId, list.GetPropertyOrDefault("markers"),
                    list.GetPropertyOrDefault("markersDecoration").GetPropertyOrDefault("timedMarkerDecorations"),
                    list.GetPropertyOrDefault("markersMetadata").GetPropertyOrDefault("heatmapMetadata"), legacy: false);
                if (current?.Segments.Count > 0)
                    return current;
                highlightsOnly ??= current;
            }

        var map = root.GetPropertyOrDefault("playerOverlays").GetPropertyOrDefault("playerOverlayRenderer")
            .GetPropertyOrDefault("decoratedPlayerBarRenderer").GetPropertyOrDefault("decoratedPlayerBarRenderer")
            .GetPropertyOrDefault("playerBar").GetPropertyOrDefault("multiMarkersPlayerBarRenderer")
            .GetPropertyOrDefault("markersMap");
        if (map.ValueKind == JsonValueKind.Array)
            foreach (var entry in map.EnumerateArray())
            {
                var renderer = entry.GetPropertyOrDefault("value").GetPropertyOrDefault("heatmap")
                    .GetPropertyOrDefault("heatmapRenderer");
                if (renderer.ValueKind != JsonValueKind.Object)
                    continue;

                var legacy = ReadHeatmap(videoId, renderer.GetPropertyOrDefault("heatMarkers"),
                    renderer.GetPropertyOrDefault("heatMarkersDecorations"), renderer, legacy: true);
                if (legacy?.Segments.Count > 0)
                    return legacy;
                highlightsOnly ??= legacy;
            }

        return highlightsOnly;
    }

    private static VideoReplayHeatmap? ReadHeatmap(
        VideoId videoId, JsonElement markers, JsonElement decorations, JsonElement metadata, bool legacy)
    {
        var segments = ReadSegments(markers, legacy);
        var highlights = ReadHighlights(decorations, legacy);
        if (segments is null or { Count: 0 } && highlights is null or { Count: 0 })
            return null;

        var max = ReadNonnegativeInt(metadata.GetPropertyOrDefault("maxHeightDp"));
        var min = ReadNonnegativeInt(metadata.GetPropertyOrDefault("minHeightDp"));
        var animation = ReadTime(metadata, "showHideAnimationDurationMillis");
        return new(videoId, segments is null ? [] : segments, highlights is null ? [] : highlights,
            max is null && min is null && animation is null ? null : new(max, min, animation));
    }

    private static List<VideoReplaySegment>? ReadSegments(JsonElement markers, bool legacy)
    {
        if (markers.ValueKind != JsonValueKind.Array || markers.GetArrayLength() == 0)
            return null;

        var segments = new List<VideoReplaySegment>(markers.GetArrayLength());
        var ordered = true;
        foreach (var entry in markers.EnumerateArray())
        {
            var marker = legacy ? entry.GetPropertyOrDefault("heatMarkerRenderer") : entry;
            var start = ReadMilliseconds(marker.GetPropertyOrDefault(legacy ? "timeRangeStartMillis" : "startMillis"));
            var duration = ReadMilliseconds(marker.GetPropertyOrDefault(legacy ? "markerDurationMillis" : "durationMillis"));
            if (start is not long offset || duration is not long length || length == 0 || offset > MaxMilliseconds - length)
                continue;

            var value = marker.GetPropertyOrDefault(legacy ? "heatMarkerIntensityScoreNormalized" : "intensityScoreNormalized");
            double? intensity = value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var score)
                && score is >= 0 and <= 1 ? score : null;
            var segment = new VideoReplaySegment(FromMilliseconds(offset), FromMilliseconds(length), intensity);
            ordered &= segments.Count == 0 || segments[^1].Start <= segment.Start;
            segments.Add(segment);
        }

        // Do not reorder equal starts: for overlaps, the first interval at that start wins.
        if (!ordered)
            segments = segments.OrderBy(static s => s.Start).ToList();

        var accepted = 0;
        var previousEnd = TimeSpan.Zero;
        for (var i = 0; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (segment.Start < previousEnd)
                continue;

            segments[accepted++] = segment;
            previousEnd = segment.End;
        }

        segments.RemoveRange(accepted, segments.Count - accepted);
        return segments;
    }

    private static List<VideoReplayHighlight>? ReadHighlights(JsonElement decorations, bool legacy)
    {
        if (decorations.ValueKind != JsonValueKind.Array || decorations.GetArrayLength() == 0)
            return null;

        var highlights = new List<VideoReplayHighlight>(decorations.GetArrayLength());
        foreach (var entry in decorations.EnumerateArray())
        {
            var decoration = legacy ? entry.GetPropertyOrDefault("timedMarkerDecorationRenderer") : entry;
            var timestamp = ReadTime(decoration, "decorationTimeMillis");
            var start = ReadTime(decoration, "visibleTimeRangeStartMillis");
            var end = ReadTime(decoration, "visibleTimeRangeEndMillis");
            if (timestamp is null && (start is null || end is null || end <= start))
                continue;

            var label = ReadLabel(decoration.GetPropertyOrDefault("label"));
            var icon = decoration.GetPropertyOrDefault("icon");
            highlights.Add(new(timestamp, start, end, label,
                ReadString(icon) ?? ReadString(icon.GetPropertyOrDefault("iconType"))));
        }
        return highlights;
    }

    private static string? ReadLabel(JsonElement label)
    {
        var runs = label.GetPropertyOrDefault("runs");
        if (runs.ValueKind != JsonValueKind.Array)
            return ReadString(label) ?? ReadString(label.GetPropertyOrDefault("simpleText"));

        var text = new System.Text.StringBuilder();
        foreach (var run in runs.EnumerateArray())
            if (ReadString(run.GetPropertyOrDefault("text")) is { } part)
                text.Append(part);
        return text.Length == 0 ? null : text.ToString();
    }

    private static string? ReadString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? ReadNonnegativeInt(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result) && result >= 0 ? result : null;

    private static TimeSpan? ReadTime(JsonElement element, string property) =>
        ReadMilliseconds(element.GetPropertyOrDefault(property)) is { } milliseconds ? FromMilliseconds(milliseconds) : null;

    private static long? ReadMilliseconds(JsonElement value)
    {
        long milliseconds = 0;
        var valid = value.ValueKind == JsonValueKind.Number
            ? value.TryGetInt64(out milliseconds)
            : value.ValueKind == JsonValueKind.String &&
              long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds);

        return valid && milliseconds is >= 0 and <= MaxMilliseconds ? milliseconds : null;
    }

    private static TimeSpan FromMilliseconds(long milliseconds) =>
        TimeSpan.FromTicks(milliseconds * TimeSpan.TicksPerMillisecond);
}
