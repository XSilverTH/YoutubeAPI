using System.Diagnostics;
using System.Text.Json;
using YoutubeAPI.Cli;
using Xunit;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Tests.Cli;

public sealed class CliCommandTests
{
    [Theory]
    [InlineData("--json", "json")]
    [InlineData("--ndjson", "ndjson")]
    [InlineData("--text", "Format: text")]
    [InlineData("--table", "Format: text")]
    public async Task ExplicitFormatFlagsOverrideEnvironment(string flag, string expected)
    {
        using var cli = new IsolatedCli();
        cli.Set("YT_FORMAT", "ndjson");
        var result = await cli.Run(flag, "config", "show");
        Assert.Equal(0, result.ExitCode);
        if (expected == "json" || expected == "ndjson")
        {
            using var json = JsonDocument.Parse(result.Stdout);
            Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
        }
        else
            Assert.Contains(expected, result.Stdout, StringComparison.OrdinalIgnoreCase);
    }


    [Fact]
    public async Task ConfigurationPrecedenceIsFlagThenEnvironmentThenSavedConfig()
    {
        using var cli = new IsolatedCli();
        Assert.Equal(0, (await cli.Run("config", "set", "hl", "de")).ExitCode);
        var saved = await cli.Run("--pretty", "config", "show");
        using (var savedJson = JsonDocument.Parse(saved.Stdout))
            Assert.Equal("de", savedJson.RootElement.GetProperty("hl").GetString());
        Assert.Contains("\n  \"hl\"", saved.Stdout);
        cli.Set("YT_HL", "fr");
        var env = await cli.Run("config", "show");
        using (var envJson = JsonDocument.Parse(env.Stdout))
            Assert.Equal("fr", envJson.RootElement.GetProperty("hl").GetString());
        Assert.Equal(0, env.ExitCode);
        var flag = await cli.Run("--hl", "it", "config", "show");
        using (var flagJson = JsonDocument.Parse(flag.Stdout))
            Assert.Equal("it", flagJson.RootElement.GetProperty("hl").GetString());
        var pretty = await cli.Run("--pretty", "config", "show");
        using (var prettyJson = JsonDocument.Parse(pretty.Stdout))
            Assert.Equal("fr", prettyJson.RootElement.GetProperty("hl").GetString());
    }

    [Fact]
    public async Task ConfigPersistsValuesAndOnlyShowsCookiePath()
    {
        using var cli = new IsolatedCli();
        var cookiePath = Path.Combine(cli.Root, "cookies.txt");
        await File.WriteAllTextAsync(cookiePath, "cookie contents secret");
        Assert.Equal(0, (await cli.Run("config", "set", "cookies", cookiePath)).ExitCode);
        Assert.Equal(0, (await cli.Run("config", "set", "hl", "fr")).ExitCode);
        var show = await cli.Run("config", "show");
        Assert.Equal(0, show.ExitCode);
        using var shown = JsonDocument.Parse(show.Stdout);
        Assert.Equal(cookiePath, shown.RootElement.GetProperty("cookies").GetString());
        Assert.DoesNotContain("cookie contents secret", show.Stdout);
        var path = await cli.Run("--text", "config", "path");
        Assert.Equal(0, path.ExitCode);
        Assert.Equal(cli.ConfigPath, path.Stdout.Trim());
        Assert.Equal(0, (await cli.Run("config", "unset", "cookies")).ExitCode);
        var after = await cli.Run("config", "show");
        Assert.DoesNotContain(cookiePath, after.Stdout);
    }

    [Fact]
    public async Task InvalidConfigSetDoesNotMutateSavedConfig()
    {
        using var cli = new IsolatedCli();
        Assert.Equal(0, (await cli.Run("config", "set", "hl", "fr")).ExitCode);
        var before = File.ReadAllText(cli.ConfigPath);
        var invalid = await cli.Run("config", "set", "format", "bogus");
        Assert.Equal(2, invalid.ExitCode);
        Assert.Equal(before, File.ReadAllText(cli.ConfigPath));
        var conflicts = await cli.Run("--json", "--text", "config", "set", "hl", "it");
        Assert.Equal(2, conflicts.ExitCode);
        Assert.Equal(before, File.ReadAllText(cli.ConfigPath));
    }

