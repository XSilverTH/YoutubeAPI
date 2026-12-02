using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Commands;

internal static class DownloadTargets
{
    internal static async Task<DownloadSource[]> ResolveAsync(
        IEnumerable<string> values,
        bool? preferPlaylist,
        Func<string, CancellationToken, Task<bool>>? prompt,
        CancellationToken token)
    {
        var result = new List<DownloadSource>();
        foreach (var raw in values)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(raw))
                throw new ArgumentException("A download target cannot be empty.");
            var value = raw.Trim();
            var isUrl = Uri.TryCreate(value, UriKind.Absolute, out var uri);
            if (isUrl && (!IsYouTubeHost(uri!.Host) || uri.Scheme is not ("http" or "https")))
                throw new ArgumentException($"Invalid YouTube video or playlist target: '{value}'.");

            var hasVideo = VideoId.TryParse(value, out var video);
            var hasPlaylist = PlaylistId.TryParse(value, out var playlist);
            if (isUrl && !hasVideo && !hasPlaylist)
                throw new ArgumentException($"Could not recognize a video or playlist in target '{value}'.");
            if (!isUrl && value.Length == 11 && hasVideo)
            {
                result.Add(preferPlaylist == true && hasPlaylist
                    ? new DownloadSource(playlist)
                    : new DownloadSource(video));
                continue;
            }
            if (!hasVideo && !hasPlaylist)
                throw new ArgumentException($"Invalid YouTube video or playlist target: '{value}'.");
            if (!hasVideo)
            {
                result.Add(new DownloadSource(playlist));
                continue;
            }
            if (!hasPlaylist)
            {
                result.Add(new DownloadSource(video));
                continue;
            }

            var usePlaylist = preferPlaylist ?? false;
            if (preferPlaylist is null && prompt is not null)
                usePlaylist = await prompt(video.ToString(), token);
            result.Add(usePlaylist ? new DownloadSource(playlist) : new DownloadSource(video));
        }
        return result.ToArray();
    }

    private static bool IsYouTubeHost(string host) =>
        host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
}
