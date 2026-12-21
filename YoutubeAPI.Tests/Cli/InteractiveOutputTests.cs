using System.Text.Json;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests.Cli;

public sealed class InteractiveOutputTests
{
    [Fact]
    public void TextOutputIncludesCardDestinationAndPlaybackTimingAndEndScreen()
    {
        var interactivity = new VideoInteractivity(
            new VideoCards("Cards", null,
            [new VideoCard
            {
                Id = "card-1",
                Feature = "video",
                Title = "Related clip",
                Destination = new VideoDestination(YoutubeAPI.Models.ValueTypes.VideoId.Parse("dQw4w9WgXcQ")),
                Cues = [new CardCue(new PlaybackWindow(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(20)), TimeSpan.FromSeconds(3), null)]
            }]),
            new VideoEndScreen(new PlaybackWindow(TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(100)),
            [new EndScreenElement
            {
                Id = "end-1",
                Kind = EndScreenElementKind.Playlist,
                Title = "More videos",
                Destination = new PlaylistDestination(YoutubeAPI.Models.ValueTypes.PlaylistId.Parse("PLxxxxxxxxxxxxxxxx"))
            }]));
        using var writer = new StringWriter();

        TableFormatter.RenderVideoInteractivity(interactivity, writer);

        Assert.Contains("Card:         Related clip", writer.ToString());
        Assert.Contains("Video dQw4w9WgXcQ", writer.ToString());
        Assert.Contains("00:00:12", writer.ToString());
        Assert.Contains("End screen:", writer.ToString());
        Assert.Contains("Playlist PLxxxxxxxxxxxxxxxx", writer.ToString());
    }

    [Fact]
    public void StructuredOutputPreservesBothInteractiveKindsAndDestinationDiscriminator()
    {
        var interactivity = new VideoInteractivity(
            new VideoCards(null, null,
            [new VideoCard { Id = "card-1", Destination = new VideoDestination(YoutubeAPI.Models.ValueTypes.VideoId.Parse("dQw4w9WgXcQ")) }]),
            new VideoEndScreen(new PlaybackWindow(null, null), []));

        var json = JsonSerializer.Serialize(interactivity, CliJsonContext.Default.VideoInteractivity);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("card-1", document.RootElement.GetProperty("cards").GetProperty("items")[0].GetProperty("id").GetString());
        Assert.Equal("video", document.RootElement.GetProperty("cards").GetProperty("items")[0].GetProperty("destination").GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Array, document.RootElement.GetProperty("endScreen").GetProperty("elements").ValueKind);
    }
}