    [Theory]
    [InlineData("--json", "--text")]
    [InlineData("--format", "json", "--ndjson")]
    public async Task ConflictingOutputFlagsAreUsageErrors(params string[] flags)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(flags.Concat(["config", "show"]).ToArray());
        Assert.Equal(2, result.ExitCode);
    }

    [Theory]
    [InlineData("search", "term", "--limit", "2", "--all")]
    [InlineData("search", "term", "--pages", "0")]
    [InlineData("search", "term", "--limit", "0")]
    [InlineData("search", "term", "--continuation", " ")]
    [InlineData("search", "--limit", "2", "suggestions", "query")]
    [InlineData("search", "--kind", "video", "suggestions", "query")]
    [InlineData("account", "history", "--limit", "2", "clear", "--yes")]
    [InlineData("channel", "featured-channels", "@creator", "--pages", "2", "--all")]
    public async Task InvalidPaginationIsRejectedOffline(params string[] args)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(args);
        Assert.Equal(2, result.ExitCode);
        var offendingOption = args.First(arg => arg.StartsWith("--", StringComparison.Ordinal));
        Assert.Contains(offendingOption, result.Stderr, StringComparison.OrdinalIgnoreCase);
    }
    [Theory]
    [InlineData("video", "rate", "dQw4w9WgXcQ", "7")]
    [InlineData("video", "comments", "replies")]
    [InlineData("video", "comments", "replies", "token", "--video", "dQw4w9WgXcQ", "--comment", "comment-id")]
    [InlineData("video", "comments", "replies", "not-a-valid-continuation")]
    public async Task InvalidNumericEnumsAndReplySourcesAreRejected(params string[] args)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run(args);
        Assert.Equal(2, result.ExitCode);
        Assert.NotEmpty(result.Stderr);
    }
    [Fact]
    public async Task PlaylistCreateAcceptsMultipleVideoIdsBeforeAuthenticationFailure()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("playlist", "create", "title", "--videos", "dQw4w9WgXcQ", "abcdefghijk", "--cookies", cli.CookieSentinel);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Cookie file not found", result.Stderr, StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task StoryboardHelpExposesInspectionAndDownloadCommands()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("video", "storyboards", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("info", result.Stdout);
        Assert.Contains("sheet", result.Stdout);
        Assert.Contains("preview", result.Stdout);
        Assert.Contains("archive", result.Stdout);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("-1")]
    [InlineData("0:60")]
    [InlineData("1:60:00")]
    [InlineData("99999999999999999999999")]
    public async Task StoryboardPreviewRejectsInvalidTimestampsBeforeNetwork(string timestamp)
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("video", "storyboards", "preview", "dQw4w9WgXcQ", timestamp);
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Timestamp must be", result.Stderr);
    }

    [Theory]
    [InlineData("90.5", 90.5)]
    [InlineData("1:30.5", 90.5)]
    [InlineData("1:02:03", 3723)]
    public void StoryboardPreviewParsesSecondsAndClockTimes(string input, double seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), YoutubeAPI.Cli.Commands.StoryboardCommands.ParseTimestamp(input));

    [Fact]
    public async Task HelpDocumentsMigrationAndPaginationIsScoped()
    {
        using var cli = new IsolatedCli();
        var root = await cli.Run("--help");
        Assert.Equal(0, root.ExitCode);
        Assert.Contains("config", root.Stdout);
        Assert.Contains("video", root.Stdout);
        Assert.Contains("channel", root.Stdout);
        Assert.Contains("download", root.Stdout);
        var paginated = await cli.Run("search", "--help");
        Assert.Contains("--limit", paginated.Stdout);
        var notPaginated = await cli.Run("config", "show", "--help");
        Assert.DoesNotContain("--limit", notPaginated.Stdout);
    }

    [Theory]
    [InlineData("account", "history", "clear")]
    [InlineData("playlist", "delete", "PLxxxxxxxxxxxxxxxx")]
    [InlineData("video", "comments", "delete", "dQw4w9WgXcQ", "comment-id")]
    public async Task DestructiveCommandsRequireYesWhenNonInteractive(params string[] args)
    {
        using var cli = new IsolatedCli();
        var blocked = await cli.Run(args);
        Assert.Equal(2, blocked.ExitCode);
        Assert.Contains("--yes", blocked.Stderr, StringComparison.OrdinalIgnoreCase);
        var confirmed = await cli.Run(args.Concat(["--yes", "--cookies", cli.CookieSentinel]).ToArray());
        Assert.Equal(2, confirmed.ExitCode);
        Assert.Contains("Cookie file not found", confirmed.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FeaturedChannelsRequiresExactlyOneSourceAndOnlyResumesItsOwnTokens()
    {
        using var cli = new IsolatedCli();
        const string channel = "UCBR8-60-B28hp2BmDPdntcQ";
        var token = new FeaturedChannelsContinuation(channel, [new("next-shelf", null)]).Export();

        var missing = await cli.Run("channel", "featured-channels");
        Assert.Equal(2, missing.ExitCode);
        Assert.Contains("Channel reference is required", missing.Stderr, StringComparison.Ordinal);

        var conflicting = await cli.Run("channel", "featured-channels", channel, "--continuation", token);
        Assert.Equal(2, conflicting.ExitCode);
        Assert.Contains("Channel reference cannot be specified", conflicting.Stderr, StringComparison.Ordinal);

        var wrongRouteToken = new ChannelPlaylistsContinuation("next-playlists", channel).Export();
        var wrongRoute = await cli.Run("channel", "featured-channels", "--continuation", wrongRouteToken);
        Assert.Equal(2, wrongRoute.ExitCode);
        Assert.Contains("Invalid continuation route", wrongRoute.Stderr, StringComparison.Ordinal);

        var resumed = await cli.Run("channel", "featured-channels", "--continuation", token, "--cookies", cli.CookieSentinel);
        Assert.Equal(2, resumed.ExitCode);
        Assert.Contains("Cookie file not found", resumed.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VideoInteractiveHelpDocumentsSaveOptions()
    {
        using var cli = new IsolatedCli();
        var result = await cli.Run("video", "interactive", "--help");
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("interactive", result.Stdout, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--save", result.Stdout);
        Assert.Contains("--no-images", result.Stdout);
    }

    private sealed class IsolatedCli : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "ytapi-cli-tests-" + Guid.NewGuid().ToString("N"));
        private readonly Dictionary<string, string> _environment = new(StringComparer.OrdinalIgnoreCase);
        public string Root => _root;
        public string ConfigPath => Path.Combine(_root, "config", "ytapi", "config.json");
        public string CookieSentinel => Path.Combine(_root, "invalid-cookie-sentinel.txt");
        private string ConfigHome => Path.Combine(_root, "config");
        public IsolatedCli() => Directory.CreateDirectory(ConfigHome);
        public void Set(string name, string value) => _environment[name] = value;
        public async Task<Result> Run(params string[] args)
        {
            var assembly = typeof(Program).Assembly.Location;
            var runtimeConfig = Path.ChangeExtension(typeof(CliCommandTests).Assembly.Location, ".runtimeconfig.json");
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, WorkingDirectory = _root };
            start.ArgumentList.Add("exec"); start.ArgumentList.Add("--runtimeconfig"); start.ArgumentList.Add(runtimeConfig); start.ArgumentList.Add(assembly);
            foreach (var arg in args) start.ArgumentList.Add(arg);
            foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("YT_", StringComparison.OrdinalIgnoreCase)).ToArray()) start.Environment.Remove(key);
            start.Environment[OperatingSystem.IsWindows() ? "APPDATA" : "XDG_CONFIG_HOME"] = ConfigHome;
            foreach (var (key, value) in _environment) start.Environment[key] = value;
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
