using System.Text.Json;
using Xunit;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Channels;
using YoutubeAPI.Models.Common;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;

namespace YoutubeAPI.Tests.Cli;

public sealed class VideoSuggestionsCommandTests
{
    private static VideoSuggestions CreateSampleSuggestions()
    {
        var sourceId = VideoId.Parse("be4JB2Xe0Vc");
        var channel = new ChannelSummary(
            ChannelId.Parse("UC7_gcs09iThXybpVgjHZ_7g"),
            "PBS Space Time",
            "@pbsspacetime",
            new Uri("https://www.youtube.com/channel/UC7_gcs09iThXybpVgjHZ_7g"),
            [],
            true,
            null);

        var autoplayVideo = new VideoSummary(
            VideoId.Parse("YSwRqNCeP9k"),
            "So You Want to Understand Quantum Mechanics",
            channel,
            TimeSpan.FromMinutes(15),
            new Uri("https://www.youtube.com/watch?v=YSwRqNCeP9k"),
            [],
            "1 year ago",
            null,
            false,
            new VideoStatistics(500_000, null, null));

        var afterVideoItem = new SuggestedVideo(new VideoSummary(
            VideoId.Parse("RG5WhPmwGgk"),
            "After Video Pick",
            channel,
            TimeSpan.FromMinutes(10),
            new Uri("https://www.youtube.com/watch?v=RG5WhPmwGgk"),
            [],
            "2 weeks ago",
            null,
            false,
            new VideoStatistics(100_000, null, null)));

        var sidebarPlaylist = new SuggestedPlaylist(new PlaylistSummary(
            PlaylistId.Parse("RDbe4JB2Xe0Vc"),
            "Mix - Physics",
            new Uri("https://www.youtube.com/playlist?list=RDbe4JB2Xe0Vc"),
            null,
            50,
            [])
        {
            Kind = PlaylistKind.Mix
        })
        {
            EntryVideoId = VideoId.Parse("RG5WhPmwGgk")
        };

        var cards = new VideoCards("From the creator", true, [
            new VideoCard
            {
                Id = "c1",
                Title = "Black Holes",
                Teaser = new CardTeaser("Watch Black Holes", true, []),
                Cues = [new CardCue(new PlaybackWindow(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)), TimeSpan.FromSeconds(5), null)],
                Destination = new VideoDestination(VideoId.Parse("srVKjWn26AQ"))
            }
        ]);

