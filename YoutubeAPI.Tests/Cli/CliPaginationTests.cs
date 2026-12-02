using System.Text.Json;
using System.Text.Json.Serialization;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Models.Continuations;
using Xunit;

namespace YoutubeAPI.Tests.Cli;
[CollectionDefinition("CLI console output", DisableParallelization = true)]
public sealed class CliConsoleScope
{
    public const string Name = "CLI console output";
}

[Collection(CliConsoleScope.Name)]
public sealed partial class CliPaginationTests
{
    [Fact]
    public async Task LimitAcrossPagesFetchesOnlyAsManyItemsAsNeeded()
    {
        var pages = new Queue<Page<string, Token>>(
        [new Page<string, Token>(["one", "two"], new Token("next")), new Page<string, Token>(["three"], null)]);
        var calls = new List<string?>();
        var output = await Capture(async () => await Run(
            new PaginationOptions(null, false, 3, 1, false),
            () => { calls.Add(null); return Task.FromResult(pages.Dequeue()); },
            token => { calls.Add(token.Value); return Task.FromResult(pages.Dequeue()); }));

        Assert.Equal(new string?[] { null, "next" }, calls);
        Assert.Equal(["\"one\"", "\"two\"", "\"three\""], Lines(output));
    }

    [Fact]
    public async Task ExactLimitBoundaryExportsNextContinuationWithoutFetchingIt()
    {
        var calls = 0;
        var output = await Capture(async () => await Run(
            new PaginationOptions(null, false, 2, 1, false),
            () => { calls++; return Task.FromResult(new Page<string, Token>(["one", "two"], new Token("next"))); },
            _ => { calls++; throw new InvalidOperationException("Unexpected fetch"); }));

        Assert.Equal(1, calls);
        Assert.Equal(["\"one\"", "\"two\"", "{\"$continuation\":\"next\"}"], Lines(output));
    }

    [Fact]
    public async Task MidPageTruncationDoesNotExportMisleadingContinuation()
    {
        var calls = 0;
        var output = await Capture(async () => await Run(
            new PaginationOptions(null, false, 1, 1, false),
            () => { calls++; return Task.FromResult(new Page<string, Token>(["one", "two"], new Token("next"))); },
            _ => throw new InvalidOperationException("Unexpected fetch")));

        Assert.Equal(1, calls);
        Assert.Equal(["\"one\""], Lines(output));
    }

    [Theory]
    [InlineData(1, false, 1)]
    [InlineData(2, false, 2)]
    [InlineData(1, true, 3)]
    public async Task DefaultPagesAndAllControlPageFetching(int pageCount, bool all, int expectedFetched)
    {
        var calls = 0;
        var output = await Capture(async () => await Run(
            new PaginationOptions(null, false, null, pageCount, all),
            () => { calls++; return Task.FromResult(new Page<string, Token>([$"p{calls}"], new Token($"t{calls}"))); },
            _ => { calls++; return Task.FromResult(new Page<string, Token>([$"p{calls}"], calls == 3 ? null : new Token($"t{calls}"))); }));
        var lines = Lines(output);
        Assert.Equal(Enumerable.Range(1, expectedFetched).Select(index => $"\"p{index}\""), lines.Take(expectedFetched));
        Assert.Equal(expectedFetched + (expectedFetched == 3 ? 0 : 1), lines.Length);
        if (expectedFetched == 3)
            return;
        using var control = JsonDocument.Parse(lines[^1]);
        Assert.Equal($"t{expectedFetched}", control.RootElement.GetProperty("$continuation").GetString());
    }

    [Fact]
    public async Task ExplicitInitialContinuationDispatchesToTypedNextFetcher()
    {
        var firstCalls = 0;
        var received = "";
        var output = await Capture(async () => await Run(
            new PaginationOptions("start", true, null, 1, false),
            () => { firstCalls++; throw new InvalidOperationException("First-page fetch was used"); },
            token => { received = token.Value; return Task.FromResult(new Page<string, Token>(["item"], null)); },
            new Token("typed-start")));

        Assert.Equal(0, firstCalls);
        Assert.Equal("typed-start", received);
        Assert.Equal(["\"item\""], Lines(output));
    }

    [Fact]
    public async Task PrettyOptionStillWritesOneCompactNdjsonItemPerLine()
    {
        var output = await Capture(async () => await Run(
            new PaginationOptions(null, false, null, 1, false),
            () => Task.FromResult(new Page<TestItem, Token>([new TestItem("first", 1), new TestItem("second", 2)], null)),
            _ => throw new InvalidOperationException("Unexpected fetch"), pretty: true));

        Assert.Equal(
            ["{\"name\":\"first\",\"count\":1}", "{\"name\":\"second\",\"count\":2}"],
            Lines(output));
    }

    [Fact]
    public void SuggestionsKeepEmbeddedControlsOnOneLine()
    {
        using var writer = new StringWriter();
        TableFormatter.RenderSuggestions(["first\nsecond\u001b[31m", "third"], writer);

        Assert.Equal($"first second [31m{Environment.NewLine}third{Environment.NewLine}", writer.ToString());
    }

    private static async Task<string> Capture(Func<Task> action)
    {
        var original = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try { await action(); return writer.ToString(); }
        finally { Console.SetOut(original); }
    }

    private static string[] Lines(string output) => output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static Task Run(
        PaginationOptions pagination,
        Func<Task<Page<string, Token>>> first,
        Func<Token, Task<Page<string, Token>>> next,
        Token? initial = null) => OutputFormatter.ExecuteCollectionAsync(
            Options(), pagination,
            _ => first(), (token, _) => next(token), initial,
            CliJsonContext.Default.PageEnvelopeString, CliJsonContext.Default.String,
            (_, _, _) => { }, token => token.Value, CancellationToken.None);

    private static Task Run(
        PaginationOptions pagination,
        Func<Task<Page<TestItem, Token>>> first,
        Func<Token, Task<Page<TestItem, Token>>> next,
        bool pretty) => OutputFormatter.ExecuteCollectionAsync(
            Options(pretty), pagination,
            _ => first(), (token, _) => next(token), null,
            CliJsonContext.Default.PageEnvelopeTestItem, CliJsonContext.Default.TestItem,
            (_, _, _) => { }, token => token.Value, CancellationToken.None);

    private static GlobalOptions Options(bool pretty = false) =>
        new(null, "en", "US", 0, null, null, null, null, "ndjson", pretty, false, false, false, true);

    private sealed record Token(string Value);
    private sealed record TestItem(string Name, int Count);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(PageEnvelope<string>))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(PageEnvelope<TestItem>))]
    [JsonSerializable(typeof(TestItem))]
    private sealed partial class CliJsonContext : JsonSerializerContext;
}
