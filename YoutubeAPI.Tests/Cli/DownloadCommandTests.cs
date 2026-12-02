using System.Diagnostics;
using System.Text.Json;
using YoutubeAPI.Cli;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Downloads;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Models.Streams;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Cli;

[CollectionDefinition(nameof(DownloadCommandTests), DisableParallelization = true)]
public sealed class DownloadCommandSerialTests;

[Collection(nameof(DownloadCommandTests))]
public sealed class DownloadCommandTests
{
    private const string Video = "dQw4w9WgXcQ";
    private const string Playlist = "PLxxxxxxxxxxxxxxxx";

    [Fact]
    public async Task AmbiguousPlaylistUrlDefaultsToVideoWithoutPrompt()
    {
        var sources = await DownloadTargets.ResolveAsync(["https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLxxxxxxxxxxxxxxxx"], null,
            null, CancellationToken.None);

        Assert.Single(sources);
        Assert.Equal(Video, sources[0].VideoId?.Value);
        Assert.Null(sources[0].PlaylistId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitPreferenceResolvesAmbiguousUrlWithoutPrompt(bool preferPlaylist)
    {
        var prompts = 0;
        var sources = await DownloadTargets.ResolveAsync(["https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLxxxxxxxxxxxxxxxx"], preferPlaylist,
            (_, _) => { prompts++; return Task.FromResult(!preferPlaylist); }, CancellationToken.None);

        Assert.Equal(0, prompts);
        Assert.Single(sources);
        Assert.Equal(preferPlaylist ? Playlist : Video,
            preferPlaylist ? sources[0].PlaylistId?.Value : sources[0].VideoId?.Value);
    }

    [Fact]
    public async Task PromptIsUsedOnlyForAmbiguousReferences()
    {
        var prompted = new List<string>();
        var sources = await DownloadTargets.ResolveAsync(
            [Video, Playlist, "https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLxxxxxxxxxxxxxxxx"], null,
            (value, _) => { prompted.Add(value); return Task.FromResult(true); }, CancellationToken.None);

        Assert.Single(prompted);
        Assert.Equal(3, sources.Length);
        Assert.Equal(Video, sources[0].VideoId?.Value);
        Assert.Equal(Playlist, sources[1].PlaylistId?.Value);
        Assert.Equal(Playlist, sources[2].PlaylistId?.Value);
    }

    [Fact]
    public async Task StandaloneVideoPlaylistAndMixedReferencesAreResolvedInInputOrder()
    {
        var sources = await DownloadTargets.ResolveAsync(
            [Video, "https://www.youtube.com/playlist?list=PLxxxxxxxxxxxxxxxx", "https://youtu.be/9bZkp7q19f0"], false,
            null, CancellationToken.None);

        Assert.Equal(3, sources.Length);
        Assert.Equal(Video, sources[0].VideoId?.Value);
        Assert.Equal(Playlist, sources[1].PlaylistId?.Value);
        Assert.Equal("9bZkp7q19f0", sources[2].VideoId?.Value);
    }

    [Theory]
    [InlineData("https://youtube.com.evil.test/watch?v=dQw4w9WgXcQ&list=PLxxxxxxxxxxxxxxxx")]
    [InlineData("https://youtube.com@evil.test/watch?v=dQw4w9WgXcQ&list=PLxxxxxxxxxxxxxxxx")]
    public async Task HostileAmbiguousUrlsAreRejected(string input)
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(() => DownloadTargets.ResolveAsync([input], null, null, CancellationToken.None));
    }

    [Fact]
    public async Task DownloadHelpIsAvailableOffline()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("download", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("download", result.Stdout, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("--quality", "not-a-quality")]
    [InlineData("--audio-format", "not-a-format")]
    [InlineData("--concurrency", "0")]
    [InlineData("--playlist", "--no-playlist")]
    [InlineData("--overwrite", "--skip-existing")]
    [InlineData("--video-itag", "0")]
    [InlineData("--video-itag", "-5")]
    [InlineData("--audio-itag", "0")]
    [InlineData("--video-codec", "")]
    [InlineData("--audio-codec", "   ")]
    [InlineData("--audio-only", "--video-codec", "avc1")]
    [InlineData("--audio-only", "--video-itag", "137")]
    [InlineData("--audio-format", "mp3", "--video-codec", "av1")]
    public async Task InvalidDownloadOptionsAreUsageErrorsBeforeNetwork(params string[] extraArgs)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(["download", Video, .. extraArgs]);
        Assert.Equal(2, result.ExitCode);
    }

    [Theory]
    [InlineData("--subtitles")]
    [InlineData("--sub-langs", "en,en-US")]
    public async Task SubtitleFlagsCanPrecedeMultipleTargets(params string[] subtitles)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(["download", .. subtitles, Video, Playlist, "--cookies", cli.ConfigPath]);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Cookie file not found", result.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConfigPathKeyIsAvailableOffline()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("config", "path");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains(cli.ConfigPath, result.Stdout);
    }
    [Fact]
    public async Task FfmpegPathConfigCanBeSetShownAndUnset()
    {
        using var cli = new IsolatedCli();
        var path = Path.Combine(Path.GetTempPath(), "tools", "ffmpeg");
        Assert.Equal(0, (await cli.Run("config", "set", "ffmpeg-path", path)).ExitCode);
        var show = await cli.Run("config", "show");
        Assert.Equal(0, show.ExitCode);
        using (var json = JsonDocument.Parse(show.Stdout))
            Assert.Equal(path, json.RootElement.GetProperty("ffmpegPath").GetString());

        Assert.Equal(0, (await cli.Run("config", "unset", "ffmpeg-path")).ExitCode);
        var after = await cli.Run("config", "show");
        Assert.Equal(0, after.ExitCode);
        using var afterJson = JsonDocument.Parse(after.Stdout);
        Assert.False(afterJson.RootElement.TryGetProperty("ffmpegPath", out _));
    }

