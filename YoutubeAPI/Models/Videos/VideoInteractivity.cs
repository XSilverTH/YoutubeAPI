using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

/// <summary>Information cards and end screen supplied for a video by the current YouTube session.</summary>
public sealed record VideoInteractivity(VideoCards? Cards, VideoEndScreen? EndScreen)
{
    internal static VideoInteractivity Empty { get; } = new(null, null);
}

/// <summary>A playback interval measured from the beginning of the video. A missing bound is unknown.</summary>
public readonly record struct PlaybackWindow(TimeSpan? Start, TimeSpan? End)
{
    /// <summary>Returns whether the position lies in a known interval, including its start but excluding its end.</summary>
    public bool Contains(TimeSpan position) => Start is { } start && End is { } end && position >= start && position < end;
}

/// <summary>The information cards associated with a video, in response order.</summary>
public sealed record VideoCards(string? Header, bool? AllowTeaserDismiss, IReadOnlyList<VideoCard> Items)
{
    /// <summary>Enumerates cards with a cue active at the given playback position.</summary>
    public IEnumerable<VideoCard> GetActiveCards(TimeSpan position) => Items.Where(card => card.IsActiveAt(position));

    /// <summary>Enumerates cards with a teaser scheduled at the given playback position.</summary>
    public IEnumerable<VideoCard> GetScheduledTeasers(TimeSpan position) => Items.Where(card => card.IsTeaserScheduledAt(position));
}

/// <summary>An information card. Cards listed by YouTube without player timing have no cues.</summary>
public sealed record VideoCard
{
    public string? Id { get; init; }
    /// <summary>The optional feature designation supplied by YouTube.</summary>
    public string? Feature { get; init; }
    public string? Title { get; init; }
    public string? Message { get; init; }
    public string? Description { get; init; }
    public string? Metadata { get; init; }
    public string? Byline { get; init; }
    public string? DurationText { get; init; }
    public string? CallToAction { get; init; }
    public IReadOnlyList<Thumbnail> Thumbnails { get; init; } = [];
    public CardTeaser? Teaser { get; init; }
    public IReadOnlyList<CardCue> Cues { get; init; } = [];
    public InteractiveDestination? Destination { get; init; }

    /// <summary>Checks the supplied active cue windows, not access to the card through the player's card menu.</summary>
    public bool IsActiveAt(TimeSpan position) => Cues.Any(cue => cue.Availability.Contains(position));

    /// <summary>Checks the scheduled teaser independently of the active cue's end. A player can still suppress or dismiss a teaser.</summary>
    public bool IsTeaserScheduledAt(TimeSpan position) => Teaser is not null && Cues.Any(cue => cue.IsTeaserScheduledAt(position));
}

/// <summary>The short prompt shown to draw attention to a card.</summary>
public sealed record CardTeaser(string? Text, bool? IsProminent, IReadOnlyList<Thumbnail> Thumbnails);

/// <summary>A card's active cue, teaser duration and length of time to show the icon after the teaser.</summary>
public sealed record CardCue(PlaybackWindow Availability, TimeSpan? TeaserDuration, TimeSpan? IconAfterTeaser)
{
    internal bool IsTeaserScheduledAt(TimeSpan position) =>
        Availability.Start is { } start && TeaserDuration is { } duration && position >= start && position - start < duration;
}

/// <summary>A video's timed interactive end screen, distinct from the recommendations displayed after playback.</summary>
public sealed record VideoEndScreen(PlaybackWindow Window, IReadOnlyList<EndScreenElement> Elements)
{
    /// <summary>Enumerates the individually timed elements visible at the given position. Elements without a complete interval are not returned.</summary>
    public IEnumerable<EndScreenElement> GetActiveElements(TimeSpan position) => Elements.Where(element => element.Window.Contains(position));
}

/// <summary>The presentation of an end screen element, independent of whether it has a known destination.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EndScreenElementKind>))]
public enum EndScreenElementKind { Unknown, Video, Playlist, Channel, Link, Merchandise }

/// <summary>A positioned end screen element, with the display and navigation information supplied by YouTube.</summary>
public sealed record EndScreenElement
{
    public string? Id { get; init; }
    public EndScreenElementKind Kind { get; init; }
    /// <summary>The original style designation, also available for styles not yet recognized by the library.</summary>
    public string? Style { get; init; }
    public string? Title { get; init; }
    public string? Metadata { get; init; }
    public string? CallToAction { get; init; }
    public string? PlaylistLength { get; init; }
    public string? DurationText { get; init; }
    /// <summary>Whether the element offers subscription rather than only visiting a channel, if supplied.</summary>
    public bool? IsSubscribe { get; init; }
    public IReadOnlyList<Thumbnail> Thumbnails { get; init; } = [];
    public IReadOnlyList<Thumbnail> Icons { get; init; } = [];
    public EndScreenLayout Layout { get; init; }
    public PlaybackWindow Window { get; init; }
    public InteractiveDestination? Destination { get; init; }
}

