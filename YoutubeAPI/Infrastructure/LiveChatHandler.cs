using System.Runtime.CompilerServices;
using System.Text.Json;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Live;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Infrastructure;

internal sealed class LiveChatHandler(InnerTubeSession session)
{
    private const int MaxSeenIds = 2048;
    private static readonly TimeSpan DefaultMinPollInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan DefaultMaxPollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

    public async Task<LiveChatSession> ConnectAsync(
        VideoId videoId,
        LiveChatOptions? options,
        bool? expectReplay,
        CancellationToken cancellationToken)
    {
        session.ThrowIfDisposed();
        options ??= new LiveChatOptions();

        var bootstrap = await FetchBootstrapAsync(videoId, cancellationToken).ConfigureAwait(false);
        if (bootstrap is null)
            throw new ResourceUnavailableException($"Live chat is not available for video '{videoId}'.");

        if (expectReplay == true && !bootstrap.IsReplay)
            throw new ResourceUnavailableException($"Live chat replay is not available for video '{videoId}' (the broadcast may still be live).");

        var isReplay = expectReplay ?? bootstrap.IsReplay;
        // Always bootstrap with liveChatRenderer.continuations[0]: the viewSelector tokens in `next`
        // can be placeholder stubs lacking the broadcast ID until the first get_live_chat response.
        var continuation = bootstrap.InitialContinuation;

        // Perform the first poll so we get full mode-switch continuations, send params, and initial events.
        var firstPoll = await PollOnceAsync(continuation, isReplay, options.StartOffset, cancellationToken)
            .ConfigureAwait(false);

        var preferredSwitch = options.Mode == LiveChatMode.LiveChat
            ? firstPoll.LiveChatContinuation
            : null;
        if (!string.IsNullOrWhiteSpace(preferredSwitch) &&
            !string.Equals(continuation, preferredSwitch, StringComparison.Ordinal))
        {
            continuation = preferredSwitch;
            firstPoll = await PollOnceAsync(continuation, isReplay, options.StartOffset, cancellationToken)
                .ConfigureAwait(false);
        }

        var state = new ChatSessionState(videoId, options, isReplay, firstPoll);
        return new LiveChatSession(
            videoId,
            options.Mode,
            isReplay,
            canSendMessages: !isReplay && !string.IsNullOrWhiteSpace(state.SendMessageParams) && session.Options.Authentication is not null,
            ct => ReadFromStateAsync(state, ct),
            (msg, ct) => SendFromStateAsync(state, msg, ct));
    }

    public async IAsyncEnumerable<LiveChatEvent> StreamChatAsync(
        VideoId videoId,
        LiveChatOptions? options,
        bool? expectReplay,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var chatSession = await ConnectAsync(videoId, options, expectReplay, cancellationToken)
            .ConfigureAwait(false);

        await foreach (var evt in chatSession.ReadEventsAsync(cancellationToken).ConfigureAwait(false))
            yield return evt;
    }