    [Fact]
    public async Task JsonOutputIsCompleteAndNdjsonIncludesFailedResultAndExitCode()
    {
        var json = await CaptureOutputAsync("json");
        Assert.Equal(1, json.ExitCode);
        using (var document = JsonDocument.Parse(json.Output))
        {
            Assert.Equal(1, document.RootElement.GetProperty("failed").GetInt32());
            Assert.Equal("Failed", document.RootElement.GetProperty("items")[0].GetProperty("state").GetString());
        }

        var ndjson = await CaptureOutputAsync("ndjson");
        Assert.Equal(1, ndjson.ExitCode);
        var lines = ndjson.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        using var result = JsonDocument.Parse(lines[^1]);
        Assert.Equal("result", result.RootElement.GetProperty("kind").GetString());
        Assert.Equal(1, result.RootElement.GetProperty("result").GetProperty("failed").GetInt32());
        Assert.Contains(lines, line =>
        {
            using var entry = JsonDocument.Parse(line);
            return entry.RootElement.GetProperty("kind").GetString() == "progress";
        });
    }

    private static async Task<(int ExitCode, string Output)> CaptureOutputAsync(string format)
    {
        var oldOut = Console.Out;
        using var writer = new ProgressWriter();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            Console.SetOut(writer);
            var id = VideoId.Parse(Video);
            var batch = new DownloadBatch(Source(id), videoId => new DownloadJob(videoId,
                async (_, token) =>
                {
                    if (format == "ndjson")
                        await writer.FirstLine.Task.WaitAsync(token);
                    throw new InvalidOperationException("deterministic failure");
                }), new DownloadBatchOptions());
            var options = new GlobalOptions(null, "en", "US", 0, null, null, null, null, format,
                false, false, false, true, true);
            var exitCode = await DownloadOutput.RunAsync(batch, options, false, deadline.Token);
            return (exitCode, writer.ToString());
        }
        finally
        {
            Console.SetOut(oldOut);
        }

