using Xunit;
using YoutubeAPI.Models.Hype;

namespace YoutubeAPI.LiveTests;

[Trait("Category", "Public")]
public sealed class HypeLiveTests
{
    // Set YOUTUBE_HYPE_REGION when running from a session where the public Hype feed is available.
    [Fact]
    public async Task LeaderboardChartAndWatchBadgeAreAvailableInEligibleSession()
    {
        var region = Environment.GetEnvironmentVariable("YOUTUBE_HYPE_REGION");
        if (string.IsNullOrWhiteSpace(region))
            return;

        using var client = new YouTubeClient(new YouTubeClientOptions { Region = region });
        var shelves = await client.Hype.GetLeaderboardAsync();
        HypeChartEntry? rankedEntry = null;
        foreach (var shelf in shelves)
        {
            if (shelf.Chart is not { } chart)
                continue;

            var entries = await client.Hype.GetChartAsync(chart);
            rankedEntry = entries.FirstOrDefault(entry => entry.Badge?.Rank is not null);
            if (rankedEntry is not null)
                break;
        }

        Assert.NotNull(rankedEntry);
        var video = await client.Videos.GetAsync(rankedEntry.VideoId);
        Assert.False(string.IsNullOrWhiteSpace(video.HypeBadge?.Label));
    }
}
