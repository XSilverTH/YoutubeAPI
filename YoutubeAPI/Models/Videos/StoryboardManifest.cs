using System.Globalization;
using System.Text.Json.Serialization;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Videos;

/// <summary>Describes the seek preview assets YouTube returned for a video. Loading a manifest does not download images.</summary>
public sealed class StoryboardManifest
{
    private readonly StoryboardAssets _assets;

    internal StoryboardManifest(VideoId videoId, TimeSpan? duration, Storyboard[] levels, LiveStoryboard? live, StoryboardAssets assets)
    {
        VideoId = videoId;
        Duration = duration;
        Levels = Array.AsReadOnly(levels);
        Live = live;
        _assets = assets;
    }

    /// <summary>Gets the video the previews belong to.</summary>
    public VideoId VideoId { get; }
    /// <summary>Gets the video duration reported by the player, if known.</summary>
    public TimeSpan? Duration { get; }
    /// <summary>Gets the available finite storyboard levels in player response order.</summary>
    public IReadOnlyList<Storyboard> Levels { get; }
    /// <summary>Gets the live storyboard template, if supplied. Live templates do not describe a finite sequence.</summary>
    public LiveStoryboard? Live { get; }

    /// <summary>Finds a storyboard by its original zero-based level number, or returns <see langword="null"/>.</summary>
    public Storyboard? GetLevel(int level)
    {
        foreach (var item in Levels)
            if (item.Level == level)
                return item;
        return null;
    }

    /// <summary>Finds the largest frame area within the optional pixel bounds, or returns <see langword="null"/>.</summary>
    public Storyboard? GetBestLevel(int? maxWidth = null, int? maxHeight = null)
    {
        Storyboard? best = null;
        foreach (var level in Levels)
            if (level.Width <= (maxWidth ?? int.MaxValue) && level.Height <= (maxHeight ?? int.MaxValue) && IsBetter(level, best))
                best = level;
        return best;
    }

    /// <summary>Finds the preview covering the position in the highest-resolution level that has one.</summary>
    public StoryboardFrame? GetFrameAt(TimeSpan timestamp)
    {
        Storyboard? best = null;
        var bestIndex = 0;
        foreach (var level in Levels)
            if (IsBetter(level, best) && level.GetFrameIndexAt(timestamp) is { } index)
            {
                best = level;
                bestIndex = index;
            }
        return best?.GetFrame(bestIndex);
    }

    private static bool IsBetter(Storyboard level, Storyboard? best) => best is null ||
        (long)level.Width * level.Height > (long)best.Width * best.Height ||
        ((long)level.Width * level.Height == (long)best.Width * best.Height &&
         (level.FrameInterval ?? TimeSpan.MaxValue) < (best.FrameInterval ?? TimeSpan.MaxValue));

    /// <summary>Writes a ZIP of all finite levels' original sheets and layout metadata to an open stream.</summary>
    public Task DownloadAsync(Stream destination, CancellationToken cancellationToken = default) =>
        _assets.DownloadArchiveAsync(this, destination, cancellationToken);

    /// <summary>Writes a ZIP of all finite levels' original sheets and layout metadata to a file.</summary>
    public Task DownloadAsync(string path, CancellationToken cancellationToken = default) =>
        StoryboardAssets.WriteFileAsync(path, DownloadAsync, cancellationToken);
}

/// <summary>Describes a finite YouTube storyboard at one preview resolution.</summary>
public sealed class Storyboard
{
    private readonly StoryboardAssets _assets;
    private readonly TimeSpan? _duration;
    private readonly int _framesPerSheet;
    private readonly int _sheetMarkerEnd;
    private readonly VideoId _videoId;

