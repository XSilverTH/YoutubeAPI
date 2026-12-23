namespace YoutubeAPI.Models.Continuations;

/// <summary>
///     Represents an opaque continuation token for paginating sidebar suggestions for a video.
/// </summary>
public sealed class RelatedSuggestionsContinuation
{
    private const string RouteName = "video_related";

    internal RelatedSuggestionsContinuation(
        string token,
        string? videoId = null,
        string? filterTitle = null,
        string? trackingParams = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        Token = token;
        VideoId = videoId;
        FilterTitle = filterTitle;
        TrackingParams = trackingParams;
    }

    /// <summary>Gets the underlying server continuation token.</summary>
    public string Token { get; }

    /// <summary>Gets the source video identifier associated with this continuation, if known.</summary>
    public string? VideoId { get; }

    /// <summary>Gets the sidebar filter title associated with this continuation, if any.</summary>
    public string? FilterTitle { get; }

    /// <summary>Gets the tracking parameter token, if available.</summary>
    public string? TrackingParams { get; }

    /// <summary>Exports the continuation state into a durable, URL-safe base64 string.</summary>
    public string Export()
    {
        var envelope = new ContinuationEnvelope(
            ContinuationEnvelope.CurrentVersion,
            RouteName,
            Token,
            VideoId,
            null,
            TrackingParams,
            FilterTitle);

        return envelope.Encode();
    }

    /// <summary>Imports and validates a previously exported related-suggestions continuation string.</summary>
    public static RelatedSuggestionsContinuation Import(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var envelope = ContinuationEnvelope.Decode(value);
        return !string.Equals(envelope.Route, RouteName, StringComparison.Ordinal)
            ? throw new FormatException($"Invalid continuation route '{envelope.Route}'. Expected '{RouteName}'.")
            : new RelatedSuggestionsContinuation(envelope.Token, envelope.Target, envelope.Extra, envelope.TrackingParams);
    }
}