/// <summary>End screen layout relative to the displayed video content, not the enclosing player or its letterboxing.</summary>
/// <param name="Left">Horizontal offset from the left edge as a fraction of the video width (0 to 1).</param>
/// <param name="Top">Vertical offset from the top edge as a fraction of the video height (0 to 1).</param>
/// <param name="Width">Element width as a fraction of the video width (0 to 1).</param>
/// <param name="Height">Element height as a fraction of the video height (0 to 1), when explicitly supplied.</param>
/// <param name="AspectRatio">Element width divided by element height, not a percentage or a video aspect ratio.</param>
public readonly record struct EndScreenLayout(double? Left, double? Top, double? Width, double? Height, double? AspectRatio)
{
    /// <summary>Gets bounds in video-relative pixels for a displayed video of the specified size, or <c>null</c> if layout is incomplete.</summary>
    public (double Left, double Top, double Width, double Height)? GetPixelBounds(double videoWidth, double videoHeight)
    {
        if (!double.IsFinite(videoWidth) || videoWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(videoWidth));
        if (!double.IsFinite(videoHeight) || videoHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(videoHeight));
        if (Left is not { } left || Top is not { } top || Width is not { } width)
            return null;
        var pixelWidth = width * videoWidth;
        double? pixelHeight = Height is { } height ? height * videoHeight : AspectRatio is > 0 ? pixelWidth / AspectRatio : null;
        return pixelHeight is { } value ? (left * videoWidth, top * videoHeight, pixelWidth, value) : null;
    }
}

/// <summary>A destination associated with a card or end screen element. Inspect its concrete type to navigate.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(VideoDestination), "video")]
[JsonDerivedType(typeof(PlaylistDestination), "playlist")]
[JsonDerivedType(typeof(ChannelDestination), "channel")]
[JsonDerivedType(typeof(ExternalLinkDestination), "link")]
[JsonDerivedType(typeof(RecommendedVideoDestination), "recommendedVideo")]
[JsonDerivedType(typeof(VideoCorrectionsDestination), "videoCorrections")]
[JsonDerivedType(typeof(UnknownDestination), "unknown")]
public abstract record InteractiveDestination
{
    private protected InteractiveDestination() { }

    /// <summary>The original navigation URL supplied by YouTube, if present. It can be a redirect.</summary>
    public Uri? Url { get; init; }

    [JsonIgnore]
    internal ModelState<YouTubeClient?> Owner { get; set; }
}

/// <summary>A link to a video, optionally at a supplied playback position.</summary>
public sealed record VideoDestination(VideoId Id, TimeSpan? Start = null) : InteractiveDestination
{
    /// <summary>Loads the linked video using the client that fetched the source video.</summary>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Videos.GetAsync(Id, cancellationToken);
}

/// <summary>A link to a playlist, optionally beginning with a specific video.</summary>
public sealed record PlaylistDestination(PlaylistId Id, VideoId? EntryVideoId = null, int? Index = null) : InteractiveDestination
{
    /// <summary>Loads the linked playlist using the client that fetched the source video.</summary>
    public Task<Playlist> GetPlaylistAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Playlists.GetAsync(Id, cancellationToken);
}

/// <summary>A link to a YouTube channel.</summary>
public sealed record ChannelDestination(ChannelId Id) : InteractiveDestination
{
    /// <summary>Loads the linked channel using the client that fetched the source video.</summary>
    public Task<Channel> GetChannelAsync(CancellationToken cancellationToken = default) =>
        Owner.RequireClient().Channels.GetAsync(ChannelReference.FromId(Id), cancellationToken);
}

/// <summary>A web link. The target is extracted from YouTube redirect URLs without visiting them.</summary>
public sealed record ExternalLinkDestination(Uri TargetUrl, bool? OpensInNewWindow = null) : InteractiveDestination;

/// <summary>How YouTube chooses an end screen video when it reports a dynamic selection policy.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VideoRecommendationKind>))]
public enum VideoRecommendationKind { BestForViewer, MostRecentUpload }

/// <summary>A dynamic end screen recommendation, with a selected video only if YouTube returned one.</summary>
public sealed record RecommendedVideoDestination(VideoRecommendationKind Selection, VideoId? SelectedVideoId = null) : InteractiveDestination
{
    /// <summary>Loads the dynamically selected video using the client that fetched the source video.</summary>
    /// <exception cref="InvalidOperationException">Thrown when YouTube did not supply a selected video ID or this instance is detached.</exception>
    public Task<Video> GetVideoAsync(CancellationToken cancellationToken = default) =>
        SelectedVideoId is { } id
            ? Owner.RequireClient().Videos.GetAsync(id, cancellationToken)
            : throw new InvalidOperationException("No selected video ID was supplied for this dynamic end screen recommendation.");
}

/// <summary>Opens the source video's corrections panel; this is not a link to another video.</summary>
public sealed record VideoCorrectionsDestination : InteractiveDestination;

/// <summary>A destination whose action is not recognized. Its display, timing, and any supplied URL remain available.</summary>
public sealed record UnknownDestination(string SourceKind) : InteractiveDestination;
