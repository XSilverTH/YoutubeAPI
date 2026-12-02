using YoutubeAPI.Downloads;
using YoutubeAPI.Models.Streams;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class FfmpegProcessTests
{
    [Fact]
    public void FindUsesExplicitPathContainingSpaces()
    {
        if (OperatingSystem.IsWindows()) return;
        using var executable = new FakeExecutable("exit 0\n");

        Assert.Equal(executable.Path, Ffmpeg.Find(executable.Path));
    }

    [Fact]
    public async Task RunAsyncInvokesConfiguredExecutableWithLiteralArguments()
    {
        if (OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var argumentLog = System.IO.Path.Combine(directory.Path, "captured arguments.txt");
        using var executable = new FakeExecutable($"printf '%s\\n' \"$@\" > '{argumentLog}'\nexit 0\n");
        var input = System.IO.Path.Combine(directory.Path, "source video.mp4");
        var subtitle = System.IO.Path.Combine(directory.Path, "captions file.srt");
        var output = System.IO.Path.Combine(directory.Path, "final output.mp4");
        var selection = new MediaSelection([new AudioStreamInfo(140, "url", "mp4", "audio/mp4", 128_000, null, null, "mp4a", 48000, 2, "high")], "mp4", true);

        await Ffmpeg.RunAsync(executable.Path, selection, [input], [(subtitle, "en")], null, output,
            new() { Mode = DownloadMode.AudioOnly }, CancellationToken.None);

        var args = await File.ReadAllLinesAsync(argumentLog);
        Assert.Contains(input, args);
        Assert.Contains(subtitle, args);
        Assert.Equal(output, args[^1]);
    }

    [Fact]
    public async Task RunAsyncReportsFailureAndCapturedStandardError()
    {
        if (OperatingSystem.IsWindows()) return;
        using var executable = new FakeExecutable("echo 'useful failure detail' >&2\nexit 7\n");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Ffmpeg.RunAsync(executable.Path,
            new MediaSelection([], "mp4", true), [], [], null, "output.mp4", new(), CancellationToken.None));

        Assert.Contains("7", error.Message);
        Assert.Contains("useful failure detail", error.Message);
    }

    [Fact]
    public async Task RunAsyncCancellationTerminatesSubprocess()
    {
        if (OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var started = System.IO.Path.Combine(directory.Path, "started marker");
        using var executable = new FakeExecutable($"touch '{started}'\nwhile :; do sleep 1; done\n");
        using var cancellation = new CancellationTokenSource();
        var run = Ffmpeg.RunAsync(executable.Path, new MediaSelection([], "mp4", true), [], [], null,
            "output.mp4", new(), cancellation.Token);

        try
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (!File.Exists(started) && DateTime.UtcNow < deadline) await Task.Delay(20);
            Assert.True(File.Exists(started), "The fake process did not start.");
        }
        finally
        {
            cancellation.Cancel();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    private sealed class FakeExecutable : IDisposable
    {
        private readonly TemporaryDirectory _directory = new();
        public string Path { get; }

        public FakeExecutable(string body)
        {
            if (OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Fake executables require Unix file permissions.");

            Path = System.IO.Path.Combine(_directory.Path, "fake ffmpeg");
            File.WriteAllText(Path, "#!/bin/sh\n" + body);
            File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        public void Dispose() => _directory.Dispose();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "youtube api ffmpeg " + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
