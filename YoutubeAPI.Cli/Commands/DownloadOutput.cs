using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Spectre.Console;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Downloads;

namespace YoutubeAPI.Cli.Commands;

internal static class DownloadOutput
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMilliseconds(250);

    internal static async Task<int> RunAsync(DownloadBatch batch, GlobalOptions options, bool interactive,
        CancellationToken token)
    {
        await batch.StartAsync(token);
        DownloadBatchResult result;
        try
        {
            if (options.Format == "ndjson")
                result = await RunNdjsonAsync(batch, options, token);
            else if (interactive && !options.Quiet && options.Format == "text")
                result = await RunInteractiveAsync(batch, options, token);
            else
                result = await batch.WaitAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await batch.CancelAsync();
            await batch.Completion;
            throw;
        }

        var output = CreateResult(batch.Progress, result);
        if (options.Format == "json")
            WriteJson(output, options.Pretty);
        else if (options.Format == "text")
            WriteText(output);

        return result.Failed > 0 || result.Cancelled > 0 ? 1 : 0;
    }

    private static async Task<DownloadBatchResult> RunInteractiveAsync(DownloadBatch batch, GlobalOptions options,
        CancellationToken token)
    {
        var console = Ansi.CreateErrorConsole(options.NoColor);
        if (!console.Profile.Capabilities.Ansi)
            return await batch.WaitAsync(token);

        return await console.Progress()
            .AutoClear(true)
            .HideCompleted(false)
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn())
            .StartAsync(async context =>
            {
                var task = context.AddTask("Downloads", maxValue: 100);
                while (!batch.Completion.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();
                    RenderProgress(task, batch.Progress);
                    await Task.Delay(RefreshInterval, token);
                }
                var result = await batch.WaitAsync(token);
                RenderProgress(task, batch.Progress);
                task.Value = 100;
                return result;
            });
    }

    private static async Task<DownloadBatchResult> RunNdjsonAsync(DownloadBatch batch, GlobalOptions options,
        CancellationToken token)
    {
        var last = DateTimeOffset.MinValue;
        while (!batch.Completion.IsCompleted)
        {
            token.ThrowIfCancellationRequested();
            var now = DateTimeOffset.UtcNow;
            if (!options.Quiet && now - last >= RefreshInterval)
            {
                WriteNdjson(new DownloadNdjsonLine("progress", ToProgress(batch.Progress)));
                last = now;
            }
            await Task.Delay(RefreshInterval, token);
        }

        var result = await batch.WaitAsync(token);
        WriteNdjson(new DownloadNdjsonLine("result", Result: CreateResult(batch.Progress, result)));
        return result;
    }

    private static void RenderProgress(ProgressTask task, DownloadBatchProgress progress)
    {
        var total = progress.Total;
        var detail = progress.Items.FirstOrDefault(static item => item.State is DownloadState.Downloading or DownloadState.Muxing or DownloadState.PostProcessing);
        var description = $"Downloads {progress.Completed}/{total?.ToString(CultureInfo.CurrentCulture) ?? "?"}  {FormatBytes(progress.BytesDownloaded)}";
        if (detail is not null)
            description += $"  {detail.State}";
        task.Description = Markup.Escape(description);
        task.Value = total is > 0 ? Math.Min(100, 100d * progress.Completed / total.Value) : 0;
    }

    private static DownloadOutputResult CreateResult(DownloadBatchProgress progress, DownloadBatchResult result) =>
        new(ToProgress(progress), result.Items.Select(item => new DownloadOutputItem(item.VideoId, item.State,
                item.Result, ErrorMessage(item.Error))).ToArray(),
            ErrorMessage(result.SourceError), result.Completed, result.Failed, result.Cancelled);

    private static string? ErrorMessage(Exception? error) =>
        error is null ? null : SafeError(error.Message);

    private static string SafeError(string value) => Ansi.SingleLine(Regex.Replace(value,
        @"https?://[^\s""'<>]+", static match =>
        {
            var url = match.Value;
            var query = url.IndexOfAny(['?', '#']);
            return query < 0 ? url : url[..query];
        }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    private static DownloadOutputProgress ToProgress(DownloadBatchProgress progress) =>
        new(progress.Completed, progress.Failed, progress.Active, progress.Total, progress.BytesDownloaded,
            progress.TotalBytes, progress.Items.Select(item => new DownloadOutputJobProgress(item.VideoId, item.State,
                item.BytesDownloaded, item.TotalBytes, item.BytesPerSecond, item.Eta, item.ActiveItag)).ToArray());

    private static string FormatBytes(long bytes) => bytes < 1024 ? $"{bytes} B" : $"{bytes / 1024d:0.0} KiB";

    private static void WriteJson(DownloadOutputResult result, bool pretty)
    {
        var options = new JsonSerializerOptions(CliJsonContext.Default.Options) { WriteIndented = pretty };
        Console.Out.WriteLine(JsonSerializer.Serialize(result, new CliJsonContext(options).DownloadOutputResult));
    }

    private static void WriteNdjson(DownloadNdjsonLine line) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(line, CliJsonContext.Default.DownloadNdjsonLine));

    private static void WriteText(DownloadOutputResult result)
    {
        foreach (var item in result.Items)
        {
            if (item.Result is { } download)
                Console.Out.WriteLine($"{item.VideoId}: {(download.Skipped ? "Skipped" : "Downloaded")} {Ansi.SingleLine(download.Path)}");
            else if (item.Error is { } error)
                Console.Error.WriteLine($"{item.VideoId}: {Ansi.SingleLine(error)}");
        }
        if (result.SourceError is { } sourceError)
            Console.Error.WriteLine($"Download source error: {Ansi.SingleLine(sourceError)}");
    }
}
