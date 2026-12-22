using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Commands;

internal abstract record AutoTarget
{
    internal sealed record File(string Path) : AutoTarget;
    internal sealed record Video(VideoId Id) : AutoTarget;
    internal sealed record Playlist(PlaylistId Id) : AutoTarget;
    internal sealed record VideoAndPlaylist(VideoId VideoId, PlaylistId PlaylistId) : AutoTarget;
    internal sealed record Channel(ChannelReference Reference) : AutoTarget;
    internal sealed record Post(PostId Id) : AutoTarget;
}

internal static class TargetClassifier
{
    private static readonly string[] KnownPlaylistPrefixes =
    [
        "PL", "UU", "LL", "FL", "OL", "RD", "CL", "EL", "PU"
    ];

    private static readonly HashSet<string> ReservedRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "watch", "playlist", "results", "shorts", "live", "embed",
        "clip", "clips", "feed", "gaming", "podcasts", "courses",
        "premium", "account", "channel", "c", "user", "u", "post"
    };

    internal static AutoTarget Classify(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("Target cannot be empty.");

        if (File.Exists(target))
            return new AutoTarget.File(target);

        var trimmed = target.Trim();
        if (File.Exists(trimmed))
            return new AutoTarget.File(trimmed);

        if (TryNormalizeUrl(trimmed, out var uri))
        {
            var hasVideo = VideoId.TryParse(trimmed, out var videoId);
            var hasPlaylist = PlaylistId.TryParse(trimmed, out var playlistId);

            if (hasVideo && hasPlaylist)
                return new AutoTarget.VideoAndPlaylist(videoId, playlistId);
            if (hasVideo)
                return new AutoTarget.Video(videoId);
            if (hasPlaylist)
                return new AutoTarget.Playlist(playlistId);

            if (PostId.TryParse(trimmed, out var postId))
                return new AutoTarget.Post(postId);

            if (ChannelReference.TryParse(trimmed, out var channelRef) && !IsReservedRouteUrl(uri))
                return new AutoTarget.Channel(channelRef);

            throw Unrecognized(target);
        }

        // If the input looks like a URL with an unsupported scheme or non-YouTube host, fail immediately.
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out _))
            throw Unrecognized(target);

        if (ChannelReference.TryParse(trimmed, out var bareChannel))
            return new AutoTarget.Channel(bareChannel);

        if (VideoId.TryParse(trimmed, out var bareVideo))
            return new AutoTarget.Video(bareVideo);

        if (PlaylistId.TryParse(trimmed, out var barePlaylist) && IsLikelyRawPlaylistId(trimmed))
            return new AutoTarget.Playlist(barePlaylist);

        throw Unrecognized(target);
    }

    internal static async Task<string[]> ReadUrlsFileAsync(string path, CancellationToken token)
    {
        var rawLines = await File.ReadAllLinesAsync(path, token);
        var targets = new List<string>();
        foreach (var line in rawLines)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;
            targets.Add(trimmed);
        }

        if (targets.Count == 0)
            throw new ArgumentException($"No targets found in '{path}'.");

        return targets.ToArray();
    }

    private static bool TryNormalizeUrl(string input, out Uri uri)
    {
        var candidate = input;
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            if (candidate.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("youtube.", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("m.youtube.", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("music.youtube.", StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith("youtu.be/", StringComparison.OrdinalIgnoreCase))
            {
                candidate = "https://" + candidate;
            }
            else
            {
                uri = null!;
                return false;
            }
        }

        if (Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) &&
            parsed.Scheme is "http" or "https" &&
            string.IsNullOrEmpty(parsed.UserInfo) &&
            IsYouTubeHost(parsed.Host))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static bool IsYouTubeHost(string host) =>
        host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".youtu.be", StringComparison.OrdinalIgnoreCase);

    private static bool IsReservedRouteUrl(Uri uri)
    {
        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 1 &&
               !segments[0].StartsWith('@') &&
               ReservedRoutes.Contains(segments[0]);
    }

    private static bool IsLikelyRawPlaylistId(string value)
    {
        if (value is "WL" or "LL" or "LM")
            return true;

        if (value.Length < 4)
            return false;

        foreach (var prefix in KnownPlaylistPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static ArgumentException Unrecognized(string target) =>
        new($"Could not recognize '{target}' as a YouTube video, playlist, post, channel, or existing file.");
}
