using YoutubeAPI.Models.Enums;

namespace YoutubeAPI.Models.Continuations;

/// <summary>
///     Represents an opaque continuation token for paginating live streams within a channel's Live tab.
/// </summary>
public sealed class ChannelLiveStreamsContinuation
{
    private const string RouteName = "channel_live_streams";

    internal ChannelLiveStreamsContinuation(string token, string? channel = null,
        ChannelVideoSort sort = ChannelVideoSort.Newest, string? trackingParams = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        Token = token;
        Channel = channel;
        Sort = sort;
        TrackingParams = trackingParams;
    }

    /// <summary>
    ///     Gets the underlying server continuation token.
    /// </summary>
    public string Token { get; }

    /// <summary>
    ///     Gets the channel reference associated with this continuation, if known.
    /// </summary>
    public string? Channel { get; }

    /// <summary>
    ///     Gets the sort order applied to the channel live stream listing.
    /// </summary>
    public ChannelVideoSort Sort { get; }

    /// <summary>
    ///     Gets the tracking parameter token, if available.
    /// </summary>
    public string? TrackingParams { get; }

    /// <summary>
    ///     Exports the continuation state into a durable, URL-safe base64 string.
    /// </summary>
    public string Export()
    {
        var envelope = new ContinuationEnvelope(
            ContinuationEnvelope.CurrentVersion,
            RouteName,
            Token,
            Channel,
            null,
            TrackingParams,
            Sort.ToString());

        return envelope.Encode();
    }

    /// <summary>
    ///     Imports and validates a previously exported channel live streams continuation string.
    /// </summary>
    public static ChannelLiveStreamsContinuation Import(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var envelope = ContinuationEnvelope.Decode(value);
        if (!string.Equals(envelope.Route, RouteName, StringComparison.Ordinal))
            throw new FormatException($"Invalid continuation route '{envelope.Route}'. Expected '{RouteName}'.");

        var sort = ChannelVideoSort.Newest;
        if (!string.IsNullOrEmpty(envelope.Extra) &&
            Enum.TryParse<ChannelVideoSort>(envelope.Extra, out var parsedSort))
        {
            sort = parsedSort;
        }

        return new ChannelLiveStreamsContinuation(envelope.Token, envelope.Target, sort, envelope.TrackingParams);
    }
}
