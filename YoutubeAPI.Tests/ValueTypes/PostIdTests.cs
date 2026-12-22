using Xunit;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.ValueTypes;

public sealed class PostIdTests
{
    private const string SamplePostId = "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh";

    [Theory]
    [InlineData("UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", "UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO", "UgkxRpC9hsrTQtR9UA7Zul133SesD0IMmeJO")]
    [InlineData("Ugkp1234567890_abcdef", "Ugkp1234567890_abcdef")]
    [InlineData("Ugw_legacy_post_id_1234", "Ugw_legacy_post_id_1234")]
    [InlineData("https://www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh?lc=Ugx123&si=abc", SamplePostId)]
    [InlineData("https://m.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/channel/UCBR8-60-B28hp2BmDPdntcQ/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/@YouTube/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/c/YouTube/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/user/YouTube/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    [InlineData("https://www.youtube.com/u/YouTube/community?lb=UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh", SamplePostId)]
    public void TryParseAcceptsValidIdsAndSupportedUrls(string input, string expected)
    {
        Assert.True(PostId.TryParse(input, out var parsed));
        Assert.Equal(expected, parsed.Value);
        Assert.Equal(expected, PostId.Parse(input).Value);
        Assert.Equal($"https://www.youtube.com/post/{expected}", parsed.ToUri().AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("short")]
    [InlineData("has space in token 123456")]
    [InlineData("has/slash/in/token123456")]
    [InlineData("has?query=12345678901234")]
    [InlineData("has#fragment123456789012")]
    [InlineData("https://www.youtube.com/post")]
    [InlineData("https://www.youtube.com/post/short")]
    [InlineData("https://www.youtube.com/@YouTube/community")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("https://evil.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("https://youtube.com.evil.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("https://attacker@youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    [InlineData("ftp://www.youtube.com/post/UgkxT0a0T21vYy_jy3BadYWSBsAiMBmZkKCh")]
    public void TryParseRejectsInvalidAndHostileInputs(string input)
    {
        Assert.False(PostId.TryParse(input, out var parsed));
        Assert.Equal(string.Empty, parsed.Value);
        Assert.Throws<FormatException>(() => PostId.Parse(input));
        Assert.Throws<ArgumentException>(() => new PostId(input));
    }

    [Fact]
    public void ParseNullThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => PostId.Parse(null!));
    }

    [Fact]
    public void ConversionsAndComparisonsWork()
    {
        var a = new PostId("UgkxA0000000000000000000000000000001");
        var b = (PostId)"UgkxB0000000000000000000000000000002";
        string asString = a;

        Assert.Equal(a.Value, asString);
        Assert.True(a < b);
        Assert.True(a <= b);
        Assert.True(b > a);
        Assert.True(b >= a);
        Assert.True(a.CompareTo(b) < 0);
        Assert.True(a.CompareTo((object?)null) > 0);
        Assert.Throws<ArgumentException>(() => a.CompareTo("not-a-post-id"));
    }
}
