using System.Text.Json.Serialization;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Models;

public sealed record DownloadOutputProgress(
    int Completed,
    int Failed,
    int Active,
    int? Total,
    long BytesDownloaded,
    long? TotalBytes,
    IReadOnlyList<DownloadOutputJobProgress> Items);

public sealed record DownloadOutputJobProgress(
    VideoId VideoId,
    DownloadState State,
    long BytesDownloaded,
    long? TotalBytes,
    double BytesPerSecond,
    TimeSpan? Eta,
    int? ActiveItag);

public sealed record DownloadOutputItem(
    VideoId VideoId,
    DownloadState State,
    DownloadResult? Result,
    string? Error);

public sealed record DownloadOutputResult(
    DownloadOutputProgress Progress,
    IReadOnlyList<DownloadOutputItem> Items,
    string? SourceError,
    int Completed,
    int Failed,
    int Cancelled);

public sealed record DownloadNdjsonLine(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("progress")] DownloadOutputProgress? Progress = null,
    [property: JsonPropertyName("result")] DownloadOutputResult? Result = null);