        static async IAsyncEnumerable<VideoId> Source(VideoId id)
        {
            yield return id;
            await Task.CompletedTask;
        }

    }

    private sealed class ProgressWriter : StringWriter
    {
        internal readonly TaskCompletionSource FirstLine = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            FirstLine.TrySetResult();
        }
    }


    [Theory]
    [InlineData("av1", 399)]
    [InlineData("av01", 399)]
    [InlineData("vp9", 248)]
    [InlineData("avc1", 137)]
    [InlineData("avc", 137)]
    [InlineData("h264", 137)]
    public void VideoCodecFilterSelectsMatchingTrackOverDefaultCodecRanking(string requestedCodec, int expectedItag)
    {
        var manifest = CreateSampleManifest();
        var options = new DownloadOptions { VideoFilter = DownloadCommands.BuildVideoFilter(requestedCodec, null) };

        var selection = MediaSelection.Select(manifest, options, ffmpegAvailable: true);

        Assert.Equal(expectedItag, selection.Streams[0].Itag);
    }

    [Theory]
    [InlineData("aac", 140)]
    [InlineData("mp4a", 140)]
    [InlineData("opus", 251)]
    public void AudioCodecFilterSelectsMatchingAudioTrack(string requestedCodec, int expectedItag)
    {
        var manifest = CreateSampleManifest();
        var options = new DownloadOptions { AudioFilter = DownloadCommands.BuildAudioFilter(requestedCodec, null) };

        var selection = MediaSelection.Select(manifest, options, ffmpegAvailable: true);

        Assert.Equal(expectedItag, selection.Streams[1].Itag);
    }

    [Fact]
    public void ItagFiltersSelectExactVideoAndAudioTracks()
    {
        var manifest = CreateSampleManifest();
        var options = new DownloadOptions
        {
            VideoFilter = DownloadCommands.BuildVideoFilter(null, 137),
            AudioFilter = DownloadCommands.BuildAudioFilter(null, 140)
        };

        var selection = MediaSelection.Select(manifest, options, ffmpegAvailable: true);

        Assert.Equal([137, 140], selection.Streams.Select(s => s.Itag).ToArray());
    }

    private static StreamManifest CreateSampleManifest() => new(
        [],
        [
            new VideoStreamInfo(399, "https://example.invalid/399", "mp4", "video/mp4; codecs=\"av01.0.08M.08\"", 2_000_000, null, "av01.0.08M.08", 1920, 1080, 30, "1080p", "av01.0.08M.08"),
            new VideoStreamInfo(248, "https://example.invalid/248", "webm", "video/webm; codecs=\"vp09.00.40.08\"", 2_500_000, null, "vp09.00.40.08", 1920, 1080, 30, "1080p", "vp09.00.40.08"),
            new VideoStreamInfo(137, "https://example.invalid/137", "mp4", "video/mp4; codecs=\"avc1.640028\"", 3_000_000, null, "avc1.640028", 1920, 1080, 30, "1080p", "avc1.640028")
        ],
        [
            new AudioStreamInfo(251, "https://example.invalid/251", "webm", "audio/webm; codecs=\"opus\"", 160_000, null, "opus", "opus", 48000, 2, "AUDIO_QUALITY_MEDIUM"),
            new AudioStreamInfo(140, "https://example.invalid/140", "mp4", "audio/mp4; codecs=\"mp4a.40.2\"", 128_000, null, "mp4a.40.2", "mp4a.40.2", 44100, 2, "AUDIO_QUALITY_MEDIUM")
        ],
        [],
        TimeSpan.FromMinutes(3),
        DateTimeOffset.UtcNow.AddHours(1),
        "test-agent");

    [Theory]
    [InlineData("--json")]
    [InlineData("--ndjson")]
    public async Task OutputFlagsAreAcceptedByDownloadParser(string flag)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(flag, "download", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("download", result.Stdout, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class IsolatedCli : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ytapi-download-tests-" + Guid.NewGuid().ToString("N"));
        private string ConfigHome => Path.Combine(_root, "config");
        public string ConfigPath => Path.Combine(ConfigHome, "ytapi", "config.json");
        public IsolatedCli() => Directory.CreateDirectory(ConfigHome);

        public async Task<Result> Run(params string[] args)
        {
            var assembly = typeof(Program).Assembly.Location;
            var runtimeConfig = Path.ChangeExtension(typeof(DownloadCommandTests).Assembly.Location, ".runtimeconfig.json");
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, WorkingDirectory = _root };
            start.ArgumentList.Add("exec"); start.ArgumentList.Add("--runtimeconfig"); start.ArgumentList.Add(runtimeConfig); start.ArgumentList.Add(assembly);
            foreach (var arg in args) start.ArgumentList.Add(arg);
            foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("YT_", StringComparison.OrdinalIgnoreCase)).ToArray()) start.Environment.Remove(key);
            start.Environment[OperatingSystem.IsWindows() ? "APPDATA" : "XDG_CONFIG_HOME"] = ConfigHome;
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { process.Kill(true); await process.WaitForExitAsync(); throw new TimeoutException("ytapi subprocess timed out"); }
            return new Result(process.ExitCode, await stdout, await stderr);
        }

        public void Dispose() { try { Directory.Delete(_root, true); } catch (DirectoryNotFoundException) { } }
    }

    private sealed record Result(int ExitCode, string Stdout, string Stderr);
}
