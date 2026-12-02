using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Spectre.Console;
using Spectre.Console.Rendering;
using Xunit;
using YoutubeAPI.Cli;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Downloads;

namespace YoutubeAPI.Tests.Cli;

public sealed class AutoModeTests
{
    private const string VideoId = "dQw4w9WgXcQ";
    private const string PlaylistId = "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4";
    private const string ChannelId = "UCuAXFkgsw1L7xaCfnd5JJOw";

    [Theory]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/live/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void ClassifyRecognizesVideoTargets(string input, string expectedId)
    {
        var result = TargetClassifier.Classify(input);
        var video = Assert.IsType<AutoTarget.Video>(result);
        Assert.Equal(expectedId, video.Id.Value);
    }

    [Theory]
    [InlineData("PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4")]
    [InlineData("PLxxxxxxxxxxxxxxxx", "PLxxxxxxxxxxxxxxxx")]
    [InlineData("WL", "WL")]
    [InlineData("LL", "LL")]
    [InlineData("https://www.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4")]
    [InlineData("https://music.youtube.com/playlist?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4", "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4")]
    public void ClassifyRecognizesPlaylistTargets(string input, string expectedId)
    {
        var result = TargetClassifier.Classify(input);
        var playlist = Assert.IsType<AutoTarget.Playlist>(result);
        Assert.Equal(expectedId, playlist.Id.Value);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4")]
    public void ClassifyRecognizesAmbiguousVideoAndPlaylistUrls(string input)
    {
        var result = TargetClassifier.Classify(input);
        var pair = Assert.IsType<AutoTarget.VideoAndPlaylist>(result);
        Assert.Equal(VideoId, pair.VideoId.Value);
        Assert.Equal(PlaylistId, pair.PlaylistId.Value);
    }

    [Theory]
    [InlineData("@mkbhd", "@mkbhd")]
    [InlineData("UCuAXFkgsw1L7xaCfnd5JJOw", "UCuAXFkgsw1L7xaCfnd5JJOw")]
    [InlineData("https://www.youtube.com/@mkbhd", "@mkbhd")]
    [InlineData("https://www.youtube.com/@mkbhd/videos", "@mkbhd")]
    [InlineData("https://www.youtube.com/channel/UCuAXFkgsw1L7xaCfnd5JJOw", "UCuAXFkgsw1L7xaCfnd5JJOw")]
    [InlineData("https://www.youtube.com/c/LinusTechTips", "LinusTechTips")]
    [InlineData("https://www.youtube.com/user/mkbhd", "mkbhd")]
    public void ClassifyRecognizesChannelTargets(string input, string expected)
    {
        var result = TargetClassifier.Classify(input);
        var channel = Assert.IsType<AutoTarget.Channel>(result);
        Assert.Equal(expected, channel.Reference.Value);
    }

    [Fact]
    public void ClassifyRecognizesExistingFileTarget()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytapi-classify-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "urls.txt");
            File.WriteAllText(file, "https://www.youtube.com/watch?v=dQw4w9WgXcQ\n");

            var result = TargetClassifier.Classify(file);
            var fileTarget = Assert.IsType<AutoTarget.File>(result);
            Assert.Equal(file, fileTarget.Path);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-valid-target")]
    [InlineData("please")]
    [InlineData("missing-urls.txt")]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://youtube.com.evil.test/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch")]
    [InlineData("https://www.youtube.com/playlist")]
    [InlineData("https://www.youtube.com/results?search_query=test")]
    public void ClassifyRejectsUnrecognizedAndHostileTargets(string input)
    {
        Assert.Throws<ArgumentException>(() => TargetClassifier.Classify(input));
    }

