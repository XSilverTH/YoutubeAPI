using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Downloads;

internal static partial class LiveChatArchive
{
    public static async Task<long> WriteNdjsonAsync(
        IAsyncEnumerable<LiveChatEvent> events,
        string path,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var count = 0L;
        await using var stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true);

        await foreach (var evt in events.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            var json = JsonSerializer.Serialize(evt, LiveChatArchiveJsonContext.Default.LiveChatEvent);
            await writer.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
            count++;
            if (count % 25 == 0)
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        return count;
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters =
        [
            typeof(ChannelIdStringConverter),
            typeof(VideoIdStringConverter)
        ])]
    [JsonSerializable(typeof(LiveChatEvent))]
    [JsonSerializable(typeof(LiveChatTextMessage))]
    [JsonSerializable(typeof(LiveChatSuperChat))]
    [JsonSerializable(typeof(LiveChatSuperSticker))]
    [JsonSerializable(typeof(LiveChatMembership))]
    [JsonSerializable(typeof(LiveChatGiftMembership))]
    [JsonSerializable(typeof(LiveChatPinnedMessage))]
    [JsonSerializable(typeof(LiveChatBannerRemoved))]
    [JsonSerializable(typeof(LiveChatMessageDeleted))]
    [JsonSerializable(typeof(LiveChatAuthorMessagesDeleted))]
    [JsonSerializable(typeof(LiveChatModeChanged))]
    [JsonSerializable(typeof(LiveChatPollUpdate))]
    [JsonSerializable(typeof(LiveChatPollClosed))]
    [JsonSerializable(typeof(LiveChatSystemNotice))]
    [JsonSerializable(typeof(LiveChatAuthor))]
    [JsonSerializable(typeof(LiveChatBadge))]
    [JsonSerializable(typeof(LiveChatEmoji))]
    [JsonSerializable(typeof(LiveChatMessageRun))]
    [JsonSerializable(typeof(LiveChatColors))]
    [JsonSerializable(typeof(LiveChatPollChoice))]
    [JsonSerializable(typeof(Thumbnail))]
    internal sealed partial class LiveChatArchiveJsonContext : JsonSerializerContext;

    private sealed class ChannelIdStringConverter : JsonConverter<ChannelId>
    {
        public override ChannelId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            ChannelId.Parse(reader.GetString() ?? string.Empty);

        public override void Write(Utf8JsonWriter writer, ChannelId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }

    private sealed class VideoIdStringConverter : JsonConverter<VideoId>
    {
        public override VideoId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            VideoId.Parse(reader.GetString() ?? string.Empty);

        public override void Write(Utf8JsonWriter writer, VideoId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }
}
