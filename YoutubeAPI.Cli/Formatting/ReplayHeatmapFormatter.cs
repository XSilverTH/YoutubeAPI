using System.Globalization;
using YoutubeAPI.Cli.Models;

namespace YoutubeAPI.Cli.Formatting;

public static class ReplayHeatmapFormatter
{
    public static void Render(VideoReplayHeatmapResult result, TextWriter writer)
    {
        writer.WriteLine($"Video ID: {result.VideoId.Value}");
        if (result.Heatmap is null)
        {
            writer.WriteLine("No Most replayed data is available for this video.");
            return;
        }

        writer.WriteLine("Most replayed");
        if (result.Heatmap.HighestIntensitySegment is { } peak)
            writer.WriteLine($"Highest intensity: {FormatTime(peak.Start)}–{FormatTime(peak.End)} ({FormatIntensity(peak.NormalizedIntensity)})");
        else
            writer.WriteLine("Highest intensity: Unavailable");

        writer.WriteLine("YouTube highlights:");
        if (result.Heatmap.Highlights.Count == 0)
            writer.WriteLine("  None");
        foreach (var highlight in result.Heatmap.Highlights)
        {
            var range = highlight.Start is { } start && highlight.End is { } end
                ? $" [{FormatTime(start)}–{FormatTime(end)}]"
                : "";
            var timestamp = highlight.Timestamp is { } moment ? FormatTime(moment) : "";
            var icon = highlight.Icon is null ? "" : $" ({highlight.Icon})";
            writer.WriteLine($"  {timestamp}{range}  {highlight.Label ?? "Highlight"}{icon}");
        }

        if (result.At is { } at)
        {
            writer.WriteLine($"At {FormatTime(at)}:");
            if (result.SegmentAt is { } segment)
                writer.WriteLine($"  Segment: {FormatTime(segment.Start)}–{FormatTime(segment.End)} (intensity {FormatIntensity(segment.NormalizedIntensity)})");
            else
                writer.WriteLine("  No segment");
        }
    }

    private static string FormatIntensity(double? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "Unavailable";

    private static string FormatTime(TimeSpan value)
    {
        var hours = value.Ticks / TimeSpan.TicksPerHour;
        var millisecondsOnly = value.Ticks % TimeSpan.TicksPerMillisecond == 0;
        var format = (hours, millisecondsOnly) switch
        {
            (0, true) => @"m\:ss\.fff",
            (0, false) => @"m\:ss\.fffffff",
            (_, true) => @"mm\:ss\.fff",
            _ => @"mm\:ss\.fffffff"
        };
        var clock = value.ToString(format, CultureInfo.InvariantCulture);
        return hours == 0 ? clock : FormattableString.Invariant($"{hours}:{clock}");
    }
}
