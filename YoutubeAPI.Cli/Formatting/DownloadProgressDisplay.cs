using System.Globalization;
using System.Text;
using YoutubeAPI.Downloads;

namespace YoutubeAPI.Cli.Formatting;

internal static class DownloadProgressDisplay
{
    private const int BarWidth = 20;

    internal static string Render(DownloadBatchProgress progress, bool singleVideo, int? knownTotal = null)
    {
        var output = new StringBuilder();
        if (singleVideo)
        {
            var item = progress.Items.Count > 0 ? progress.Items[0] : null;
            if (item is null || (item.BytesDownloaded == 0 && item.State is not (DownloadState.WaitingForLive or DownloadState.Muxing or DownloadState.PostProcessing or DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled)))
                return "Preparing…";
            if (item.State == DownloadState.WaitingForLive)
                return $"{item.VideoId}  Waiting for live broadcast…";
            if (item.State is DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled)
                return item.State.ToString();
            AppendItem(output, item, item.VideoId.ToString());
            return output.ToString();
        }

        var total = progress.Total ?? knownTotal;
        output.Append("Downloads ").Append(progress.Completed).Append('/').Append(total?.ToString(CultureInfo.InvariantCulture) ?? "?");
        if (progress.BytesDownloaded > 0)
        {
            output.Append(' ');
            AppendBar(output, progress.BytesDownloaded, progress.TotalBytes);
        }
        else if (progress.TotalBytes is null or <= 0 && progress.Active > 0)
        {
            output.Append(' ');
            AppendIndeterminateBar(output);
        }
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in progress.Items)
        {
            var id = item.VideoId.ToString();
            occurrences.TryGetValue(id, out var occurrence);
            occurrences[id] = ++occurrence;
            if (item.State is DownloadState.Pending or DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled) continue;
            output.AppendLine();
            AppendItem(output, item, occurrence > 1 ? $"{id} (#{occurrence})" : id);
        }
        return output.ToString();
    }

    private static void AppendItem(StringBuilder output, DownloadProgress item, string label)
    {
        output.Append(label).Append("  ");
        if (item.State is DownloadState.Muxing or DownloadState.PostProcessing)
            output.Append(item.State).Append("  ");
        else if (item.State == DownloadState.Downloading && item.ActiveItag is { } itag)
            output.Append("itag ").Append(itag.ToString(CultureInfo.InvariantCulture)).Append("  ");
        if (item.BytesDownloaded <= 0 && item.State == DownloadState.Resolving)
        {
            output.Append("Resolving");
        }
        else if (item.BytesDownloaded > 0)
        {
            output.Append(FormatBytes(item.BytesDownloaded)).Append("  ");
            AppendBar(output, item.BytesDownloaded, item.TotalBytes);
            if (item.TotalBytes is > 0)
                output.Append("  ").Append(Math.Clamp(100d * item.BytesDownloaded / item.TotalBytes.Value, 0, 100).ToString("0.#", CultureInfo.InvariantCulture)).Append('%');
        }
        else
        {
            output.Append(item.State);
        }
        if (item.RecordedDuration is { } recorded)
            output.Append("  ").Append(recorded.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture));
        if (item.BytesPerSecond > 0)
        {
            output.Append("  ").Append((item.BytesPerSecond / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)).Append(" MiB/s");
            if (item.Eta is { } eta) output.Append("  ETA ").Append(eta.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture));
        }
    }

    private static void AppendBar(StringBuilder output, long bytes, long? total)
    {
        if (total is > 0)
        {
            var filled = Math.Clamp((int)(BarWidth * (double)bytes / total.Value), 0, BarWidth);
            output.Append('[').Append('#', filled).Append('-', BarWidth - filled).Append(']');
        }
        else
        {
            AppendIndeterminateBar(output);
        }
    }

    private static void AppendIndeterminateBar(StringBuilder output) =>
        output.Append('[').Append('>').Append('-', BarWidth - 1).Append(']');

    private static string FormatBytes(long bytes) => bytes < 1024 * 1024
        ? $"{bytes / 1024d:0.#} KiB"
        : $"{bytes / (1024d * 1024d):0.0} MiB";
}
