using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using YoutubeAPI.Infrastructure;

namespace YoutubeAPI.Models.Videos;

/// <summary>Reports playback events for one video playback. Create one tracker per playback and await its calls sequentially.</summary>
public sealed class PlaybackTracker
{
    private readonly InnerTubeSession _session;
    private readonly string _docid;
    private readonly TimeSpan? _videoDuration;
    private readonly PlaybackTrackingInfo? _tracking;
    private readonly string _cpn;
    private TimeSpan _position;
    private bool _atrSent;

    internal PlaybackTracker(InnerTubeSession session, Video video)
    {
        _session = session;
        _docid = video.Id.ToString();
        _videoDuration = video.Duration;
        _tracking = video.Tracking.Value;
        _position = video.PlaybackProgress?.ResumePosition ?? TimeSpan.Zero;
        Span<byte> bytes = stackalloc byte[12];
        RandomNumberGenerator.Fill(bytes);
        _cpn = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Reports playback start, using the delay-play endpoint when no playback endpoint exists.</summary>
    public async Task ReportPlaybackStartAsync(CancellationToken cancellationToken = default)
    {
        _session.ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        var uri = _tracking?.PlaybackUrl ?? _tracking?.DelayplayUrl;
        if (uri is not null)
            await _session.SendPlaybackPingAsync(WithParameters(uri, ("docid", _docid), ("cpn", _cpn), ("rt", "0"), ("rtn", "0"), ("ver", "2")), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reports a playback position and its playing or paused state.</summary>
    public Task ReportProgressAsync(TimeSpan position, TimeSpan? duration = null, bool isPlaying = true, CancellationToken cancellationToken = default) =>
        ReportWatchtimeAsync(position, duration, isPlaying, false, cancellationToken);

    /// <summary>Reports the final playback position with the closing flag and paused state.</summary>
    public Task ReportCompletedAsync(TimeSpan duration, CancellationToken cancellationToken = default) =>
        ReportWatchtimeAsync(duration, duration, false, true, cancellationToken);

    private async Task ReportWatchtimeAsync(TimeSpan position, TimeSpan? duration, bool isPlaying, bool completed, CancellationToken cancellationToken)
    {
        ValidateTime(position, nameof(position));
        if (duration.HasValue) ValidateTime(duration.Value, nameof(duration));
        _session.ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        var effectiveDuration = duration ?? _videoDuration;
        if (effectiveDuration.HasValue) ValidateTime(effectiveDuration.Value, nameof(duration));
        var uri = _tracking?.WatchtimeUrl;
        if (uri is not null)
        {
            var previous = position < _position ? position : _position;
            var end = Seconds(position);
            var start = Seconds(previous);
            var length = effectiveDuration.HasValue ? Seconds(effectiveDuration.Value) : null;
            await _session.SendPlaybackPingAsync(WithParameters(uri,
                ("cmt", end), ("st", start), ("et", end), ("len", length),
                ("state", isPlaying ? "playing" : "paused"), ("ver", "2"),
                ("docid", _docid), ("cpn", _cpn), ("final", completed ? "1" : null)), cancellationToken).ConfigureAwait(false);
            _position = position;
        }
        await ReportAtrIfDueAsync(position, cancellationToken).ConfigureAwait(false);
    }

    private async Task ReportAtrIfDueAsync(TimeSpan position, CancellationToken cancellationToken)
    {
        if (_atrSent || _tracking?.AtrUrl is not { } uri || position.TotalSeconds < _tracking.AtrAfterSeconds) return;
        await _session.SendPlaybackPingAsync(WithParameters(uri, ("cpn", _cpn)), cancellationToken).ConfigureAwait(false);
        _atrSent = true;
    }

    private static void ValidateTime(TimeSpan time, string name)
    {
        if (time < TimeSpan.Zero) throw new ArgumentOutOfRangeException(name, "Playback times must be non-negative.");
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);

    private static Uri WithParameters(Uri uri, params (string Key, string? Value)[] replacements)
    {
        var query = uri.GetComponents(UriComponents.Query, UriFormat.UriEscaped);
        var builder = new StringBuilder(query.Length + replacements.Length * 16);
        var found = new bool[replacements.Length];
        var emitted = new bool[replacements.Length];
        var span = query.AsSpan();
        while (!span.IsEmpty)
        {
            var amp = span.IndexOf('&');
            var field = amp < 0 ? span : span[..amp];
            var equals = field.IndexOf('=');
            var key = DecodeQueryKey(equals < 0 ? field : field[..equals]);
            var replacementIndex = -1;
            for (var i = 0; i < replacements.Length; i++)
                if (key.Equals(replacements[i].Key, StringComparison.Ordinal))
                {
                    replacementIndex = i;
                    break;
                }
            if (replacementIndex < 0)
            {
                AppendSeparator(builder);
                builder.Append(field);
            }
            else
            {
                found[replacementIndex] = true;
                if (!emitted[replacementIndex] && replacements[replacementIndex].Value is { } value)
                {
                    AppendSeparator(builder);
                    builder.Append(Uri.EscapeDataString(replacements[replacementIndex].Key)).Append('=').Append(Uri.EscapeDataString(value));
                    emitted[replacementIndex] = true;
                }
            }
            if (amp < 0) break;
            span = span[(amp + 1)..];
        }
        for (var i = 0; i < replacements.Length; i++)
        {
            if (found[i] || replacements[i].Value is not { } value) continue;
            AppendSeparator(builder);
            builder.Append(Uri.EscapeDataString(replacements[i].Key)).Append('=').Append(Uri.EscapeDataString(value));
        }
        return new UriBuilder(uri) { Query = builder.ToString() }.Uri;
    }

    private static string DecodeQueryKey(ReadOnlySpan<char> raw) => Uri.UnescapeDataString(raw.ToString().Replace('+', ' '));
    private static void AppendSeparator(StringBuilder builder) { if (builder.Length > 0) builder.Append('&'); }
}
