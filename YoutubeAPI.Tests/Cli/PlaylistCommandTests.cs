using System.Text.Json;
using Xunit;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Cli;

public sealed class PlaylistCommandTests
{
    private const string SamplePlaylistId = "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4";

    [Theory]
    [InlineData("watch-later", "WL")]
    [InlineData("WATCH-LATER", "WL")]
    [InlineData("liked", "LL")]
    [InlineData("liked-videos", "LL")]
    [InlineData("PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", SamplePlaylistId)]
    [InlineData("https://www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", SamplePlaylistId)]
    public void ResolvePlaylistArgumentSupportsFriendlyAliasesAndIds(string raw, string expected)
    {
        Assert.Equal(expected, PlaylistCommands.ResolvePlaylistArgument(raw).Value);
    }

    [Fact]
    public void CliJsonContextSerializesEnrichedPlaylistModelsAndMemberships()
    {
        var author = new ChannelSummary(
            new ChannelId("UCSHZKyawb77ixDdsGog4iWA"),
            "Lex Fridman",
            "@lexfridman",
            new Uri("https://www.youtube.com/channel/UCSHZKyawb77ixDdsGog4iWA"),
            [],
            true,
            null);

        var playlist = new Playlist(
            PlaylistId.Parse(SamplePlaylistId),
            "Lex Fridman Podcast",
            new Uri($"https://www.youtube.com/playlist?list={SamplePlaylistId}"),
            author,
            452,
            [],
            "Deep conversations.",
            PlaylistPrivacy.Public)
        {
            Kind = PlaylistKind.Podcast,
            ViewCount = 5_000_000,
            LastUpdatedText = "Updated 2 days ago",
            IsEditable = false,
            IsSaved = true,
            UnavailableItemCount = 2,
            Views = [new PlaylistView("Creator provided", true), new PlaylistView("Latest", false)]
        };

        var json = JsonSerializer.Serialize(playlist, CliJsonContext.Default.Playlist);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal("Podcast", doc.RootElement.GetProperty("kind").GetString());
            Assert.Equal(5_000_000, doc.RootElement.GetProperty("viewCount").GetInt64());
            Assert.Equal("Updated 2 days ago", doc.RootElement.GetProperty("lastUpdatedText").GetString());
            Assert.True(doc.RootElement.GetProperty("isSaved").GetBoolean());
            Assert.Equal(2, doc.RootElement.GetProperty("unavailableItemCount").GetInt32());
            Assert.Equal(2, doc.RootElement.GetProperty("views").GetArrayLength());
        }

        IReadOnlyList<PlaylistMembership> memberships =
        [
            new PlaylistMembership(PlaylistId.WatchLater, "Watch later", PlaylistPrivacy.Private, PlaylistMembershipStatus.All),
            new PlaylistMembership(PlaylistId.Parse(SamplePlaylistId), "Podcast", PlaylistPrivacy.Public, PlaylistMembershipStatus.None)
        ];

        var membershipJson = JsonSerializer.Serialize(memberships, CliJsonContext.Default.IReadOnlyListPlaylistMembership);
        using (var doc = JsonDocument.Parse(membershipJson))
        {
            Assert.Equal(2, doc.RootElement.GetArrayLength());
            Assert.Equal("All", doc.RootElement[0].GetProperty("status").GetString());
            Assert.Equal("None", doc.RootElement[1].GetProperty("status").GetString());
        }

        var actionResult = new PlaylistActionResult(
            true,
            PlaylistId.Parse(SamplePlaylistId),
            Action: "add",
            AddedItems: [new AddedPlaylistItem(new VideoId("dQw4w9WgXcQ"), new PlaylistItemId("SET_1"))]);

        var actionJson = JsonSerializer.Serialize(actionResult, CliJsonContext.Default.PlaylistActionResult);
        Assert.Contains("SET_1", actionJson);
    }

    [Fact]
    public void TableFormatterRendersEnrichedPlaylistAndMemberships()
    {
        var playlist = new Playlist(
            PlaylistId.Parse(SamplePlaylistId),
            "Lex Fridman Podcast",
            new Uri($"https://www.youtube.com/playlist?list={SamplePlaylistId}"),
            null,
            452,
            [],
            "Deep conversations.",
            PlaylistPrivacy.Public)
        {
            Kind = PlaylistKind.Podcast,
            ViewCount = 5_000_000,
            LastUpdatedText = "Updated 2 days ago",
            IsSaved = true,
            UnavailableItemCount = 2,
            Views = [new PlaylistView("Creator provided", true), new PlaylistView("Latest", false)]
        };

        using var writer = new StringWriter();
        TableFormatter.RenderPlaylist(playlist, writer);
        var text = writer.ToString();
        Assert.Contains("Kind:         Podcast", text);
        Assert.Contains("Views:        5000000", text);
        Assert.Contains("Updated:      Updated 2 days ago", text);
        Assert.Contains("Saved:        Yes", text);
        Assert.Contains("Unavailable:  2 hidden", text);
        Assert.Contains("Creator provided*, Latest", text);

        using var mWriter = new StringWriter();
        TableFormatter.RenderPlaylistMemberships(
            [new PlaylistMembership(PlaylistId.WatchLater, "Watch later", PlaylistPrivacy.Private, PlaylistMembershipStatus.All)],
            mWriter);
        var mText = mWriter.ToString();
        Assert.Contains("WL", mText);
        Assert.Contains("Watch later", mText);
        Assert.Contains("All", mText);
    }

    [Fact]
    public async Task PlaylistCliValidatesNewCommandsAndOptionsOffline()
    {
        // Help succeeds for root and new subcommands
        Assert.Equal(0, await YoutubeAPI.Cli.Program.Main(["playlist", "--help"]));
        Assert.Equal(0, await YoutubeAPI.Cli.Program.Main(["playlist", "edit", "--help"]));
        Assert.Equal(0, await YoutubeAPI.Cli.Program.Main(["playlist", "move", "--help"]));
        Assert.Equal(0, await YoutubeAPI.Cli.Program.Main(["playlist", "watch-later", "--help"]));

        // edit requires at least one change
        Assert.Equal(2, await YoutubeAPI.Cli.Program.Main(["playlist", "edit", SamplePlaylistId]));

        // move requires exactly one destination mode
        Assert.Equal(2, await YoutubeAPI.Cli.Program.Main(["playlist", "move", SamplePlaylistId, "SET_1"]));
        Assert.Equal(2, await YoutubeAPI.Cli.Program.Main(["playlist", "move", SamplePlaylistId, "SET_1", "--top", "--bottom"]));
        Assert.Equal(2, await YoutubeAPI.Cli.Program.Main(["playlist", "move", SamplePlaylistId, "SET_1", "--position", "0"]));
    }
}