        var endScreen = new VideoEndScreen(
            new PlaybackWindow(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60)),
            [
                new EndScreenElement
                {
                    Id = "e1",
                    Kind = EndScreenElementKind.Video,
                    Title = "Aliens?",
                    Window = new PlaybackWindow(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(60)),
                    Destination = new VideoDestination(VideoId.Parse("lTlqnlOp7Zk"))
                }
            ]);

        var promo = new FeaturedPromotion(
            FeaturedPromotionKind.Channel,
            "PBS Space Time",
            new PlaybackWindow(TimeSpan.Zero, TimeSpan.FromSeconds(60)),
            [],
            new ChannelDestination(channel.Id));

        return new VideoSuggestions
        {
            VideoId = sourceId,
            Autoplay = new AutoplaySuggestion(autoplayVideo, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(3))
            {
                Label = "Up next",
                IsEnabled = true
            },
            Cards = cards,
            EndScreen = endScreen,
            FeaturedPromotions = [promo],
            AfterVideo = new PostVideoSuggestions("You may also like...", [afterVideoItem]),
            Sidebar = new SidebarSuggestions(
                [afterVideoItem, sidebarPlaylist],
                [
                    new RelatedSuggestionFilter("All", true),
                    new RelatedSuggestionFilter("From PBS Space Time", false)
                ],
                new RelatedSuggestionsContinuation("tok_next", sourceId.Value, "All")),
            LinkedVideo = new RelatedVideoLink(
                VideoId.Parse("dQw4w9WgXcQ"),
                "Full Episode",
                new Uri("https://www.youtube.com/watch?v=dQw4w9WgXcQ"),
                [])
        };
    }

    [Fact]
    public void RenderVideoSuggestionsIncludesAllSectionsAndFilters()
    {
        var suggestions = CreateSampleSuggestions();
        using var writer = new StringWriter();
        TableFormatter.RenderVideoSuggestions(suggestions, writer);
        var text = writer.ToString();

        Assert.Contains("be4JB2Xe0Vc", text);
        Assert.Contains("Autoplay:", text);
        Assert.Contains("So You Want to Understand Quantum Mechanics", text);
        Assert.Contains("8s", text);
        Assert.Contains("Linked video:", text);
        Assert.Contains("Full Episode", text);
        Assert.Contains("Featured promotions (1):", text);
        Assert.Contains("Cards:        1", text);
        Assert.Contains("End screen:", text);
        Assert.Contains("After video (1)", text);
        Assert.Contains("You may also like...", text);
        Assert.Contains("Sidebar (2+):", text);
        Assert.Contains("[All], From PBS Space Time", text);
        Assert.Contains("--continuation", text);
    }

    [Fact]
    public void RenderVideoSuggestionsAtHighlightsTimedOverlays()
    {
        var suggestions = CreateSampleSuggestions();
        using var writer = new StringWriter();
        TableFormatter.RenderVideoSuggestionsAt(
            new VideoSuggestionsAtResult(suggestions.VideoId, suggestions.GetActiveAt(TimeSpan.FromSeconds(12))),
            writer);
        var text = writer.ToString();

        Assert.Contains("Active cards (1):", text);
        Assert.Contains("Black Holes", text);
        Assert.Contains("Scheduled card teasers (1):", text);
        Assert.Contains("Featured promotions (1):", text);
        Assert.DoesNotContain("End screen elements", text);
    }

    [Fact]
    public void CliJsonContextSerializesSuggestionsAndSidebarPageCleanly()
    {
        var suggestions = CreateSampleSuggestions();
        var json = JsonSerializer.Serialize(suggestions, CliJsonContext.Default.VideoSuggestions);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("be4JB2Xe0Vc", root.GetProperty("videoId").GetString());
        Assert.Equal("YSwRqNCeP9k", root.GetProperty("autoplay").GetProperty("video").GetProperty("id").GetString());
        Assert.Equal("video", root.GetProperty("afterVideo").GetProperty("items")[0].GetProperty("kind").GetString());
        Assert.Equal("playlist", root.GetProperty("sidebar").GetProperty("items")[1].GetProperty("kind").GetString());

        var exportedToken = root.GetProperty("sidebar").GetProperty("next").GetString();
        Assert.False(string.IsNullOrWhiteSpace(exportedToken));
        var imported = RelatedSuggestionsContinuation.Import(exportedToken!);
        Assert.Equal("tok_next", imported.Token);
        Assert.Equal("be4JB2Xe0Vc", imported.VideoId);
        Assert.Equal("All", imported.FilterTitle);

        var page = new PageEnvelope<VideoSuggestionItem>(suggestions.Sidebar.Items, exportedToken);
        var pageJson = JsonSerializer.Serialize(page, CliJsonContext.Default.PageEnvelopeVideoSuggestionItem);
        Assert.Contains("\"kind\":\"video\"", pageJson);
        Assert.Contains("\"kind\":\"playlist\"", pageJson);
    }

    [Fact]
    public void RenderAutoplayAndAfterVideoHandleNullGracefully()
    {
        var id = VideoId.Parse("dQw4w9WgXcQ");
        using var w1 = new StringWriter();
        TableFormatter.RenderVideoAutoplay(new VideoAutoplayResult(id, null), w1);
        Assert.Contains("none reported", w1.ToString());

        using var w2 = new StringWriter();
        TableFormatter.RenderVideoAfterVideo(new VideoAfterVideoResult(id, null), w2);
        Assert.Contains("none reported", w2.ToString());
    }

    [Fact]
    public void VideoCommandExposesVideoSuggestionsSubcommands()
    {
        var defs = YoutubeAPI.Cli.Options.GlobalOptions.CreateDefinitions();
        var videoCmd = YoutubeAPI.Cli.Commands.VideoCommands.Build(defs);
        var suggestionsCmd = videoCmd.Subcommands.First(c => c.Name == "suggestions");

        Assert.Contains(suggestionsCmd.Subcommands, c => c.Name == "autoplay");
        Assert.Contains(suggestionsCmd.Subcommands, c => c.Name == "after-video");
        Assert.Contains(suggestionsCmd.Subcommands, c => c.Name == "sidebar");
    }

    [Fact]
    public async Task SidebarCommandRejectsVideoWithContinuation()
    {
        var token = new RelatedSuggestionsContinuation("tok1", "dQw4w9WgXcQ").Export();
        var exitCode = await YoutubeAPI.Cli.Program.Main(
            ["video", "suggestions", "sidebar", "dQw4w9WgXcQ", "--continuation", token]);
        Assert.Equal(2, exitCode);
    }

    [Fact]
    public async Task SidebarCommandRejectsFilterWithContinuation()
    {
        var token = new RelatedSuggestionsContinuation("tok1", "dQw4w9WgXcQ").Export();
        var exitCode = await YoutubeAPI.Cli.Program.Main(
            ["video", "suggestions", "sidebar", "--filter", "All", "--continuation", token]);
        Assert.Equal(2, exitCode);
    }
}
