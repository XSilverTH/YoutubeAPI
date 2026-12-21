using System.Net;
using System.Text;
using System.Text.Json;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Videos;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class VideoInteractiveArchiveTests
{
    private static readonly VideoId Video = VideoId.Parse("abcdefghijk");

    [Fact]
    public async Task ArchivesImagesOnceAndStoresRelativePathsWithoutReplacingExistingMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "yt-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var image = new Uri("https://images.test/shared.png");
            var model = new VideoInteractivity(new VideoCards(null, null,
                [new VideoCard { Id = "first", Thumbnails = [new(image, 100, 50)], Teaser = new(null, null, [new(image, 50, 25)]) }]), null);
            var handler = new ImageHandler();
            using var http = new HttpClient(handler);
            await VideoInteractiveArchiveWriter.WriteAsync(http, Video, model, root, true, default);
            Assert.Equal(1, handler.Requests);
            var archive = JsonSerializer.Deserialize(await File.ReadAllTextAsync(Path.Combine(root, "interactivity.json")),
                VideoInteractivityJsonContext.Default.VideoInteractiveArchive)!;
            Assert.Equal(1, archive.Version);
            Assert.Equal(Video, archive.VideoId);
            Assert.Equal(image, archive.Interactivity.Cards!.Items[0].Thumbnails[0].Url);
            Assert.Equal(image, archive.Interactivity.Cards.Items[0].Teaser!.Thumbnails[0].Url);
            var asset = Assert.Single(archive.Images);
            Assert.Equal(image, asset.Url);
            Assert.Equal("image", await File.ReadAllTextAsync(Path.Combine(root, asset.RelativePath)));
            await Assert.ThrowsAsync<IOException>(() => VideoInteractiveArchiveWriter.WriteAsync(http, Video, model, root, true, default));
            Assert.Equal(1, handler.Requests);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ArchiveContextSerializesTypedIdsAsStrings()
    {
        var model = new VideoInteractivity(new VideoCards(null, null,
            [new VideoCard { Destination = new VideoDestination(VideoId.Parse("abcdefghijk")) }]), null);
        var json = JsonSerializer.Serialize(model, VideoInteractivityJsonContext.Default.VideoInteractivity);
        using var document = JsonDocument.Parse(json);
        Assert.Equal("abcdefghijk", document.RootElement.GetProperty("cards").GetProperty("items")[0]
            .GetProperty("destination").GetProperty("id").GetString());
        var restored = JsonSerializer.Deserialize(json, VideoInteractivityJsonContext.Default.VideoInteractivity);
        Assert.Equal(Video, Assert.IsType<VideoDestination>(restored!.Cards!.Items[0].Destination).Id);
    }

    [Fact]
    public async Task RejectsNonHttpImageUrlsBeforeWritingArchive()
    {
        var root = Path.Combine(Path.GetTempPath(), "yt-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            var model = new VideoInteractivity(new VideoCards(null, null,
                [new VideoCard { Thumbnails = [new(new Uri("file:///etc/passwd"), 1, 1)] }]), null);
            using var http = new HttpClient(new ImageHandler());
            await Assert.ThrowsAsync<ArgumentException>(() => VideoInteractiveArchiveWriter.WriteAsync(http, Video, model, root, true, default));
            Assert.False(File.Exists(Path.Combine(root, "interactivity.json")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public async Task MetadataOnlySkipsImagesAndCancellationLeavesNoArchive()
    {
        var root = Path.Combine(Path.GetTempPath(), "yt-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            var model = new VideoInteractivity(new VideoCards(null, null,
                [new VideoCard { Thumbnails = [new(new Uri("https://images.test/one.jpg"), 1, 1)] }]), null);
            var handler = new ImageHandler();
            using var http = new HttpClient(handler);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                VideoInteractiveArchiveWriter.WriteAsync(http, Video, model, root, true, cancellation.Token));
            Assert.False(Directory.Exists(root));
            var archive = await VideoInteractiveArchiveWriter.WriteAsync(http, Video, model, root, false, default);
            Assert.Empty(archive.Images);
            Assert.Equal(0, handler.Requests);
            Assert.False(Directory.Exists(Path.Combine(root, "images")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class ImageHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            Assert.False(request.Headers.Contains("Cookie"));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("image")) });
        }
    }
}
