using System.Text.Json;
using YoutubeAPI.Clients;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class HypeFreeShapeTests
{
    [Fact]
    public void ParsesOnlyTheDesktopFreeActionShape()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HypeFreeAction.json")));
        Assert.True(YouTubeHypeClient.TryFindFreeHypeAction(fixture.RootElement, out var action, out var tracking));
        Assert.Equal("synthetic-action-value", action);
        Assert.Equal("synthetic-click-value", tracking);

        using var wrongPath = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HypeFreeAction.json"))
            .Replace("/youtubei/v1/pdg/get_pdg_buy_flow", "/youtubei/v1/other", StringComparison.Ordinal));
        Assert.False(YouTubeHypeClient.TryFindFreeHypeAction(wrongPath.RootElement, out _, out _));

        using var absent = JsonDocument.Parse("{}");
        Assert.False(YouTubeHypeClient.TryFindFreeHypeAction(absent.RootElement, out _, out _));
    }

    [Fact]
    public void ConfirmsOnlyResponseWithFreeEngagementAndPointsUpdate()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HypeFreeCompletion.json")));
        Assert.True(YouTubeHypeClient.TryParseCompletion(fixture.RootElement, out var confirmation, out var allowance));
        Assert.Equal("Synthetic completion", confirmation);
        Assert.Equal("Synthetic allowance", allowance);

        using var noCompletion = JsonDocument.Parse("{\"command\":{\"commandExecutorCommand\":{\"commands\":[]}}}");
        Assert.False(YouTubeHypeClient.TryParseCompletion(noCompletion.RootElement, out _, out _));
    }
}
