using System.Buffers.Binary;
using System.IO.Compression;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.ValueTypes;
using YoutubeAPI.Models.Videos;
using Xunit;

namespace YoutubeAPI.Tests;

public sealed class StoryboardAssetTests
{
    [Fact]
    public async Task SheetTransferCopiesOriginalBytesAndArchiveMapsSheetToLevel()
    {
        var source = new byte[] { 0, 1, 2, 3, 255, 128 };
        var handler = new CountingHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(source) });
        using var http = new HttpClient(handler);
        using var session = new InnerTubeSession(httpClient: http);
        var assets = new StoryboardAssets(session);
        var manifest = CreateManifest(assets, "https://i.ytimg.com/sb/abc/storyboard3_L$M/sheet.jpg", 1);

        using var original = new MemoryStream();
        await manifest.Levels[0].GetSheet(0).DownloadAsync(original);
        Assert.Equal(source, original.ToArray());
        using var zipStream = new MemoryStream();
        await manifest.DownloadAsync(zipStream);
        zipStream.Position = 0;
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        var entry = Assert.IsType<ZipArchiveEntry>(zip.GetEntry("levels/0/sheet-0.jpg"));
        using var sheet = entry.Open();
        using var copied = new MemoryStream();
        await sheet.CopyToAsync(copied);
        Assert.Equal(source, copied.ToArray());
        using var reader = new StreamReader(zip.GetEntry("storyboard.json")!.Open());
        var json = await reader.ReadToEndAsync();
        Assert.Contains("\"level\":0", json);
        Assert.Contains("\"firstFrameIndex\":0", json);
        Assert.Contains("levels/0/sheet-0.jpg", json);
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task ArchiveIncludesAllLevelsAndOnlyPopulatedSheets()
    {
        var handler = new CountingHandler(request => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(request.RequestUri!.AbsolutePath)
        });
        using var http = new HttpClient(handler);
        using var session = new InnerTubeSession(httpClient: http);
        var assets = new StoryboardAssets(session);
        using var response = System.Text.Json.JsonDocument.Parse("""
            {"storyboards":{"playerStoryboardSpecRenderer":{"spec":"/sb/abc/L$L/$N.jpg|2#2#1#1#1#0#default#s|4#4#5#2#2#500#M$M#s"}}}
            """);
        var manifest = StoryboardParser.Parse(VideoId.Parse("abcdefghijk"), response.RootElement, assets);
        using var stream = new MemoryStream();
        await manifest.DownloadAsync(stream);
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal(4, zip.Entries.Count);
        using var sheet = new StreamReader(zip.GetEntry("levels/1/sheet-1.jpg")!.Open());
        Assert.Equal("/sb/abc/L1/M1.jpg", await sheet.ReadToEndAsync());
        using var metadata = zip.GetEntry("storyboard.json")!.Open();
        using var json = await System.Text.Json.JsonDocument.ParseAsync(metadata);
        var finalSheet = json.RootElement.GetProperty("levels")[1].GetProperty("sheets")[1];
        Assert.Equal(4, finalSheet.GetProperty("firstFrameIndex").GetInt32());
        Assert.Equal(1, finalSheet.GetProperty("frameCount").GetInt32());
    }

    [Fact]
    public async Task FrameExtractionCropsCorrectPixelsAndDeduplicatesSameSheetFetch()
    {
        var ffmpeg = YoutubeAPI.Downloads.Ffmpeg.Find(null);
        if (ffmpeg is null) return;
        // 2×2 RGBA PNG with red/green on the first row and blue/translucent yellow on the second.
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGP4z8DwHwwZGP7///+foQEAR0sIef1ucm8AAAAASUVORK5CYII=");
        var handler = new CountingHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        using var http = new HttpClient(handler);
        using var session = new InnerTubeSession(httpClient: http);
        var manifest = CreateManifest(new StoryboardAssets(session), "https://i.ytimg.com/sb/abc/storyboard3_L$M/sheet.png", 4,
            width: 1, height: 1, columns: 2, rows: 2);

        using var first = new MemoryStream();
        using var second = new MemoryStream();
        await Task.WhenAll(manifest.Levels[0].GetFrame(3).DownloadAsync(first, ffmpeg),
            manifest.Levels[0].GetFrame(0).DownloadAsync(second, ffmpeg));
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(new byte[] {255, 255, 0, 128}, ReadSinglePngPixel(first.ToArray()));
        Assert.Equal(new byte[] {255, 0, 0, 255}, ReadSinglePngPixel(second.ToArray()));
    }

    [Fact]
    public async Task ExpiredSheetAndEmptyArchiveFailWithoutRequest()
    {
        var handler = new CountingHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        using var http = new HttpClient(handler);
        using var session = new InnerTubeSession(httpClient: http);
        var assets = new StoryboardAssets(session);
        var expired = CreateManifest(assets, "https://i.ytimg.com/sb/abc/storyboard3_L$M/sheet.jpg", 1,
            expiresAt: DateTimeOffset.UtcNow.AddMinutes(-1));
        await Assert.ThrowsAsync<YoutubeAPI.Exceptions.ResourceUnavailableException>(() =>
            expired.Levels[0].GetSheet(0).DownloadAsync(new MemoryStream()));
        await Assert.ThrowsAsync<YoutubeAPI.Exceptions.ResourceUnavailableException>(() =>
            expired.DownloadAsync(new MemoryStream()));
        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<YoutubeAPI.Exceptions.ResourceUnavailableException>(() =>
            CreateManifest(assets, "https://i.ytimg.com/sb/abc/storyboard3_L$M/sheet.jpg", 0).DownloadAsync(destination));
        Assert.Equal(0, handler.RequestCount);
    }

    private static StoryboardManifest CreateManifest(StoryboardAssets assets, string template, int count,
        int width = 2, int height = 2, int columns = 1, int rows = 1, DateTimeOffset? expiresAt = null)
    {
        var id = VideoId.Parse("abcdefghijk");
        var level = count == 0 ? Array.Empty<Storyboard>() : [new Storyboard(id, 0, width, height, count, columns, rows, 1000,
            TimeSpan.FromSeconds(count), template, expiresAt, assets)];
        return new StoryboardManifest(id, TimeSpan.FromSeconds(Math.Max(1, count)), level, null, assets);
    }

    private static byte[] ReadSinglePngPixel(byte[] png)
    {
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png[..8]);
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
        Assert.Equal(8, png[24]);
        Assert.Equal(6, png[25]);
        using var compressed = new MemoryStream();
        for (var offset = 8; offset < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            if (png.AsSpan(offset + 4, 4).SequenceEqual("IDAT"u8))
                compressed.Write(png, offset + 8, length);
            offset += length + 12;
        }
        compressed.Position = 0;
        using var decoded = new ZLibStream(compressed, CompressionMode.Decompress);
        var pixel = new byte[5];
        decoded.ReadExactly(pixel);
        return pixel[1..]; // A 1×1 image has no neighboring pixels to subtract during filtering.
    }

    private sealed class CountingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { RequestCount++; return Task.FromResult(respond(request)); }
    }

}
