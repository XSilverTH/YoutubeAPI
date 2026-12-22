using System.Text.Json;
using Xunit;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Feeds;
using YoutubeAPI.Models.Posts;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Cli;

public sealed class PostCommandTests
{
    private const string SamplePostId = "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh";
    private const string SampleChannelId = "UCBR8-60-B28hp2BmDPdntcQ";

    [Theory]
    [InlineData("https://www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("https://m.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh?si=abc")]
    [InlineData("https://www.youtube.com/@YouTube/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("https://www.youtube.com/channel/UCBR8-60-B28hp2BmDPdntcQ/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    public void TargetClassifierRecognizesPostUrls(string input)
    {
        var classified = TargetClassifier.Classify(input);
        var post = Assert.IsType<AutoTarget.Post>(classified);
        Assert.Equal(SamplePostId, post.Id.Value);
    }

    [Theory]
    [InlineData("https://www.youtube.com/post")]
    [InlineData("UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    public void TargetClassifierRejectsBarePostIdAndReservedPostRoute(string input)
    {
        Assert.Throws<ArgumentException>(() => TargetClassifier.Classify(input));
    }

    [Fact]
    public void CliJsonContextSerializesPostsAttachmentsAndPostFeedItems()
    {
        var author = new ChannelSummary(
            new ChannelId(SampleChannelId),
            "YouTube",
            "@YouTube",
            new Uri($"https://www.youtube.com/channel/{SampleChannelId}"),
            [],
            true,
            null);

        var post = new Post(
            new PostId(SamplePostId),
            author,
            new Uri($"https://www.youtube.com/post/{SamplePostId}"),
            "Which planet is largest?",
            "2 hours ago",
            null,
            420,
            15,
            false,
            false,
            new QuizPostAttachment(1000, "1K answered",
            [
                new QuizChoice(0, "Mars", false, null, false, 0.1, "10%"),
                new QuizChoice(1, "Jupiter", true, "Biggest in the solar system.", true, 0.9, "90%")
            ]));

        var postJson = JsonSerializer.Serialize(post, CliJsonContext.Default.Post);
        using (var doc = JsonDocument.Parse(postJson))
        {
            Assert.Equal(SamplePostId, doc.RootElement.GetProperty("id").GetString());
            Assert.Equal("quiz", doc.RootElement.GetProperty("attachment").GetProperty("type").GetString());
        }

        FeedItem feedItem = new PostFeedItem(post);
        var feedJson = JsonSerializer.Serialize(feedItem, CliJsonContext.Default.FeedItem);
        using (var doc = JsonDocument.Parse(feedJson))
        {
            Assert.Equal("post", doc.RootElement.GetProperty("type").GetString());
            Assert.Equal(SamplePostId, doc.RootElement.GetProperty("post").GetProperty("id").GetString());
        }

        var action = new PostActionResult("vote", new PostId(SamplePostId), 2);
        var actionJson = JsonSerializer.Serialize(action, CliJsonContext.Default.PostActionResult);
        Assert.Contains("\"choice\":2", actionJson);
    }

    [Fact]
    public void TableFormatterRendersPostAndPostFeedItemsCleanly()
    {
        var author = new ChannelSummary(
            new ChannelId(SampleChannelId),
            "YouTube",
            "@YouTube",
            new Uri($"https://www.youtube.com/channel/{SampleChannelId}"),
            [new Thumbnail(new Uri("https://yt3.googleusercontent.com/a.jpg"), 88, 88)],
            true,
            null);

        var post = new Post(
            new PostId(SamplePostId),
            author,
            new Uri($"https://www.youtube.com/post/{SamplePostId}"),
            "Favorite language?",
            "1 day ago",
            null,
            250,
            12,
            true,
            false,
            new PollPostAttachment(false, 5000, "5K votes",
            [
                new PollChoice(0, "C#", [], true, 0.7, "70%"),
                new PollChoice(1, "Rust", [], false, 0.3, "30%")
            ]));

        using var singleWriter = new StringWriter();
        TableFormatter.RenderPost(post, singleWriter);
        var singleOutput = singleWriter.ToString();
        Assert.Contains(SamplePostId, singleOutput);
        Assert.Contains("Favorite language?", singleOutput);
        Assert.Contains("1. C# (70%) [selected]", singleOutput);
        Assert.Contains("2. Rust (30%)", singleOutput);

        using var feedWriter = new StringWriter();
        TableFormatter.RenderFeedItems([new PostFeedItem(post)], null, feedWriter);
        var feedOutput = feedWriter.ToString();
        Assert.Contains("post", feedOutput);
        Assert.Contains(SamplePostId, feedOutput);
        Assert.Contains("poll (2)", feedOutput);
    }

    [Fact]
    public async Task PostCliValidatesChoiceIndexSortAndCookieRequirements()
    {
        var invalidChoiceCode = await YoutubeAPI.Cli.Program.Main(["post", "vote", SamplePostId, "0", "--json"]);
        Assert.Equal(2, invalidChoiceCode);

        var invalidSortCode = await YoutubeAPI.Cli.Program.Main(["post", "comments", SamplePostId, "--sort", "bogus", "--json"]);
        Assert.Equal(2, invalidSortCode);

        var helpCode = await YoutubeAPI.Cli.Program.Main(["post", "--help"]);
        Assert.Equal(0, helpCode);

        var channelPostsHelpCode = await YoutubeAPI.Cli.Program.Main(["channel", "posts", "--help"]);
        Assert.Equal(0, channelPostsHelpCode);
    }
}
