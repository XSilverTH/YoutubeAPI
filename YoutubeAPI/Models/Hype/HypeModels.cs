using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Models.Hype;

/// <summary>A rank label displayed by YouTube's Hype surfaces.</summary>
public sealed record HypeBadge(string Label, int? Rank);

/// <summary>A video displayed in a Hype leaderboard.</summary>
public sealed record HypeChartEntry(
    VideoId VideoId,
    string Title,
    string? ChannelName,
    TimeSpan? Duration,
    IReadOnlyList<Thumbnail> Thumbnails,
    HypeBadge? Badge);

/// <summary>A leaderboard shelf and its preview entries.</summary>
public sealed record HypeShelf(
    string Title,
    IReadOnlyList<HypeChartEntry> PreviewEntries,
    HypeChartReference? Chart);

/// <summary>An opaque YouTube-issued reference to a full Hype chart.</summary>
public sealed class HypeChartReference
{
    internal HypeChartReference(string browseId, string? parameters)
    {
        BrowseId = browseId;
        Parameters = parameters;
    }

    internal string BrowseId { get; }
    internal string? Parameters { get; }
}
