using System.Text.Json;
using System.Text.Json.Serialization;

namespace YoutubeAPI.Models.Continuations;

/// <summary>Represents an opaque continuation for a channel's featured channels.</summary>
public sealed class FeaturedChannelsContinuation
{
    private const string RouteName = "channel_featured_channels";

    internal sealed record Cursor(string Token, string? TrackingParams, string[]? PreviewIds = null, string? PanelTargetId = null);
    internal sealed record ExtraState(string[]? PreviewIds, Cursor[]? Remaining, string? PanelTargetId);

    internal FeaturedChannelsContinuation(string channel, IReadOnlyList<Cursor> cursors)
    {
        Channel = channel;
        Cursors = cursors;
    }

    internal IReadOnlyList<Cursor> Cursors { get; }

    /// <summary>Gets the channel ID associated with this continuation.</summary>
    public string Channel { get; }

    /// <summary>Gets the underlying server token for the next request.</summary>
    public string Token => Cursors[0].Token;

    /// <summary>Gets the tracking parameter token, if available.</summary>
    public string? TrackingParams => Cursors[0].TrackingParams;

    /// <summary>Exports the continuation as a durable, URL-safe string.</summary>
    public string Export()
    {
        var first = Cursors[0];
        var remaining = Cursors.Count > 1 ? Cursors.Skip(1).ToArray() : null;
        var extra = first.PreviewIds is not null || first.PanelTargetId is not null || remaining is not null
            ? JsonSerializer.Serialize(new ExtraState(first.PreviewIds, remaining, first.PanelTargetId), FeaturedChannelsContinuationJsonContext.Default.ExtraState)
            : null;
        return new ContinuationEnvelope(ContinuationEnvelope.CurrentVersion, RouteName, Token,
            Channel, TrackingParams: TrackingParams, Extra: extra).Encode();
    }

    /// <summary>Imports a previously exported featured channels continuation.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    /// <exception cref="FormatException">The value is malformed or belongs to a different route.</exception>
    public static FeaturedChannelsContinuation Import(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var envelope = ContinuationEnvelope.Decode(value);
        if (!string.Equals(envelope.Route, RouteName, StringComparison.Ordinal))
            throw new FormatException($"Invalid continuation route '{envelope.Route}'. Expected '{RouteName}'.");
        if (string.IsNullOrWhiteSpace(envelope.Target) || string.IsNullOrWhiteSpace(envelope.Token))
            throw new FormatException("Featured channels continuation is missing the channel ID or token.");

        ExtraState? extra = null;
        if (envelope.Extra is { } state)
        {
            try
            {
                extra = JsonSerializer.Deserialize(state, FeaturedChannelsContinuationJsonContext.Default.ExtraState);
            }
            catch (JsonException ex)
            {
                throw new FormatException("Malformed featured channels continuation state.", ex);
            }

            if (extra is null || extra.Remaining?.Any(cursor => string.IsNullOrWhiteSpace(cursor?.Token)) == true)
                throw new FormatException("Malformed featured channels continuation state.");
        }

        var first = new Cursor(envelope.Token, envelope.TrackingParams, extra?.PreviewIds, extra?.PanelTargetId);
        return new FeaturedChannelsContinuation(envelope.Target,
            extra?.Remaining is { } remaining ? [first, .. remaining] : [first]);
    }
}

[JsonSerializable(typeof(FeaturedChannelsContinuation.ExtraState))]
internal sealed partial class FeaturedChannelsContinuationJsonContext : JsonSerializerContext;