    internal Storyboard(VideoId videoId, int level, int width, int height, int frameCount, int columns, int rows, int intervalMilliseconds,
        TimeSpan? duration, string urlTemplate, DateTimeOffset? expiresAt, StoryboardAssets assets)
    {
        Level = level;
        Width = width;
        Height = height;
        FrameCount = frameCount;
        Columns = columns;
        Rows = rows;
        IntervalMilliseconds = intervalMilliseconds;
        FrameInterval = intervalMilliseconds > 0 ? TimeSpan.FromMilliseconds(intervalMilliseconds) :
            duration is { } length ? TimeSpan.FromTicks(Math.Max(1, length.Ticks / frameCount)) : null;
        UrlTemplate = urlTemplate;
        ExpiresAt = expiresAt;
        _duration = duration;
        _assets = assets;
        _videoId = videoId;
        _framesPerSheet = columns * rows;
        SheetCount = 1 + (frameCount - 1) / _framesPerSheet;
        var query = urlTemplate.IndexOf('?');
        _sheetMarkerEnd = query >= 0 ? query : urlTemplate.Length;
    }

    /// <summary>Gets the zero-based level number in the player response.</summary>
    public int Level { get; }
    /// <summary>Gets the width of a frame in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets the height of a frame in pixels.</summary>
    public int Height { get; }
    /// <summary>Gets the total number of frames in the level.</summary>
    public int FrameCount { get; }
    /// <summary>Gets the maximum number of frame columns in a sheet.</summary>
    public int Columns { get; }
    /// <summary>Gets the maximum number of frame rows in a sheet.</summary>
    public int Rows { get; }
    /// <summary>Gets the number of original image sheets in the level.</summary>
    public int SheetCount { get; }
    /// <summary>Gets the interval in milliseconds as provided by YouTube; zero means the interval was omitted.</summary>
    public int IntervalMilliseconds { get; }
    /// <summary>Gets the frame interval, estimated from the video duration if YouTube omitted it, or <see langword="null"/> if unknown.</summary>
    public TimeSpan? FrameInterval { get; }
    /// <summary>Gets the level-specific URL template. A <c>$M</c> in its path represents a zero-based sheet index.</summary>
    public string UrlTemplate { get; }
    /// <summary>Gets the source URL's explicit expiry, if supplied. URLs may stop working without an explicit expiry.</summary>
    public DateTimeOffset? ExpiresAt { get; }

    /// <summary>Enumerates sheets in order without retrieving any image data.</summary>
    [JsonIgnore]
    public IEnumerable<StoryboardSheet> Sheets
    {
        get
        {
            for (var index = 0; index < SheetCount; index++)
                yield return GetSheet(index);
        }
    }

    /// <summary>Enumerates frames in timeline order without retrieving any image data.</summary>
    [JsonIgnore]
    public IEnumerable<StoryboardFrame> Frames
    {
        get
        {
            foreach (var sheet in Sheets)
                for (var index = 0; index < sheet.FrameCount; index++)
                    yield return CreateFrame(sheet.FirstFrameIndex + index, sheet, index);
        }
    }

