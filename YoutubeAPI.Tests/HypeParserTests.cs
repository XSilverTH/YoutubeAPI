using System.Text.Json;
using YoutubeAPI.Infrastructure;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class HypeParserTests
{
    [Theory]
    [InlineData("#9 hyped", 9)]
    [InlineData("#not ranked", null)]
    [InlineData("Hyped", null)]
    public void ParsesOnlyExplicitRankLabel(string label, int? rank)
    {
        var badge = HypeBadgeParser.ParseLabel(label);
        Assert.NotNull(badge);
        Assert.Equal(label, badge.Label);
        Assert.Equal(rank, badge.Rank);
    }

    [Fact]
    public void ParsesChartBadgeByHypeIcon()
    {
        using var document = JsonDocument.Parse("""{"metadata":{"lockupMetadataViewModel":{"metadata":{"contentMetadataViewModel":{"metadataRows":[{"badges":[{"badgeViewModel":{"iconName":"STAR_SHOOTING","badgeText":"#9 hyped"}}]}]}}}}}""");
        var badge = HypeBadgeParser.ParseLockup(document.RootElement);
        Assert.Equal("#9 hyped", badge?.Label);
        Assert.Equal(9, badge?.Rank);
    }

    [Fact]
    public void ParsesWatchBadgeOnlyWhenItsLinkTargetsHype()
    {
        using var hype = JsonDocument.Parse("""{"superTitleLink":{"runs":[{"text":"#1 hyped","navigationEndpoint":{"commandMetadata":{"webCommandMetadata":{"url":"/feed/hype"}}}}]}}""");
        using var unrelated = JsonDocument.Parse("""{"superTitleLink":{"runs":[{"text":"#1 hyped","navigationEndpoint":{"commandMetadata":{"webCommandMetadata":{"url":"/hashtag/hype"}}}}]}}""");
        var badge = VideosHandler.ParseHypeBadge(hype.RootElement);
        Assert.Equal("#1 hyped", badge?.Label);
        Assert.Equal(1, badge?.Rank);
        Assert.Null(VideosHandler.ParseHypeBadge(unrelated.RootElement));
    }

    [Fact]
    public void IgnoresNonHypeBadges()
    {
        using var document = JsonDocument.Parse("""{"badges":[{"metadataBadgeRenderer":{"icon":{"iconType":"CHECK_CIRCLE"},"label":"#4 hyped"}}]}""");
        Assert.Null(HypeBadgeParser.ParsePreview(document.RootElement));
    }
}
