using Xunit;
using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Streams;

namespace YoutubeAPI.Tests.Downloads;

public class MediaFormatsTests
{
    [Fact]
    public void SelectAudioUsesNativeExtensionWithoutFfmpeg()
    {
        var manifest = Manifest(audio: [Audio("webm", "opus", 128_000)]);
        var selected = MediaSelection.Select(manifest, new() { Mode = DownloadMode.AudioOnly }, false);
        Assert.Equal("webm", selected.Extension);
        Assert.False(selected.NeedsFfmpeg);
    }

    [Fact]
    public void SelectRequestedAudioFormatRequiresFfmpeg()
    {
        var manifest = Manifest(audio: [Audio("mp4", "mp4a", 128_000)]);
        var selected = MediaSelection.Select(manifest, new() { Mode = DownloadMode.AudioOnly, AudioFormat = "mp3" }, true);
        Assert.Equal("mp3", selected.Extension);
        Assert.True(selected.NeedsFfmpeg);
        Assert.Throws<InvalidOperationException>(() => MediaSelection.Select(manifest, new() { Mode = DownloadMode.AudioOnly, AudioFormat = "mp3" }, false));
    }

    [Fact]
    public void SelectCombinedPairsRequireFfmpegAndHonorHeightCap()
    {
        var manifest = Manifest(video: [Video("webm", 1080, 1_000_000), Video("mp4", 720, 700_000)], audio: [Audio("mp4", "mp4a", 128_000)]);
        var selected = MediaSelection.Select(manifest, new() { MaxHeight = 720 }, true);
        Assert.Equal("mp4", selected.Extension);
        Assert.True(selected.NeedsFfmpeg);
        Assert.Equal(720, ((IVideoStreamInfo)selected.Streams[0]).Height);
        Assert.Throws<InvalidOperationException>(() => MediaSelection.Select(manifest, new() { MaxHeight = 360 }, false));
        Assert.Throws<InvalidOperationException>(() => MediaSelection.Select(manifest, new() { MaxHeight = 720, AllowMuxedFallback = false }, false));
    }

    [Fact]
    public void SelectUsesMuxedFallbackWhenAdaptiveAudioIsFilteredOut()
    {
        var manifest = Manifest(video: [Video("webm", 720, 1_000_000)],
            audio: [Audio("mp4", "mp4a", 128_000)],
            muxed: [new(18, "url", "mp4", "video/mp4", 800_000, null, null, 640, 360, 30, "360p", "avc1", "mp4a", 44100, 2, "medium")]);
        var selected = MediaSelection.Select(manifest, new()
        {
            AllowMuxedFallback = true,
            AudioFilter = stream => stream.Itag == 18
        }, false);
        Assert.Single(selected.Streams);
        Assert.Equal(18, selected.Streams[0].Itag);
    }

    [Fact]
    public void SelectPrefersEfficientCodecAfterDisplayQualityAndHonorsFilters()
    {
        var manifest = Manifest(
            video:
            [
                new(137, "url", "mp4", "video/mp4", 60_571_581, null, null, 1920, 1080, 60, "1080p60", "avc1"),
                new(399, "url", "mp4", "video/mp4", 28_870_000, null, null, 1920, 1080, 60, "1080p60", "av01"),
                new(248, "url", "webm", "video/webm", 20_000_000, null, null, 2560, 1440, 30, "1440p", "vp09"),
                new(303, "url", "webm", "video/webm", 20_000_000, null, null, 1920, 1080, 120, "1080p120", "vp09")
            ],
            audio: [new(251, "url", "webm", "audio/webm", 3_488_649, null, null, "opus", 48000, 2, "high")]);

        var selected = MediaSelection.Select(manifest, new(), true);
        Assert.Equal(248, selected.Streams[0].Itag); // Higher resolution wins over codec efficiency.
        Assert.Equal(251, selected.Streams[1].Itag);

        var sameQuality = Manifest(
            video:
            [
                new(137, "url", "mp4", "video/mp4", 60_571_581, null, null, 1920, 1080, 60, "1080p60", "avc1"),
                new(399, "url", "mp4", "video/mp4", 28_870_000, null, null, 1920, 1080, 60, "1080p60", "av01")
            ],
            audio: [new(251, "url", "webm", "audio/webm", 3_488_649, null, null, "opus", 48000, 2, "high")]);
        Assert.Equal(399, MediaSelection.Select(sameQuality, new(), true).Streams[0].Itag);
        Assert.Equal(303, MediaSelection.Select(manifest, new() { VideoFilter = stream => stream.Itag is 303 or 137 }, true).Streams[0].Itag);
        Assert.Equal(137, MediaSelection.Select(sameQuality, new() { VideoFilter = stream => stream.Itag == 137 }, true).Streams[0].Itag);
        Assert.Equal(720, ((IVideoStreamInfo)MediaSelection.Select(
            Manifest(video: [Video("mp4", 1080, 1_000_000), Video("mp4", 720, 700_000)], audio: [Audio("mp4", "mp4a", 128_000)]),
            new() { MaxHeight = 720 }, true).Streams[0]).Height);
    }

    [Fact]
    public void BuildArgumentsMapsStreamsAndTranscodesRequestedAudio()
    {
        var selection = new MediaSelection([Audio("mp4", "mp4a", 128_000)], "mp3", true);
        var args = Ffmpeg.BuildArguments(selection, ["input.m4a"], [], null, "output.mp3", new() { Mode = DownloadMode.AudioOnly, AudioFormat = "mp3" });
        Assert.Contains("-map", args);
        Assert.Contains("0:a:0", args);
        Assert.Contains("libmp3lame", args);
        Assert.Equal("output.mp3", args[^1]);
    }

    private static StreamManifest Manifest(IReadOnlyList<VideoStreamInfo>? video = null, IReadOnlyList<AudioStreamInfo>? audio = null, IReadOnlyList<MuxedStreamInfo>? muxed = null) =>
        new(muxed ?? [], video ?? [], audio ?? [], []);

    private static VideoStreamInfo Video(string container, int height, long bitrate) =>
        new(137, "url", container, $"video/{container}", bitrate, null, null, 1920, height, 30, $"{height}p", "avc1");

    private static AudioStreamInfo Audio(string container, string codec, long bitrate) =>
        new(140, "url", container, $"audio/{container}", bitrate, null, null, codec, 48000, 2, "high");
}
