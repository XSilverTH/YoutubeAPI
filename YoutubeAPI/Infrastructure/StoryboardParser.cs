using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Infrastructure;

internal static class StoryboardParser
{
    private static readonly Uri ImageOrigin = new("https://i.ytimg.com/");

    internal static StoryboardManifest Parse(VideoId id, JsonElement root, StoryboardAssets assets)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new YouTubeProtocolException("The player response was not a JSON object.");
        var duration = ParseDuration(root);
        var storyboards = Property(root, "storyboards");
        if (storyboards.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return new StoryboardManifest(id, duration, [], null, assets);
        if (storyboards.ValueKind != JsonValueKind.Object)
            throw new YouTubeProtocolException("The player storyboards response was not a JSON object.");

        var levels = Property(storyboards, "playerStoryboardSpecRenderer") is { ValueKind: not JsonValueKind.Undefined } vod
            ? ParseLevels(id, StringProperty(vod, "spec"), duration, assets) : [];
        var live = Property(storyboards, "playerLiveStoryboardSpecRenderer") is { ValueKind: not JsonValueKind.Undefined } livestream
            ? ParseLive(id, StringProperty(livestream, "spec"), assets) : null;
        return new StoryboardManifest(id, duration, levels, live, assets);
    }

    private static Storyboard[] ParseLevels(VideoId id, string? spec, TimeSpan? duration, StoryboardAssets assets)
    {
        var parts = spec?.Split('|');
        if (parts is not { Length: > 1 } || !TryImageUrl(parts[0], out var baseUrl))
            throw new YouTubeProtocolException("The player storyboard specification has no valid sheet template.");

        var template = baseUrl.AbsoluteUri;
        var pathEnd = template.IndexOf('?');
        if (pathEnd < 0) pathEnd = template.Length;
        var expiresAt = ParseExpiry(baseUrl);
        var levels = new List<Storyboard>(parts.Length - 1);
        for (var i = 1; i < parts.Length; i++)
        {
            var level = i - 1;
            var fields = parts[i].Split('#');
            if (fields.Length != 8 ||
                !TryGrid(fields[0], fields[1], fields[3], fields[4], out var width, out var height, out var columns, out var rows) ||
                !Positive(fields[2], out var frames) || !Number(fields[5], out var interval) ||
                (long)interval * TimeSpan.TicksPerMillisecond > TimeSpan.MaxValue.Ticks / Math.Max(1, frames - 1) ||
                !ValidName(fields[6]) || string.IsNullOrEmpty(fields[7]))
                continue;

            var path = template[..pathEnd].Replace("$L", level.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("$N", fields[6], StringComparison.Ordinal);
            if (frames > columns * rows && !path.Contains("$M", StringComparison.Ordinal))
                continue;
            var query = WithSignature(template.AsSpan(pathEnd), fields[7]);
            var levelTemplate = path + query;
            levels.Add(new Storyboard(id, level, width, height, frames, columns, rows, interval, duration, levelTemplate, expiresAt, assets));
        }

        if (levels.Count == 0)
            throw new YouTubeProtocolException("The player storyboard specification has no valid levels.");
        return levels.ToArray();
    }

    private static LiveStoryboard ParseLive(VideoId id, string? spec, StoryboardAssets assets)
    {
        var fields = spec?.Split('#');
        if (fields is not { Length: 5 } || !TryImageUrl(fields[0], out var url) ||
            !TryGrid(fields[1], fields[2], fields[3], fields[4], out var width, out var height, out var columns, out var rows))
            throw new YouTubeProtocolException("The live player storyboard specification is malformed.");
        return new LiveStoryboard(url.AbsoluteUri, width, height, columns, rows)
        {
            Assets = assets,
            VideoId = id
        };
    }

    private static string WithSignature(ReadOnlySpan<char> query, string signature)
    {
        var escaped = Uri.EscapeDataString(signature).Replace("%24", "$", StringComparison.Ordinal);
        var parameters = query.IsEmpty ? query : query[1..];
        var result = new System.Text.StringBuilder("?");
        foreach (var range in parameters.Split('&'))
        {
            var parameter = parameters[range];
            var equals = parameter.IndexOf('=');
            if (parameter.IsEmpty || (equals >= 0 && parameter[..equals].SequenceEqual("sigh"))) continue;
            result.Append(parameter).Append('&');
        }
        return result.Append("sigh=").Append(escaped).ToString();
    }

    private static DateTimeOffset? ParseExpiry(Uri url)
    {
        var query = url.Query.AsSpan();
        if (query.IsEmpty) return null;
        query = query[1..];
        foreach (var range in query.Split('&'))
        {
            var parameter = query[range];
            if (parameter.StartsWith("expire=", StringComparison.Ordinal) &&
                long.TryParse(parameter[7..], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) &&
                seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        return null;
    }

    private static bool TryImageUrl(string value, out Uri url)
    {
        if (!string.IsNullOrWhiteSpace(value) && Uri.TryCreate(ImageOrigin, value, out var result) &&
            result.Scheme == Uri.UriSchemeHttps && result.IsDefaultPort && result.UserInfo.Length == 0 && result.Fragment.Length == 0 &&
            (result.Host.Equals("ytimg.com", StringComparison.OrdinalIgnoreCase) || result.Host.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase)))
        {
            url = result;
            return true;
        }
        url = null!;
        return false;
    }

    private static bool ValidName(string value) => value.Length > 0 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '$');

    private static bool TryGrid(string width, string height, string columns, string rows,
        out int w, out int h, out int c, out int r)
    {
        w = h = c = r = 0;
        return Positive(width, out w) && Positive(height, out h) && Positive(columns, out c) && Positive(rows, out r) &&
            (long)c * r <= int.MaxValue && (long)w * c <= int.MaxValue && (long)h * r <= int.MaxValue;
    }

    private static bool Number(string value, out int number) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    private static bool Positive(string value, out int number) => Number(value, out number) && number > 0;

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static string? StringProperty(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } property ? property.GetString() : null;

    private static TimeSpan? ParseDuration(JsonElement root)
    {
        var value = Property(Property(root, "videoDetails"), "lengthSeconds");
        long seconds = 0;
        var parsed = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out seconds),
            JsonValueKind.String => long.TryParse(value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds),
            _ => false
        };
        return parsed && seconds > 0 && seconds <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond
            ? TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond) : null;
    }
}