    /// <summary>Gets an original sheet by zero-based index.</summary>
    public StoryboardSheet GetSheet(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, SheetCount);
        var firstFrame = index * _framesPerSheet;
        var url = UrlTemplate.AsSpan(0, _sheetMarkerEnd).Contains("$M", StringComparison.Ordinal)
            ? UrlTemplate[.._sheetMarkerEnd].Replace("$M", index.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) + UrlTemplate[_sheetMarkerEnd..]
            : UrlTemplate;
        return new StoryboardSheet(_assets, _videoId, index, firstFrame, Math.Min(_framesPerSheet, FrameCount - firstFrame), new Uri(url), ExpiresAt);
    }

    /// <summary>Gets a frame by zero-based index, even when its timestamp is unknown.</summary>
    public StoryboardFrame GetFrame(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, FrameCount);
        var sheet = GetSheet(index / _framesPerSheet);
        return CreateFrame(index, sheet, index - sheet.FirstFrameIndex);
    }

    /// <summary>Finds the frame at or immediately before the position, or returns <see langword="null"/> if it cannot be located.</summary>
    /// <remarks>Negative positions and positions beyond a known video duration return no frame. At a known duration, the last applicable frame still covers that boundary.</remarks>
    public StoryboardFrame? GetFrameAt(TimeSpan timestamp) =>
        GetFrameIndexAt(timestamp) is { } index ? GetFrame(index) : null;

    internal int? GetFrameIndexAt(TimeSpan timestamp)
    {
        if (timestamp < TimeSpan.Zero || timestamp > _duration)
            return null;
        if (timestamp == TimeSpan.Zero)
            return 0;
        if (FrameInterval is not { } interval)
            return null;
        var index = IntervalMilliseconds == 0 && _duration is { } duration
            ? (long)((Int128)timestamp.Ticks * FrameCount / duration.Ticks)
            : timestamp.Ticks / interval.Ticks;
        if (_duration is null && index >= FrameCount)
            return null;
        return (int)Math.Min(index, FrameCount - 1);
    }

    private StoryboardFrame CreateFrame(int index, StoryboardSheet sheet, int tile) => new(
        index, GetFrameTimestamp(index), sheet, tile % Columns * Width, tile / Columns * Height, Width, Height);

    private TimeSpan? GetFrameTimestamp(int index)
    {
        if (index == 0) return TimeSpan.Zero;
        if (IntervalMilliseconds == 0 && _duration is { } duration)
            return TimeSpan.FromTicks((long)(((Int128)index * duration.Ticks + FrameCount - 1) / FrameCount));
        return FrameInterval is { } interval ? TimeSpan.FromTicks(index * interval.Ticks) : null;
    }
}

/// <summary>Describes the live player template. It is not a finite storyboard level or an animated thumbnail.</summary>
/// <param name="UrlTemplate">The live sheet URL template returned by YouTube.</param>
/// <param name="Width">The width of a frame in pixels.</param>
/// <param name="Height">The height of a frame in pixels.</param>
/// <param name="Columns">The number of columns per sheet.</param>
/// <param name="Rows">The number of rows per sheet.</param>
public sealed record LiveStoryboard(string UrlTemplate, int Width, int Height, int Columns, int Rows)
{
    [JsonIgnore]
    internal StoryboardAssets? Assets { get; init; }

    [JsonIgnore]
    internal VideoId VideoId { get; init; }

    /// <summary>Gets the number of frames contained in each live storyboard sheet.</summary>
    [JsonIgnore]
    public int FramesPerSheet => Columns * Rows;

    /// <summary>Resolves the image URL for a given live sheet index.</summary>
    public Uri GetSheetUrl(long sheetIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sheetIndex);
        var query = UrlTemplate.IndexOf('?');
        var pathEnd = query >= 0 ? query : UrlTemplate.Length;
        var indexText = sheetIndex.ToString(CultureInfo.InvariantCulture);
        var resolved = UrlTemplate.AsSpan(0, pathEnd).Contains("$M", StringComparison.Ordinal)
            ? UrlTemplate[..pathEnd].Replace("$M", indexText, StringComparison.Ordinal) + UrlTemplate[pathEnd..]
            : UrlTemplate;
        return new Uri(resolved);
    }

    /// <summary>Downloads a live storyboard sheet by index into an open stream.</summary>
    public Task DownloadSheetAsync(long sheetIndex, Stream destination, CancellationToken cancellationToken = default)
    {
        var assets = Assets ?? throw new InvalidOperationException(
            "This live storyboard is not bound to a YouTubeClient. Use GetSheetUrl to retrieve the sheet URL directly.");
        var sheet = new StoryboardSheet(assets, VideoId, (int)Math.Min(sheetIndex, int.MaxValue), 0, FramesPerSheet,
            GetSheetUrl(sheetIndex), null);
        return assets.DownloadSheetAsync(sheet, destination, cancellationToken);
    }

    /// <summary>Downloads a live storyboard sheet by index to a file.</summary>
    public Task DownloadSheetAsync(long sheetIndex, string path, CancellationToken cancellationToken = default)
    {
        var self = this;
        return StoryboardAssets.WriteFileAsync(path,
            (destination, token) => self.DownloadSheetAsync(sheetIndex, destination, token), cancellationToken);
    }
}

