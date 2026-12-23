using Xunit;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.ValueTypes;

public sealed class PlaylistIdTests
{
    private const string ValidPlaylist = "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4";
    [Theory]
    [InlineData("https://www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    [InlineData("http://www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    [InlineData("https://youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    [InlineData("https://music.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    [InlineData("www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", ValidPlaylist)]
    public void ParseWithValidUrlExtractsPlaylistId(string input, string expectedId)
    {
        var id = PlaylistId.Parse(input);
        Assert.Equal(expectedId, id.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")] // single char (len < 2)
    [InlineData("PL!@#$")] // invalid chars
    [InlineData("https://www.youtube.com/playlist")] // missing list parameter
    [InlineData("https://www.youtube.com/playlist?list=")] // empty list parameter
    public void ParseWithInvalidInputThrowsFormatException(string input)
    {
        Assert.Throws<FormatException>(() => PlaylistId.Parse(input));
    }

    [Fact]
    public void WellKnownAndFactoryPlaylistIdsProduceExpectedValuesAndFlags()
    {
        Assert.Equal("WL", PlaylistId.WatchLater.Value);
        Assert.True(PlaylistId.WatchLater.IsWatchLater);
        Assert.False(PlaylistId.WatchLater.IsLikedVideos);
        Assert.False(PlaylistId.WatchLater.IsMix);

        Assert.Equal("LL", PlaylistId.LikedVideos.Value);
        Assert.True(PlaylistId.LikedVideos.IsLikedVideos);
        Assert.False(PlaylistId.LikedVideos.IsWatchLater);

        var channelId = new ChannelId("UC_x5XG1OV2P6uZZ5FSM9Ttw");
        Assert.Equal("UU_x5XG1OV2P6uZZ5FSM9Ttw", PlaylistId.ForChannelUploads(channelId).Value);
        Assert.Equal("UULF_x5XG1OV2P6uZZ5FSM9Ttw", PlaylistId.ForChannelVideos(channelId).Value);
        Assert.Equal("UUSH_x5XG1OV2P6uZZ5FSM9Ttw", PlaylistId.ForChannelShorts(channelId).Value);
        Assert.Equal("UULV_x5XG1OV2P6uZZ5FSM9Ttw", PlaylistId.ForChannelLiveStreams(channelId).Value);

        var videoId = new VideoId("dQw4w9WgXcQ");
        var mix = PlaylistId.ForVideoMix(videoId);
        Assert.Equal("RDdQw4w9WgXcQ", mix.Value);
        Assert.True(mix.IsMix);

        Assert.Throws<ArgumentException>(() => PlaylistId.ForChannelUploads(default));
        Assert.Throws<ArgumentException>(() => PlaylistId.ForVideoMix(default));
    }
}