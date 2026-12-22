using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;

namespace YoutubeAPI.Models.ValueTypes;

/// <summary>
///     Represents an immutable YouTube post identifier.
/// </summary>
public readonly record struct PostId : IComparable<PostId>, IComparable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="PostId" /> struct with a post identifier or supported URL.
    /// </summary>
    /// <param name="value">The post identifier or supported YouTube post URL.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value" /> is not a valid post ID or supported URL.</exception>
    [JsonConstructor]
    public PostId(string value)
    {
        if (!TryParse(value, out var parsed))
            throw new ArgumentException($"'{value}' is not a valid YouTube post identifier or supported URL.",
                nameof(value));

        Value = parsed.Value;
    }

    private PostId(string value, bool validated)
    {
        _ = validated;
        Value = value;
    }

    /// <summary>
    ///     Gets the canonical post identifier string.
    /// </summary>
    public string Value => field ?? string.Empty;

    /// <summary>
    ///     Gets the canonical YouTube web URL for this post.
    /// </summary>
    public Uri ToUri() => new($"https://www.youtube.com/post/{Value}");

    /// <summary>
    ///     Parses a raw post ID string or supported YouTube URL into a <see cref="PostId" />.
    /// </summary>
    /// <param name="value">The post ID string or URL to parse.</param>
    /// <returns>A new <see cref="PostId" /> instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="value" /> is null.</exception>
    /// <exception cref="FormatException">Thrown when <paramref name="value" /> cannot be parsed as a post ID or supported URL.</exception>
    public static PostId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return !TryParse(value, out var result)
            ? throw new FormatException($"'{value}' is not a valid YouTube post identifier or supported URL.")
            : result;
    }

    /// <summary>
    ///     Tries to parse a raw post ID string or supported YouTube URL into a <see cref="PostId" />.
    /// </summary>
    /// <param name="value">The post ID string or URL to parse.</param>
    /// <param name="result">When this method returns, contains the parsed <see cref="PostId" /> if successful.</param>
    /// <returns><c>true</c> if parsing succeeded; otherwise, <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out PostId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();

        // 1. Try parsing as a supported YouTube URL
        if (YouTubeUrlParser.TryParseUri(trimmed, out var uri))
        {
            if (!TryExtractIdFromUri(uri, out var urlId))
                return false;

            result = new PostId(urlId, true);
            return true;
        }

        // Reject URL-like strings from non-YouTube hosts or unsupported schemes
        if (trimmed.Contains("://", StringComparison.Ordinal))
            return false;

        // 2. Try parsing as a raw post ID token
        if (!IsValidRawId(trimmed))
            return false;

        result = new PostId(trimmed, true);
        return true;
    }

    /// <summary>Parses a post identifier from a character span.</summary>
    public static PostId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s.ToString());

    /// <summary>Tries to parse a post identifier from a character span.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out PostId result) =>
        TryParse(s.ToString(), out result);

    private static bool TryExtractIdFromUri(Uri uri, [NotNullWhen(true)] out string? id)
    {
        id = null;

        if (uri.Host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".youtu.be", StringComparison.OrdinalIgnoreCase))
            return false;

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return false;

        // /post/{postId}
        if (segments[0].Equals("post", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsValidRawId(segments[1]))
                return false;

            id = segments[1];
            return true;
        }

        // Legacy /channel/{id}/community?lb={postId}, /@{handle}/community?lb={postId},
        // /c/{custom}/community?lb={postId}, /user/{user}/community?lb={postId}, /u/{user}/community?lb={postId}
        var isCommunityPath =
            (segments.Length == 2 &&
             segments[0].StartsWith('@') &&
             segments[0].Length >= 2 &&
             (segments[1].Equals("community", StringComparison.OrdinalIgnoreCase) ||
              segments[1].Equals("posts", StringComparison.OrdinalIgnoreCase))) ||
            (segments.Length == 3 &&
             (segments[0].Equals("channel", StringComparison.OrdinalIgnoreCase) ||
              segments[0].Equals("c", StringComparison.OrdinalIgnoreCase) ||
              segments[0].Equals("user", StringComparison.OrdinalIgnoreCase) ||
              segments[0].Equals("u", StringComparison.OrdinalIgnoreCase)) &&
             !string.IsNullOrWhiteSpace(segments[1]) &&
             (segments[2].Equals("community", StringComparison.OrdinalIgnoreCase) ||
              segments[2].Equals("posts", StringComparison.OrdinalIgnoreCase)));

        if (!isCommunityPath)
            return false;

        var queryParams = YouTubeUrlParser.ParseQueryString(uri.Query);
        if (!queryParams.TryGetValue("lb", out var lb) || !IsValidRawId(lb))
            return false;

        id = lb;
        return true;
    }

    private static bool IsValidRawId(string s)
    {
        if (s.Length is < 16 or > 64)
            return false;

        foreach (var c in s)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')
                return false;
        }

        return true;
    }

    /// <summary>Returns the canonical post identifier.</summary>
    public override string ToString() => Value;

    /// <summary>Compares this post identifier with another identifier.</summary>
    public int CompareTo(PostId other) => string.Compare(Value, other.Value, StringComparison.Ordinal);

    /// <summary>Compares this post identifier with another object.</summary>
    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        PostId other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(PostId)}", nameof(obj))
    };

    public static bool operator <(PostId left, PostId right) => left.CompareTo(right) < 0;
    public static bool operator <=(PostId left, PostId right) => left.CompareTo(right) <= 0;
    public static bool operator >(PostId left, PostId right) => left.CompareTo(right) > 0;
    public static bool operator >=(PostId left, PostId right) => left.CompareTo(right) >= 0;

    /// <summary>Implicitly converts a <see cref="PostId" /> to its string representation.</summary>
    public static implicit operator string(PostId id) => id.Value;

    /// <summary>Explicitly converts a string to a <see cref="PostId" />.</summary>
    public static explicit operator PostId(string value) => Parse(value);
}
