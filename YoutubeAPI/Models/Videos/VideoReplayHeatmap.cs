using System.Text.Json.Serialization;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

/// <summary>YouTube's Most replayed timeline and highlighted moments for a video.</summary>
public sealed class VideoReplayHeatmap
{
    /// <summary>Creates a heatmap from segments and highlights, taking a snapshot of both lists.</summary>
    /// <exception cref="ArgumentException">Segments are not in chronological order or contain invalid or overlapping intervals.</exception>
    public VideoReplayHeatmap(
        VideoId videoId,
        IReadOnlyList<VideoReplaySegment> segments,
        IReadOnlyList<VideoReplayHighlight> highlights,
        VideoReplayHeatmapMetadata? metadata = null)
    {
        VideoId = videoId;
        var snapshot = segments.ToArray();
        var previousEnd = TimeSpan.Zero;
        foreach (var segment in snapshot)
        {
            if (segment.Start < previousEnd || segment.Duration <= TimeSpan.Zero ||
                segment.Start.Ticks > TimeSpan.MaxValue.Ticks - segment.Duration.Ticks)
                throw new ArgumentException("Segments must be ordered, positive-duration, non-overlapping intervals.", nameof(segments));
            previousEnd = segment.End;
            if (segment.NormalizedIntensity is { } score &&
                (HighestIntensitySegment is null || score > HighestIntensitySegment.NormalizedIntensity))
                HighestIntensitySegment = segment;
        }

        Segments = Array.AsReadOnly(snapshot);
        Highlights = Array.AsReadOnly(highlights.ToArray());
        Metadata = metadata;
    }

    /// <summary>Gets the video this heatmap describes.</summary>
    public VideoId VideoId { get; }

    /// <summary>Gets the original segments in chronological order, without interpolation or resampling.</summary>
    public IReadOnlyList<VideoReplaySegment> Segments { get; }

    /// <summary>Gets the highlighted moments or regions supplied by YouTube, in response order.</summary>
    public IReadOnlyList<VideoReplayHighlight> Highlights { get; }

    /// <summary>Gets optional heatmap display metadata supplied by YouTube.</summary>
    public VideoReplayHeatmapMetadata? Metadata { get; }

    /// <summary>Gets the earliest segment with the greatest supplied intensity, or <c>null</c> if no segment has a score.</summary>
    /// <remarks>This is derived from <see cref="Segments"/>; see <see cref="Highlights"/> for YouTube's supplied moments.</remarks>
    [JsonIgnore]
    public VideoReplaySegment? HighestIntensitySegment { get; }

    /// <summary>Gets the segment covering a timestamp, or <c>null</c> if there is none.</summary>
    /// <remarks>Intervals are start-inclusive and end-exclusive; gaps do not belong to any segment.</remarks>
    public VideoReplaySegment? GetSegmentAt(TimeSpan timestamp)
    {
        var index = FindFirstEndingAfter(timestamp);
        return index < Segments.Count && Segments[index].Start <= timestamp ? Segments[index] : null;
    }

    /// <summary>Enumerates original segments intersecting the start-inclusive, end-exclusive range.</summary>
    /// <remarks>Segments are not clipped. An empty or reversed range yields no segments.</remarks>
    public IEnumerable<VideoReplaySegment> GetSegmentsInRange(TimeSpan start, TimeSpan end)
    {
        if (end <= start)
            yield break;

        for (var i = FindFirstEndingAfter(start); i < Segments.Count && Segments[i].Start < end; i++)
            yield return Segments[i];
    }

    private int FindFirstEndingAfter(TimeSpan timestamp)
    {
        var low = 0;
        var high = Segments.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (Segments[middle].End <= timestamp)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }
}

/// <summary>Display metadata supplied alongside YouTube's replay heatmap.</summary>
/// <param name="MaxHeightDp">The maximum display height in density-independent pixels, if supplied.</param>
/// <param name="MinHeightDp">The minimum display height in density-independent pixels, if supplied.</param>
/// <param name="ShowHideAnimationDuration">The display animation duration, if supplied.</param>
public sealed record VideoReplayHeatmapMetadata(
    int? MaxHeightDp = null, int? MinHeightDp = null, TimeSpan? ShowHideAnimationDuration = null);

/// <summary>A non-overlapping interval in a replay-intensity timeline.</summary>
/// <param name="Start">The inclusive start relative to the video timeline.</param>
/// <param name="Duration">The original duration of the interval.</param>
/// <param name="NormalizedIntensity">YouTube's normalized replay score from 0 to 1, or <c>null</c> if missing or invalid. Not a view count or retention percentage.</param>
public sealed record VideoReplaySegment(TimeSpan Start, TimeSpan Duration, double? NormalizedIntensity)
{
    /// <summary>Gets the exclusive end, calculated from the supplied start and duration.</summary>
    [JsonIgnore]
    public TimeSpan End => Start + Duration;
}

/// <summary>A moment or visible region explicitly highlighted by YouTube, independent of the timeline's maximum score.</summary>
/// <param name="Timestamp">The highlighted timestamp, if supplied.</param>
/// <param name="Start">The start of the visible range, if supplied.</param>
/// <param name="End">The end of the visible range, if supplied.</param>
/// <param name="Label">The display text supplied by YouTube.</param>
/// <param name="Icon">The display icon identifier supplied by YouTube.</param>
public sealed record VideoReplayHighlight(
    TimeSpan? Timestamp, TimeSpan? Start = null, TimeSpan? End = null, string? Label = null, string? Icon = null);