/// <summary>Describes one original image containing storyboard frames in a grid.</summary>
public readonly struct StoryboardSheet
{
    internal StoryboardAssets Assets { get; }
    internal VideoId VideoId { get; }

    internal StoryboardSheet(StoryboardAssets assets, VideoId videoId, int index, int firstFrameIndex, int frameCount, Uri url, DateTimeOffset? expiresAt)
    {
        Assets = assets;
        VideoId = videoId;
        Index = index;
        FirstFrameIndex = firstFrameIndex;
        FrameCount = frameCount;
        Url = url;
        ExpiresAt = expiresAt;
    }

    /// <summary>Gets the zero-based sheet index within the level.</summary>
    public int Index { get; }
    /// <summary>Gets the zero-based index of the first frame on this sheet within the level.</summary>
    public int FirstFrameIndex { get; }
    /// <summary>Gets the number of populated frames on this sheet.</summary>
    public int FrameCount { get; }
    /// <summary>Gets the original source image URL.</summary>
    public Uri Url { get; }
    /// <summary>Gets the explicit source URL expiry, if supplied.</summary>
    public DateTimeOffset? ExpiresAt { get; }

    /// <summary>Copies the unmodified source image to an open stream.</summary>
    public Task DownloadAsync(Stream destination, CancellationToken cancellationToken = default) =>
        Assets.DownloadSheetAsync(this, destination, cancellationToken);

    /// <summary>Writes the unmodified source image to a file.</summary>
    public Task DownloadAsync(string path, CancellationToken cancellationToken = default)
    {
        var sheet = this;
        return StoryboardAssets.WriteFileAsync(path, (destination, token) => sheet.DownloadAsync(destination, token), cancellationToken);
    }
}

/// <summary>Describes a single still seek preview and its pixel crop on the source sheet.</summary>
public readonly struct StoryboardFrame
{
    internal StoryboardFrame(int index, TimeSpan? timestamp, StoryboardSheet sheet, int x, int y, int width, int height)
    {
        Index = index;
        Timestamp = timestamp;
        Sheet = sheet;
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>Gets the zero-based frame index within its level.</summary>
    public int Index { get; }
    /// <summary>Gets the start of this frame's interval, or <see langword="null"/> if unknown.</summary>
    public TimeSpan? Timestamp { get; }
    /// <summary>Gets the source sheet containing this frame.</summary>
    public StoryboardSheet Sheet { get; }
    /// <summary>Gets the left edge of the frame, in pixels from the sheet's left edge.</summary>
    public int X { get; }
    /// <summary>Gets the top edge of the frame, in pixels from the sheet's top edge.</summary>
    public int Y { get; }
    /// <summary>Gets the width of the frame in pixels.</summary>
    public int Width { get; }
    /// <summary>Gets the height of the frame in pixels.</summary>
    public int Height { get; }

    /// <summary>Extracts this frame as PNG into an open stream. Requires ffmpeg.</summary>
    public Task DownloadAsync(Stream destination, string? ffmpegPath = null, CancellationToken cancellationToken = default) =>
        Sheet.Assets.DownloadFrameAsync(this, destination, ffmpegPath, cancellationToken);

    /// <summary>Extracts this frame as PNG into a file. Requires ffmpeg.</summary>
    public Task DownloadAsync(string path, string? ffmpegPath = null, CancellationToken cancellationToken = default)
    {
        var frame = this;
        return StoryboardAssets.WriteFileAsync(path, (destination, token) => frame.DownloadAsync(destination, ffmpegPath, token), cancellationToken);
    }
}
