using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Downloads;

/// <summary>A versioned archive of a video's interactive metadata and any downloaded images.</summary>
public sealed record VideoInteractiveArchive(int Version, VideoId VideoId, VideoInteractivity Interactivity,
    IReadOnlyList<InteractiveImageAsset> Images);

/// <summary>A downloaded image's source URL and slash-separated path relative to the archive directory.</summary>
public sealed record InteractiveImageAsset(Uri Url, string RelativePath);

/// <summary>Source-generated JSON metadata for interactive video metadata and archives.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    Converters = [typeof(VideoIdJsonConverter), typeof(PlaylistIdJsonConverter), typeof(ChannelIdJsonConverter)])]
[JsonSerializable(typeof(VideoInteractivity))]
[JsonSerializable(typeof(VideoInteractiveArchive))]
public sealed partial class VideoInteractivityJsonContext : JsonSerializerContext;

internal sealed class VideoIdJsonConverter : JsonConverter<VideoId>
{
    public override VideoId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => VideoId.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, VideoId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);
}
internal sealed class PlaylistIdJsonConverter : JsonConverter<PlaylistId>
{
    public override PlaylistId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => PlaylistId.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, PlaylistId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);
}
internal sealed class ChannelIdJsonConverter : JsonConverter<ChannelId>
{
    public override ChannelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ChannelId.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, ChannelId value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value);
}

internal static class VideoInteractiveArchiveWriter
{
    internal static async Task<VideoInteractiveArchive> WriteAsync(HttpClient client, VideoId id, VideoInteractivity interactivity,
        string directory, bool includeImages, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        token.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(directory);
        var metadataPath = Path.Combine(root, "interactivity.json");
        if (File.Exists(metadataPath)) throw new IOException($"Archive metadata already exists: {metadataPath}");
        var urls = includeImages ? GetImages(interactivity).Distinct().ToArray() : [];
        foreach (var url in urls) DownloadFiles.RequireImageUrl(url);

        // Stage transfers so failure or cancellation does not leave an incomplete archive behind.
        Directory.CreateDirectory(root);
        var stage = Directory.CreateDirectory(Path.Combine(root, ".interactivity-" + Guid.NewGuid().ToString("N")));
        var paths = new List<string>(urls.Length);
        var images = new List<InteractiveImageAsset>(urls.Length);
        try
        {
            for (var i = 0; i < urls.Length; i++)
            {
                var url = urls[i];
                var baseName = FormattableString.Invariant($"interactive-{id}-{i + 1}");
                var stagedPath = await DownloadFiles.DownloadImageAsync(client, url,
                    extension => Path.Combine(stage.FullName, baseName + "." + extension), token).ConfigureAwait(false);
                var fileName = Path.GetFileName(stagedPath);
                paths.Add(stagedPath);
                images.Add(new InteractiveImageAsset(url, "images/" + fileName));
            }
            var archive = new VideoInteractiveArchive(1, id, interactivity, images);
            var stagedMetadata = Path.Combine(stage.FullName, "interactivity.json");
            await using (var stream = File.Create(stagedMetadata))
                await JsonSerializer.SerializeAsync(stream, archive, VideoInteractivityJsonContext.Default.VideoInteractiveArchive, token).ConfigureAwait(false);

            var moved = 0;
            var imageDirectory = Path.Combine(root, "images");
            try
            {
                if (paths.Count > 0) Directory.CreateDirectory(imageDirectory);
                foreach (var path in paths)
                {
                    token.ThrowIfCancellationRequested();
                    File.Move(path, Path.Combine(imageDirectory, Path.GetFileName(path)));
                    moved++;
                }
                token.ThrowIfCancellationRequested();
                File.Move(stagedMetadata, metadataPath);
            }
            catch
            {
                for (var i = 0; i < moved; i++) File.Delete(Path.Combine(imageDirectory, Path.GetFileName(paths[i])));
                throw;
            }
            return archive;
        }
        finally { stage.Delete(recursive: true); }
    }

    private static IEnumerable<Uri> GetImages(VideoInteractivity interactivity)
    {
        if (interactivity.Cards is { } cards)
            foreach (var card in cards.Items)
            {
                foreach (var image in card.Thumbnails) yield return image.Url;
                if (card.Teaser is { } teaser)
                    foreach (var image in teaser.Thumbnails) yield return image.Url;
            }
        if (interactivity.EndScreen is { } screen)
            foreach (var element in screen.Elements)
            {
                foreach (var image in element.Thumbnails) yield return image.Url;
                foreach (var icon in element.Icons) yield return icon.Url;
            }
    }
}
