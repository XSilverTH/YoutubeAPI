using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Cli.Models;

public sealed record HypeShelfOutput(int Number, string Title, IReadOnlyList<HypeChartEntry> PreviewEntries, bool HasChart);

public sealed record HypeAvailabilityOutput(VideoId VideoId, bool Available);

public sealed record HypeFreeOutput(VideoId VideoId, FreeHypeStatus Status, string? ConfirmationText, string? RemainingAllowanceText);
