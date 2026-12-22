using System.Text.Json;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Hype;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Cli;

public sealed class HypeCommandTests
{
    [Fact]
    public void LeaderboardJsonProjectionExposesShelfOrdinalButNotChartReference()
    {
        var shelf = new HypeShelfOutput(2, "Topic from YouTube", [], true);
        var json = JsonSerializer.Serialize(new[] { shelf }, CliJsonContext.Default.HypeShelfOutputArray);

        Assert.Contains("\"number\":2", json);
        Assert.Contains("Topic from YouTube", json);
        Assert.Contains("\"hasChart\":true", json);
        Assert.DoesNotContain("chartReference", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("browseId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("VLOL", json, StringComparison.Ordinal);
    }

    [Fact]
    public void FreeHypeTextDistinguishesIndeterminateAndDoesNotSuggestRetry()
    {
        using var writer = new StringWriter();
        TableFormatter.RenderHypeFree(new HypeFreeOutput(VideoId.Parse("abcdefghijk"), FreeHypeStatus.Indeterminate, null, null), writer);

        Assert.Contains("indeterminate", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("no retry was made", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void FreeHypeTextUsesServerConfirmationAndAllowanceText()
    {
        using var writer = new StringWriter();
        TableFormatter.RenderHypeFree(new HypeFreeOutput(VideoId.Parse("abcdefghijk"), FreeHypeStatus.Confirmed,
            "Hype was added", "2 remaining"), writer);

        Assert.Contains("confirmed", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("Hype was added", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("2 remaining", writer.ToString(), StringComparison.Ordinal);
    }
}
