using System.CommandLine;
using System.Globalization;
using System.Text.Json;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;
using static YoutubeAPI.Cli.Commands.CommandRuntime;

namespace YoutubeAPI.Cli.Commands;

internal static class LiveCommands
{
    internal static Command Build(OptionDefinitions defs)
    {
        var live = new Command("live", "Live broadcast status, streams, real-time updates, live chat, and chat replay.");
        live.Subcommands.Add(BuildStatus(defs));
        live.Subcommands.Add(BuildStreams(defs));
        live.Subcommands.Add(BuildChat(defs));
        live.Subcommands.Add(BuildChatSend(defs));
        live.Subcommands.Add(BuildUpdates(defs));
        live.Subcommands.Add(BuildWait(defs));
        return live;
    }

    private static Command BuildStatus(OptionDefinitions defs)
    {
        var command = new Command("status", "Check the current status, schedule, and viewer count of a live broadcast.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var status = await client.Live.GetStatusAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, status, CliJsonContext.Default.LiveStatusSnapshot,
                TableFormatter.RenderLiveStatus);
            return 0;
        });
        return command;
    }

    private static Command BuildStreams(OptionDefinitions defs)
    {
        var command = new Command("streams", "Show parsed HLS and MPEG-DASH live stream variants.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        command.Arguments.Add(videoArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            using var client = CreateClient(options);
            var manifest = await client.Live.GetStreamManifestAsync(id, ct);
            OutputFormatter.ExecuteSingle(options, manifest, CliJsonContext.Default.LiveStreamManifest,
                TableFormatter.RenderLiveStreamManifest);
            return 0;
        });
        return command;
    }

    private static Command BuildChat(OptionDefinitions defs)
    {
        var command = new Command("chat", "Stream live chat or live chat replay messages.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var modeOpt = new Option<string>("--mode") { DefaultValueFactory = _ => "top", Description = "Chat view mode: top or all." };
        var replayOpt = new Option<bool>("--replay") { Description = "Read live chat replay for a completed live stream." };
        var fromOpt = new Option<string?>("--from") { Description = "Replay start timestamp (seconds, mm:ss, or hh:mm:ss)." };
        var limitOpt = new Option<int?>("--limit") { Description = "Maximum number of events to emit before stopping." };
        var saveOpt = new Option<string?>("--save") { Description = "Archive chat events to an NDJSON file at this path." };
        command.Arguments.Add(videoArg);
        command.Options.Add(modeOpt);
        command.Options.Add(replayOpt);
        command.Options.Add(fromOpt);
        command.Options.Add(limitOpt);
        command.Options.Add(saveOpt);

        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var mode = ParseChatMode(parse.GetValue(modeOpt) ?? "top");
            var isReplay = parse.GetValue(replayOpt);
            var fromRaw = parse.GetValue(fromOpt);
            TimeSpan? startOffset = fromRaw is null ? null : VideoCommands.ParseHeatmapTimestamp(fromRaw);
            var limit = parse.GetValue(limitOpt);
            if (limit is <= 0) throw new ArgumentException("--limit must be positive.");
            var savePath = parse.GetValue(saveOpt);

            var chatOptions = new LiveChatOptions
            {
                Mode = mode,
                StartOffset = startOffset
            };

            using var client = CreateClient(options);

            if (!string.IsNullOrWhiteSpace(savePath))
            {
                var writtenPath = await client.Downloads.ArchiveLiveChatAsync(id, savePath, chatOptions, ct);
                var result = new LiveChatArchiveResult(id, writtenPath);
                OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.LiveChatArchiveResult,
                    (r, w) => w.WriteLine($"Archived live chat for {r.VideoId.Value} to {r.Path}"));
                return 0;
            }

            IAsyncEnumerable<LiveChatEvent> stream;
            if (isReplay || startOffset.HasValue)
            {
                stream = client.Live.GetChatReplayAsync(id, chatOptions, ct);
            }
            else
            {
                var session = await client.Live.ConnectChatAsync(id, chatOptions, ct);
                stream = ReadAndDisposeAsync(session, ct);
            }

            if (options.Format == "json")
            {
                var list = new List<LiveChatEvent>();
                await foreach (var evt in stream.WithCancellation(ct))
                {
                    list.Add(evt);
                    if (limit.HasValue && list.Count >= limit.Value)
                        break;
                }
                OutputFormatter.ExecuteList(options, list, CliJsonContext.Default.IReadOnlyListLiveChatEvent,
                    CliJsonContext.Default.LiveChatEvent, (items, writer) =>
                    {
                        foreach (var item in items) TableFormatter.RenderLiveChatEvent(item, writer);
                    });
            }
            else
            {
                var emitted = 0;
                await foreach (var evt in stream.WithCancellation(ct))
                {
                    if (options.Format == "ndjson")
                    {
                        Console.Out.WriteLine(JsonSerializer.Serialize(evt, CliJsonContext.Default.LiveChatEvent));
                    }
                    else
                    {
                        TableFormatter.RenderLiveChatEvent(evt, Console.Out);
                    }
                    await Console.Out.FlushAsync(ct);
                    emitted++;
                    if (limit.HasValue && emitted >= limit.Value)
                        break;
                }
            }

            return 0;
        });

        return command;
    }

    private static Command BuildChatSend(OptionDefinitions defs)
    {
        var command = new Command("chat-send", "Send a text message into an active live chat (requires authentication).");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var textArg = new Argument<string>("message") { Description = "Chat message text to send." };
        command.Arguments.Add(videoArg);
        command.Arguments.Add(textArg);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var text = parse.GetValue(textArg);
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Chat message cannot be empty.");
            using var client = CreateClient(options);
            var sent = await client.Live.SendChatMessageAsync(id, text, ct);
            var result = new LiveChatSendResult(true, id, sent);
            OutputFormatter.ExecuteSingle(options, result, CliJsonContext.Default.LiveChatSendResult,
                (r, w) => w.WriteLine($"✓ Sent chat message to {r.VideoId.Value}{(r.Message?.Id is { } mid ? $" ({mid})" : "")}."));
            return 0;
        });
        return command;
    }

    private static Command BuildUpdates(OptionDefinitions defs)
    {
        var command = new Command("updates", "Watch real-time viewer count, like count, and title updates for a live stream.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var limitOpt = new Option<int?>("--limit") { Description = "Maximum number of updates to emit before stopping." };
        command.Arguments.Add(videoArg);
        command.Options.Add(limitOpt);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var limit = parse.GetValue(limitOpt);
            if (limit is <= 0) throw new ArgumentException("--limit must be positive.");
            using var client = CreateClient(options);

            if (options.Format == "json")
            {
                var list = new List<LiveMetadataUpdate>();
                await foreach (var update in client.Live.WatchMetadataUpdatesAsync(id, ct))
                {
                    list.Add(update);
                    if (limit.HasValue && list.Count >= limit.Value)
                        break;
                }
                OutputFormatter.ExecuteList(options, list, CliJsonContext.Default.IReadOnlyListLiveMetadataUpdate,
                    CliJsonContext.Default.LiveMetadataUpdate, (items, writer) =>
                    {
                        foreach (var item in items) TableFormatter.RenderLiveMetadataUpdate(item, writer);
                    });
            }
            else
            {
                var emitted = 0;
                await foreach (var update in client.Live.WatchMetadataUpdatesAsync(id, ct))
                {
                    if (options.Format == "ndjson")
                        Console.Out.WriteLine(JsonSerializer.Serialize(update, CliJsonContext.Default.LiveMetadataUpdate));
                    else
                        TableFormatter.RenderLiveMetadataUpdate(update, Console.Out);
                    await Console.Out.FlushAsync(ct);
                    emitted++;
                    if (limit.HasValue && emitted >= limit.Value)
                        break;
                }
            }
            return 0;
        });
        return command;
    }

    private static Command BuildWait(OptionDefinitions defs)
    {
        var command = new Command("wait", "Wait for an upcoming live stream or premiere to start.");
        var videoArg = new Argument<string>("video") { Description = "Video ID or URL." };
        var timeoutOpt = new Option<string?>("--timeout") { Description = "Maximum time to wait (e.g. 30m, 1h, 00:15:00)." };
        command.Arguments.Add(videoArg);
        command.Options.Add(timeoutOpt);
        SetNetworkAction(command, defs, async (parse, options, ct) =>
        {
            var id = VideoId.Parse(parse.GetValue(videoArg)!);
            var timeoutRaw = parse.GetValue(timeoutOpt);
            TimeSpan? timeout = timeoutRaw is null ? null : ParseDuration(timeoutRaw, "--timeout");
            using var client = CreateClient(options);
            var status = await client.Live.WaitUntilLiveAsync(id, new WaitUntilLiveOptions { Timeout = timeout }, ct);
            OutputFormatter.ExecuteSingle(options, status, CliJsonContext.Default.LiveStatusSnapshot,
                TableFormatter.RenderLiveStatus);
            return 0;
        });
        return command;
    }

    internal static LiveChatMode ParseChatMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "top" or "topchat" or "top-chat" => LiveChatMode.TopChat,
        "all" or "live" or "livechat" or "live-chat" => LiveChatMode.LiveChat,
        _ => throw new ArgumentException($"Invalid chat mode '{value}'. Valid values: top, all.")
    };

    internal static TimeSpan ParseDuration(string value, string optionName)
    {
        var trimmed = value.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new ArgumentException($"{optionName} cannot be empty.");

        if (trimmed.Contains(':'))
        {
            var ts = VideoCommands.ParseHeatmapTimestamp(trimmed);
            if (ts <= TimeSpan.Zero)
                throw new ArgumentException($"{optionName} must be positive.");
            return ts;
        }

        var unit = trimmed[^1];
        if (unit is 's' or 'S' or 'm' or 'M' or 'h' or 'H')
        {
            if (double.TryParse(trimmed[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount > 0)
            {
                return unit switch
                {
                    's' or 'S' => TimeSpan.FromSeconds(amount),
                    'm' or 'M' => TimeSpan.FromMinutes(amount),
                    _ => TimeSpan.FromHours(amount)
                };
            }
        }
        else if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        throw new ArgumentException($"{optionName} must be a positive duration such as 30s, 5m, 1h, or 00:10:00.");
    }

    private static async IAsyncEnumerable<LiveChatEvent> ReadAndDisposeAsync(
        LiveChatSession session,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using (session)
        {
            await foreach (var evt in session.ReadEventsAsync(ct))
                yield return evt;
        }
    }
}
