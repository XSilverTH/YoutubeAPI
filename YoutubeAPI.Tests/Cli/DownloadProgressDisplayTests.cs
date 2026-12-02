using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Cli;

public sealed class DownloadProgressDisplayTests
{
    private static VideoId Id(string value) => new(value);

    [Fact]
    public void SingleVideoShowsPreparingUntilBytesArrive()
    {
        var id = Id("dQw4w9WgXcQ");
        Assert.Equal("Preparing…", DownloadProgressDisplay.Render(Batch([new(id, DownloadState.Resolving)]), true));
        var view = DownloadProgressDisplay.Render(Batch([new(id, DownloadState.Downloading, 1_048_576, 2_097_152, 524_288, TimeSpan.FromSeconds(2))]), true);
        Assert.Contains("1.0 MiB", view);
        Assert.Contains("[##########----------]", view);
        Assert.Contains("50%", view);
        Assert.Contains("0.5 MiB/s", view);
        Assert.Contains("ETA 0:00:02", view);
    }

    [Fact]
    public void DownloadingShowsActiveItagAndMuxingShowsStageWithoutItag()
    {
        var id = Id("dQw4w9WgXcQ");
        var tail = DownloadProgressDisplay.Render(Batch([
            new(id, DownloadState.Downloading, 3_000, 4_000, ActiveItag: 251)
        ]), true);
        Assert.Contains("itag 251", tail);
        Assert.Contains("[###############-----]", tail);

        var muxing = DownloadProgressDisplay.Render(Batch([
            new(id, DownloadState.Muxing, 3_000, 4_000, ActiveItag: 251)
        ]), true);
        Assert.Contains("Muxing", muxing);
        Assert.DoesNotContain("itag", muxing);
    }

    [Fact]
    public void BatchShowsConcurrentRowsAndIndeterminateTotals()
    {
        var first = Id("dQw4w9WgXcQ");
        var second = Id("aaaaaaaaaaa");
        var view = DownloadProgressDisplay.Render(Batch([
            new(first, DownloadState.Downloading, 512, null),
            new(second, DownloadState.Resolving),
            new(first, DownloadState.Downloading, 256, 1024),
            new(Id("bbbbbbbbbbb"), DownloadState.Pending)
        ]), false, knownTotal: 4);

        Assert.Contains("Downloads 0/4", view);
        Assert.Contains("dQw4w9WgXcQ  0.5 KiB  [>-------------------]", view);
        Assert.Contains("aaaaaaaaaaa  Resolving", view);
        Assert.Contains("dQw4w9WgXcQ (#2)", view);
        Assert.DoesNotContain("bbbbbbbbbbb", view);
    }

    [Fact]
    public void CompletedJobsDoNotAccumulateRowsAndUnknownBatchStaysIndeterminate()
    {
        var id = Id("dQw4w9WgXcQ");
        var view = DownloadProgressDisplay.Render(new(DownloadState.Downloading, 100, null, 1, 0, 0, null,
            [new(id, DownloadState.Completed, 100, 100)]), false);
        Assert.StartsWith("Downloads 1/?", view);
        Assert.DoesNotContain(id.Value, view);
    }

    private static DownloadBatchProgress Batch(IReadOnlyList<DownloadProgress> items) =>
        new(DownloadState.Downloading, 0, null, 0, 0, items.Count, null, items);
}
