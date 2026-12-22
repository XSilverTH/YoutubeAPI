using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Downloads;

internal static partial class DownloadFiles
{
    private const int ComponentByteLimit = 180;
    private const string TitleToken = "%(title)s";
    private const string IdToken = "%(id)s";
    private const string ExtensionToken = "%(ext)s";

    internal static string GetOutputPath(string directory, string template, string title, VideoId videoId, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);

        var safeTitle = SanitizeComponent(title);
        var safeId = SanitizeComponent(videoId.ToString());
        var safeExtension = SanitizeExtension(extension);
        var builder = new StringBuilder(template.Length);
        for (var index = 0; index < template.Length;)
        {
            if (template.AsSpan(index).StartsWith(TitleToken, StringComparison.Ordinal))
            {
                builder.Append(safeTitle);
                index += TitleToken.Length;
            }
            else if (template.AsSpan(index).StartsWith(IdToken, StringComparison.Ordinal))
            {
                builder.Append(safeId);
                index += IdToken.Length;
            }
            else if (template.AsSpan(index).StartsWith(ExtensionToken, StringComparison.Ordinal))
            {
                builder.Append(safeExtension);
                index += ExtensionToken.Length;
            }
            else
            {
                builder.Append(template[index++]);
            }
        }

        var name = builder.ToString();
        if (!Path.HasExtension(name)) name += "." + safeExtension;
        var root = Path.GetFullPath(directory);
        return Path.GetFullPath(Path.IsPathRooted(name) ? name : Path.Combine(root, name));
    }

    internal static string SanitizeComponent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "video";
        var builder = new StringBuilder(Math.Min(value.Length, ComponentByteLimit));
        var byteCount = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var text = rune.ToString();
            var replacement = Rune.IsControl(rune) || rune.Value is '/' or '\\' or '<' or '>' or ':' or '"' or '|' or '?' or '*' ? "_" : text;
            var bytes = Encoding.UTF8.GetByteCount(replacement);
            if (byteCount + bytes > ComponentByteLimit) break;
            builder.Append(replacement);
            byteCount += bytes;
        }
        var result = builder.ToString().Trim().TrimEnd('.', ' ');
        if (result.Length == 0 || result is "." or "..") return "video";
        if (IsReservedWindowsComponent(result)) result = "_" + result;
        return result;
    }

    private static bool IsReservedWindowsComponent(string component)
    {
        var stem = component.Split('.', 2)[0];
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9');
    }

    private static string SanitizeExtension(string? extension)
    {
        var cleaned = SanitizeComponent(extension?.TrimStart('.'));
        return cleaned.All(char.IsAsciiLetterOrDigit) ? cleaned.ToLowerInvariant() : "bin";
    }

    internal static async Task DownloadArtifactAsync(HttpClient client, Uri uri, string path, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await source.CopyToAsync(destination, token).ConfigureAwait(false);
        await destination.FlushAsync(token).ConfigureAwait(false);
    }

    internal static void RequireImageUrl(Uri uri)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Image URLs must use HTTP or HTTPS.", nameof(uri));
    }

    internal static async Task<string> DownloadImageAsync(HttpClient client, Uri uri, Func<string, string> getPath, CancellationToken token)
    {
        RequireImageUrl(uri);
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var path = getPath(ThumbnailExtension(response.Content.Headers.ContentType?.MediaType, uri));
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await source.CopyToAsync(destination, token).ConfigureAwait(false);
        await destination.FlushAsync(token).ConfigureAwait(false);
        return path;
    }

    internal static string ThumbnailExtension(string? contentType, Uri uri) => contentType?.Split(';', 2)[0].Trim().ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => "jpg", "image/png" => "png", "image/webp" => "webp", "image/gif" => "gif", "image/avif" => "avif",
        _ => Path.GetExtension(uri.AbsolutePath).TrimStart('.').ToLowerInvariant() is { Length: > 0 } ext && ext.All(char.IsAsciiLetterOrDigit) ? ext : "jpg"
    };

    internal static async Task WriteResumeMetadataAsync(string metadataPath, ResumeMetadata metadata, CancellationToken token)
    {
        var tempPath = metadataPath + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, metadata, ResumeMetadataContext.Default.ResumeMetadata, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            File.Move(tempPath, metadataPath, true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    internal sealed record StreamFingerprint(int Itag, string? AudioLanguage, long? ContentLength, string? Codecs);
    internal sealed record ResumeMetadata(string VideoId, StreamFingerprint[] Streams);

    [JsonSerializable(typeof(ResumeMetadata))]
    internal partial class ResumeMetadataContext : JsonSerializerContext { }
}

