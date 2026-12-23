using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace YoutubeAPI.Models.ValueTypes;

/// <summary>
///     Represents an immutable unique identifier for a YouTube notification.
/// </summary>
public readonly record struct NotificationId : IComparable<NotificationId>, IComparable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="NotificationId" /> struct.
    /// </summary>
    /// <param name="value">The notification identifier string.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value" /> is null or whitespace.</exception>
    [JsonConstructor]
    public NotificationId(string value)
    {
        if (!TryParse(value, out var parsed))
            throw new ArgumentException("Notification identifier cannot be empty or whitespace.", nameof(value));

        Value = parsed.Value;
    }

    private NotificationId(string value, bool validated)
    {
        _ = validated;
        Value = value;
    }

    /// <summary>
    ///     Gets the canonical notification identifier string.
    /// </summary>
    public string Value => field ?? string.Empty;

    /// <summary>
    ///     Parses a notification identifier string into a <see cref="NotificationId" />.
    /// </summary>
    /// <param name="value">The notification identifier string.</param>
    /// <returns>A new <see cref="NotificationId" /> instance.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="value" /> is null.</exception>
    /// <exception cref="FormatException">Thrown when <paramref name="value" /> is empty or whitespace.</exception>
    public static NotificationId Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return !TryParse(value, out var result)
            ? throw new FormatException("Notification identifier cannot be empty or whitespace.")
            : result;
    }

    /// <summary>
    ///     Tries to parse a notification identifier string into a <see cref="NotificationId" />.
    /// </summary>
    /// <param name="value">The notification identifier string.</param>
    /// <param name="result">When this method returns, contains the parsed <see cref="NotificationId" /> if successful.</param>
    /// <returns><c>true</c> if parsing succeeded; otherwise, <c>false</c>.</returns>
    public static bool TryParse([NotNullWhen(true)] string? value, out NotificationId result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        result = new NotificationId(trimmed, true);
        return true;
    }

    /// <summary>Parses a notification identifier from a character span.</summary>
    public static NotificationId Parse(ReadOnlySpan<char> s, IFormatProvider? provider) => Parse(s.ToString());

    /// <summary>Tries to parse a notification identifier from a character span.</summary>
    public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, out NotificationId result) =>
        TryParse(s.ToString(), out result);

    /// <summary>Returns the canonical notification identifier.</summary>
    public override string ToString() => Value;

    /// <summary>Compares this notification identifier with another identifier.</summary>
    public int CompareTo(NotificationId other) => string.Compare(Value, other.Value, StringComparison.Ordinal);

    /// <summary>Compares this notification identifier with another object.</summary>
    public int CompareTo(object? obj) => obj switch
    {
        null => 1,
        NotificationId other => CompareTo(other),
        _ => throw new ArgumentException($"Object must be of type {nameof(NotificationId)}", nameof(obj))
    };

    public static bool operator <(NotificationId left, NotificationId right) => left.CompareTo(right) < 0;
    public static bool operator <=(NotificationId left, NotificationId right) => left.CompareTo(right) <= 0;
    public static bool operator >(NotificationId left, NotificationId right) => left.CompareTo(right) > 0;
    public static bool operator >=(NotificationId left, NotificationId right) => left.CompareTo(right) >= 0;

    /// <summary>Implicitly converts a <see cref="NotificationId" /> to its string representation.</summary>
    public static implicit operator string(NotificationId id) => id.Value;

    /// <summary>Explicitly converts a string to a <see cref="NotificationId" />.</summary>
    public static explicit operator NotificationId(string value) => Parse(value);
}