    public async Task<LiveChatTextMessage?> SendMessageAsync(
        VideoId videoId,
        string message,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        session.EnsureAuthenticated();

        using var chatSession = await ConnectAsync(videoId, new LiveChatOptions { Mode = LiveChatMode.LiveChat }, expectReplay: false, cancellationToken)
            .ConfigureAwait(false);
        return await chatSession.SendMessageAsync(message, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LiveChatBootstrap?> FetchBootstrapAsync(VideoId videoId, CancellationToken cancellationToken)
    {
        using var doc = await session.PostInnerTubeAsync(
            "next",
            writer => writer.WriteString("videoId", videoId.Value),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return LiveChatParser.ParseBootstrapFromNext(doc.RootElement);
    }

    private async Task<LiveChatPollResult> PollOnceAsync(
        string continuation,
        bool isReplay,
        TimeSpan? seekOffset,
        CancellationToken cancellationToken)
    {
        var endpoint = isReplay ? "live_chat/get_live_chat_replay" : "live_chat/get_live_chat";
        using var doc = await session.PostInnerTubeAsync(
            endpoint,
            writer =>
            {
                writer.WriteString("continuation", continuation);
                if (isReplay && seekOffset is { } offset && offset > TimeSpan.Zero)
                {
                    writer.WriteStartObject("currentPlayerState");
                    writer.WriteString("playerOffsetMs", ((long)offset.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
                    writer.WriteEndObject();
                }
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return LiveChatParser.ParsePollResponse(doc.RootElement, isReplay);
    }

    private async IAsyncEnumerable<LiveChatEvent> ReadFromStateAsync(
        ChatSessionState state,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var seenOrder = new Queue<string>();
        var minInterval = state.Options.MinPollInterval ?? DefaultMinPollInterval;
        var maxInterval = state.Options.MaxPollInterval ?? DefaultMaxPollInterval;

        var current = state.ConsumeInitialPoll();
        var nextContinuation = current?.NextContinuation ?? state.NextContinuation;
        var nextTimeout = current?.Timeout;
        var isReplay = state.IsReplay;

        if (current is not null)
        {
            foreach (var evt in FilterAndDeduplicate(current.Events, state.Options, seenIds, seenOrder))
                yield return evt;
        }

        while (!string.IsNullOrWhiteSpace(nextContinuation))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!isReplay)
            {
                var delay = ClampDelay(nextTimeout ?? DefaultPollInterval, minInterval, maxInterval);
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, session.Options.TimeProvider, cancellationToken).ConfigureAwait(false);
            }

            LiveChatPollResult poll;
            try
            {
                poll = await PollOnceAsync(nextContinuation, isReplay, seekOffset: null, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (YouTubeException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new YouTubeRequestException(
                    $"Failed to poll live chat for '{state.VideoId}': {InnerTubeSession.Sanitize(ex.Message)}",
                    isReplay ? "live_chat.replay" : "live_chat.poll", null, ex);
            }

            if (!string.IsNullOrWhiteSpace(poll.SendMessageParams))
                state.SendMessageParams = poll.SendMessageParams;

            foreach (var evt in FilterAndDeduplicate(poll.Events, state.Options, seenIds, seenOrder))
                yield return evt;

            // Avoid infinite loop if replay returns the exact same continuation with no events.
            if (isReplay && string.Equals(poll.NextContinuation, nextContinuation, StringComparison.Ordinal) &&
                poll.Events.Count == 0)
            {
                break;
            }

            nextContinuation = poll.NextContinuation;
            state.NextContinuation = nextContinuation;
            nextTimeout = poll.Timeout;
        }
    }

    private async Task<LiveChatTextMessage?> SendFromStateAsync(
        ChatSessionState state,
        string message,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        session.EnsureAuthenticated();

        if (state.IsReplay)
            throw new ResourceUnavailableException($"Cannot send live chat messages to completed live stream '{state.VideoId}'.");

        var sendParams = state.SendMessageParams
            ?? throw new PermissionDeniedException(
                $"Cannot send live chat messages for video '{state.VideoId}'. Live chat may be disabled, restricted to subscribers/members, or require re-authentication.");

        var clientMessageId = Guid.NewGuid().ToString("N");
        using var doc = await session.PostInnerTubeAsync(
            "live_chat/send_message",
            writer =>
            {
                writer.WriteString("params", sendParams);
                writer.WriteString("clientMessageId", clientMessageId);
                writer.WriteStartObject("richMessage");
                writer.WriteStartArray("textSegments");
                writer.WriteStartObject();
                writer.WriteString("text", message);
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteEndObject();
            },
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return LiveChatParser.ParseSendMessageResponse(doc.RootElement);
    }

    private static IEnumerable<LiveChatEvent> FilterAndDeduplicate(
        IReadOnlyList<LiveChatEvent> events,
        LiveChatOptions options,
        HashSet<string> seenIds,
        Queue<string> seenOrder)
    {
        foreach (var evt in events)
        {
            if (!options.IncludeModerationEvents &&
                evt is LiveChatMessageDeleted or LiveChatAuthorMessagesDeleted)
            {
                continue;
            }

            if (!options.IncludeSystemNotices && evt is LiveChatSystemNotice)
                continue;

            if (!string.IsNullOrWhiteSpace(evt.Id) &&
                evt is LiveChatTextMessage or LiveChatSuperChat or LiveChatSuperSticker or LiveChatMembership or LiveChatGiftMembership)
            {
                if (!seenIds.Add(evt.Id))
                    continue;
                seenOrder.Enqueue(evt.Id);
                while (seenOrder.Count > MaxSeenIds)
                    seenIds.Remove(seenOrder.Dequeue());
            }

            yield return evt;
        }
    }

    private static TimeSpan ClampDelay(TimeSpan value, TimeSpan min, TimeSpan max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    private sealed class ChatSessionState(
        VideoId videoId,
        LiveChatOptions options,
        bool isReplay,
        LiveChatPollResult initialPoll)
    {
        private LiveChatPollResult? _initialPoll = initialPoll;

        public VideoId VideoId { get; } = videoId;
        public LiveChatOptions Options { get; } = options;
        public bool IsReplay { get; } = isReplay;
        public string? NextContinuation { get; set; } = initialPoll.NextContinuation;
        public string? SendMessageParams { get; set; } = initialPoll.SendMessageParams;

        public LiveChatPollResult? ConsumeInitialPoll()
        {
            var poll = _initialPoll;
            _initialPoll = null;
            return poll;
        }
    }
}