    [Fact]
    public async Task ReadUrlsFileAsyncTrimsAndIgnoresCommentsAndBlankLines()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytapi-urls-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "urls.txt");
            await File.WriteAllTextAsync(file, """
                # comment line

                  dQw4w9WgXcQ  
                # another comment
                https://www.youtube.com/watch?v=9bZkp7q19f0&list=PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4
                https://www.youtube.com/playlist?list=PLxxxxxxxxxxxxxxxx
                """);

            var lines = await TargetClassifier.ReadUrlsFileAsync(file, CancellationToken.None);
            Assert.Equal(3, lines.Length);
            Assert.Equal("dQw4w9WgXcQ", lines[0]);
            Assert.True(DownloadTargets.HasAmbiguousTargets(lines));

            Assert.False(DownloadTargets.HasAmbiguousTargets([lines[0], lines[2]]));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ReadUrlsFileAsyncThrowsWhenEmptyOrCommentsOnly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ytapi-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "empty.txt");
            await File.WriteAllTextAsync(file, "# just comments\n\n   \n");
            await Assert.ThrowsAsync<ArgumentException>(() => TargetClassifier.ReadUrlsFileAsync(file, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task BareRootCommandShowsHelpWithZeroExitCode()
    {
        using var cli = new IsolatedCli();
        var bare = await cli.Run();
        var explicitHelp = await cli.Run("--help");

        Assert.Equal(0, bare.ExitCode);
        Assert.Equal(0, explicitHelp.ExitCode);
        Assert.Contains("target", explicitHelp.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("download", bare.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("video", bare.Stdout, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ")]
    [InlineData("@mkbhd")]
    [InlineData("--no-interactive", "dQw4w9WgXcQ")]
    public async Task RootTargetFailsFastWhenNonInteractive(params string[] args)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(args);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("interactive", result.Stderr, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ytapi download", result.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RootFileTargetFailsFastWhenNonInteractive()
    {
        using var cli = new IsolatedCli();
        var file = Path.Combine(cli.Root, "urls.txt");
        await File.WriteAllTextAsync(file, "dQw4w9WgXcQ\n");

        var result = await cli.Run(file);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("interactive", result.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("--json")]
    [InlineData("--ndjson")]
    public async Task RootTargetWithMachineFormatEmitsJsonUsageError(string formatFlag)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(formatFlag, VideoId);

        Assert.Equal(2, result.ExitCode);
        using var doc = JsonDocument.Parse(result.Stderr);
        Assert.Equal("UsageError", doc.RootElement.GetProperty("error").GetProperty("type").GetString());
    }

    [Fact]
    public async Task ExtraRootPositionalArgumentIsRejected()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(VideoId, PlaylistId);

        Assert.Equal(2, result.ExitCode);
    }

    [Fact]
    public async Task DownloadPromptCombinedSelectionBuildsExpectedOptions()
    {
        var input = new QueueConsoleInput();
        input.EnqueueKey(ConsoleKey.Enter); // Video + Audio
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Enter); // 1080p
        input.EnqueueText("downloads");
        input.EnqueueKey(ConsoleKey.Enter); // Output directory
        input.EnqueueKey(ConsoleKey.Spacebar); // Download subtitles
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Spacebar); // Download thumbnail
        input.EnqueueKey(ConsoleKey.Enter); // Confirm extras

        using var console = new TestAnsiConsole(input);
        var config = new CliConfig { FfmpegPath = "/custom/ffmpeg" };
        var options = await DownloadPrompt.PromptOptionsAsync(console, config, CancellationToken.None);

        Assert.Equal(DownloadMode.Combined, options.Mode);
        Assert.Equal(1080, options.MaxHeight);
        Assert.Null(options.AudioFormat);
        Assert.Equal("/custom/ffmpeg", options.FfmpegPath);
        Assert.Equal(Path.Combine("downloads", "%(title)s [%(id)s].%(ext)s"), options.OutputTemplate);
        Assert.Equal(["*"], options.SubtitleLanguages);
        Assert.True(options.WriteThumbnail);
        Assert.False(options.EmbedSubtitles);
        Assert.False(options.EmbedThumbnail);
        Assert.Equal(DownloadConflictPolicy.Rename, options.ConflictPolicy);
    }

    [Fact]
    public async Task DownloadPromptAudioOnlySelectionBuildsExpectedOptions()
    {
        var input = new QueueConsoleInput();
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Enter); // Audio only
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Enter); // MP3
        input.EnqueueKey(ConsoleKey.Enter); // Default '.' output directory
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Spacebar); // Embed thumbnail
        input.EnqueueKey(ConsoleKey.Enter);

        using var console = new TestAnsiConsole(input);
        var options = await DownloadPrompt.PromptOptionsAsync(console, new CliConfig(), CancellationToken.None);

        Assert.Equal(DownloadMode.AudioOnly, options.Mode);
        Assert.Null(options.MaxHeight);
        Assert.Equal("mp3", options.AudioFormat);
        Assert.Equal("%(title)s [%(id)s].%(ext)s", options.OutputTemplate);
        Assert.Null(options.SubtitleLanguages);
        Assert.False(options.WriteThumbnail);
        Assert.True(options.EmbedThumbnail);
    }

    [Fact]
    public async Task AutoModeHandlesAmbiguousUrlAndBracketedVideoTitleWithoutCrashing()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {
                  "videoDetails": {
                    "videoId": "dQw4w9WgXcQ",
                    "title": "Song [Official Audio] [4K]",
                    "lengthSeconds": "212",
                    "channelId": "UCuAXFkgsw1L7xaCfnd5JJOw",
                    "author": "Channel [Verified]",
                    "viewCount": "12345",
                    "shortDescription": "Desc",
                    "keywords": ["music"]
                  }
                }
                """, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        using var client = new YouTubeClient(http);

        var input = new QueueConsoleInput();
        input.EnqueueKey(ConsoleKey.Enter); // Ambiguous prompt: "Just this video"
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.DownArrow);
        input.EnqueueKey(ConsoleKey.Enter); // Video menu: "Exit"

        using var console = new TestAnsiConsole(input);
        using var output = new StringWriter();
        var globals = new GlobalOptions(null, "en", "US", 0, null, null, null, null, "text", false, false, false, false, true);
        var classified = TargetClassifier.Classify($"https://www.youtube.com/watch?v={VideoId}&list={PlaylistId}");

        var exitCode = await AutoMode.RunClassifiedAsync(classified, globals, new CliConfig(), client, console, output, CancellationToken.None);
        Assert.Equal(0, exitCode);
        Assert.Contains("Song [Official Audio] [4K]", output.ToString());
        Assert.Contains(VideoId, output.ToString());
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class QueueConsoleInput : IAnsiConsoleInput
    {
        private readonly Queue<ConsoleKeyInfo> _keys = new();

        public void EnqueueKey(ConsoleKey key, char keyChar = '\0')
        {
            if (key == ConsoleKey.Enter && keyChar == '\0') keyChar = '\r';
            if (key == ConsoleKey.Spacebar && keyChar == '\0') keyChar = ' ';
            _keys.Enqueue(new ConsoleKeyInfo(keyChar, key, false, false, false));
        }

        public void EnqueueText(string text)
        {
            foreach (var ch in text)
                _keys.Enqueue(new ConsoleKeyInfo(ch, ConsoleKey.A, false, false, false));
        }

        public bool IsKeyAvailable() => _keys.Count > 0;

        public ConsoleKeyInfo? ReadKey(bool intercept) =>
            _keys.Count > 0 ? _keys.Dequeue() : throw new InvalidOperationException("No more queued test keys.");

        public Task<ConsoleKeyInfo?> ReadKeyAsync(bool intercept, CancellationToken cancellationToken) =>
            Task.FromResult(ReadKey(intercept));
    }

    private sealed class TestAnsiConsole : IAnsiConsole, IDisposable
    {
        private readonly StringWriter _writer = new();
        private readonly IAnsiConsole _inner;

        public TestAnsiConsole(IAnsiConsoleInput input)
        {
            Input = input;
            _inner = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Out = new AnsiConsoleOutput(_writer),
                Ansi = AnsiSupport.Yes,
                ColorSystem = ColorSystemSupport.NoColors,
                Interactive = InteractionSupport.Yes
            });
        }

        public Profile Profile => _inner.Profile;
        public IAnsiConsoleCursor Cursor => _inner.Cursor;
        public IAnsiConsoleInput Input { get; }
        public IExclusivityMode ExclusivityMode => _inner.ExclusivityMode;
        public RenderPipeline Pipeline => _inner.Pipeline;
        public void Clear(bool home) => _inner.Clear(home);
        public void Write(IRenderable renderable) => _inner.Write(renderable);
        public void WriteAnsi(Action<AnsiWriter> action) => _inner.WriteAnsi(action);
        public void Dispose() => _writer.Dispose();
    }

    private sealed class IsolatedCli : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ytapi-auto-tests-" + Guid.NewGuid().ToString("N"));
        private string ConfigHome => Path.Combine(_root, "config");
        public string Root => _root;
        public IsolatedCli() => Directory.CreateDirectory(ConfigHome);

        public async Task<Result> Run(params string[] args)
        {
            var assembly = typeof(Program).Assembly.Location;
            var runtimeConfig = Path.ChangeExtension(typeof(AutoModeTests).Assembly.Location, ".runtimeconfig.json");
            var start = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                WorkingDirectory = _root
            };
            start.ArgumentList.Add("exec");
            start.ArgumentList.Add("--runtimeconfig");
            start.ArgumentList.Add(runtimeConfig);
            start.ArgumentList.Add(assembly);
            foreach (var arg in args)
                start.ArgumentList.Add(arg);
            foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("YT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment[OperatingSystem.IsWindows() ? "APPDATA" : "XDG_CONFIG_HOME"] = ConfigHome;
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                await process.WaitForExitAsync();
                throw new TimeoutException("ytapi subprocess timed out");
            }
            return new Result(process.ExitCode, await stdout, await stderr);
        }

        public void Dispose()
        {
            try { Directory.Delete(_root, true); } catch (DirectoryNotFoundException) { }
        }
    }

    private sealed record Result(int ExitCode, string Stdout, string Stderr);
}
