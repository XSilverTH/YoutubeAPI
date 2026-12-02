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
