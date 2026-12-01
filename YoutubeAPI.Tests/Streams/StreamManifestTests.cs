using YoutubeAPI.Models.Streams;
using Xunit;

namespace YoutubeAPI.Tests.Streams;

public class StreamManifestTests
{
    [Fact]
    public void SelectsCorrectQualityAndAudioStreams()
    {
        var video1080 = new VideoStreamInfo(
            137, "https://googlevideo.com/1080", "mp4", "video/mp4", 4000000, 50000000, "avc1.640028",
            1920, 1080, 30, "1080p", "avc1");

        var video720 = new VideoStreamInfo(
            136, "https://googlevideo.com/720", "mp4", "video/mp4", 2000000, 25000000, "avc1.4d401f",
            1280, 720, 30, "720p", "avc1");

        var video480 = new VideoStreamInfo(
            135, "https://googlevideo.com/480", "mp4", "video/mp4", 1000000, 12000000, "avc1.4d401f",
            854, 480, 30, "480p", "avc1");

        var audioOpus = new AudioStreamInfo(
            251, "https://googlevideo.com/audio-opus", "webm", "audio/webm", 160000, 2000000, "opus",
            "opus", 48000, 2, "AUDIO_QUALITY_MEDIUM");

        var audioAac = new AudioStreamInfo(
            140, "https://googlevideo.com/audio-aac", "mp4", "audio/mp4", 128000, 1800000, "mp4a.40.2",
            "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_MEDIUM");

        var captions = new[]
        {
            new ClosedCaptionTrack("https://youtube.com/api/timedtext?v=test&fmt=vtt", "en", "English", false)
        };

        var manifest = new StreamManifest(
            [],
            [video1080, video720, video480],
            [audioAac, audioOpus],
            captions,
            TimeSpan.FromMinutes(3));

        // Test Best quality
        var best = manifest.GetVideoStream("Best");
        Assert.NotNull(best);
        Assert.Equal(1080, best.Height);

        // Test 720p preference
        var p720 = manifest.GetVideoStream("720p");
        Assert.NotNull(p720);
        Assert.Equal(720, p720.Height);

        // Test fallback when preferred quality (e.g. 1440p) is unavailable -> falls back to closest <=
        var p1440 = manifest.GetVideoStream("1440p");
        Assert.NotNull(p1440);
        Assert.Equal(1080, p1440.Height);

        // Test Best audio (prefers itag 251 Opus)
        var bestAudio = manifest.GetBestAudioStream();
        Assert.NotNull(bestAudio);
        Assert.Equal(251, bestAudio.Itag);
        Assert.Equal("opus", bestAudio.AudioCodec);

        // Test captions
        Assert.Single(manifest.ClosedCaptions);
        Assert.Equal("en", manifest.ClosedCaptions[0].LanguageCode);
        Assert.Contains("fmt=vtt", manifest.ClosedCaptions[0].Url);
    }

    [Fact]
    public void GetBestAudioStreamPrioritizesDefaultTrackOverDubbedTrack()
    {
        var dubbedOpus = new AudioStreamInfo(
            251, "https://googlevideo.com/dubbed", "webm", "audio/webm", 256000, 3000000, "opus",
            "opus", 48000, 2, "AUDIO_QUALITY_MEDIUM", IsDefault: false, AudioLanguage: "es");

        var originalOpus = new AudioStreamInfo(
            251, "https://googlevideo.com/original", "webm", "audio/webm", 128000, 2000000, "opus",
            "opus", 48000, 2, "AUDIO_QUALITY_MEDIUM", IsDefault: true, AudioLanguage: "en");

        var manifest = new StreamManifest([], [], [dubbedOpus, originalOpus], []);

        var best = manifest.GetBestAudioStream();
        Assert.NotNull(best);
        Assert.True(best.IsDefault);
        Assert.Equal("en", best.AudioLanguage);
        Assert.Equal("https://googlevideo.com/original", best.Url);
    }

    [Fact]
    public void StreamManifestExposesLiveHlsDashAndExpiryMetadata()
    {
        var expiresAt = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
        var availableAt = new DateTimeOffset(2026, 12, 1, 17, 0, 5, TimeSpan.Zero);
        var manifest = new StreamManifest(
            [],
            [],
            [],
            [],
            duration: null,
            expiresAt: expiresAt,
            userAgent: "TestAgent/1.0",
            hlsManifestUrl: "https://manifest.googlevideo.com/api/manifest/hls_variant/expire/1796148000/index.m3u8",
            dashManifestUrl: "https://manifest.googlevideo.com/api/manifest/dash/expire/1796148000/manifest.mpd",
            isLive: true,
            availableAt: availableAt);

        Assert.True(manifest.IsLive);
        Assert.Null(manifest.Duration);
        Assert.Equal(expiresAt, manifest.ExpiresAt);
        Assert.Equal(availableAt, manifest.AvailableAt);
        Assert.Equal("TestAgent/1.0", manifest.UserAgent);
        Assert.Contains("hls_variant", manifest.HlsManifestUrl);
        Assert.Contains("dash", manifest.DashManifestUrl);
    }
}
