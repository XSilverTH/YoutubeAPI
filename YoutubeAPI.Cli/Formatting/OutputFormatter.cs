using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using YoutubeAPI.Cli.Commands;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Continuations;

namespace YoutubeAPI.Cli.Formatting;

public static class OutputFormatter
{
    private static bool IsText(string format) => format == "text";
    private static bool IsNdjson(string format) => format == "ndjson";

    private static void WriteJson<T>(T value, JsonTypeInfo<T> typeInfo, bool pretty)
    {
        var stream = Console.OpenStandardOutput();
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = pretty });
        JsonSerializer.Serialize(writer, value, typeInfo);
        writer.Flush();
        Console.Out.WriteLine();
    }

    private static void WriteNdjsonLine<T>(T value, JsonTypeInfo<T> typeInfo) =>
        Console.Out.WriteLine(JsonSerializer.Serialize(value, typeInfo));

    public static void WriteError(string format, string type, string message)
    {
        if (IsText(format))
        {
            Ansi.WriteError(message);
            return;
        }

        var envelope = new CliErrorEnvelope(new CliError(type, message));
        Console.Error.WriteLine(JsonSerializer.Serialize(envelope, CliJsonContext.Default.CliErrorEnvelope));
    }

    public static void ExecuteSingle<T>(
        GlobalOptions options,
        T value,
        JsonTypeInfo<T> typeInfo,
        Action<T, TextWriter> renderTable)
    {
        if (IsText(options.Format))
            CommandRuntime.WriteText(writer => renderTable(value, writer));
        else if (IsNdjson(options.Format))
            WriteNdjsonLine(value, typeInfo);
        else
            WriteJson(value, typeInfo, options.Pretty);
    }

    public static void ExecuteList<T>(
        GlobalOptions options,
        IReadOnlyList<T> list,
        JsonTypeInfo<IReadOnlyList<T>> listTypeInfo,
        JsonTypeInfo<T> itemTypeInfo,
        Action<IReadOnlyList<T>, TextWriter> renderTable)
    {
        if (IsText(options.Format))
            CommandRuntime.WriteText(writer => renderTable(list, writer));
        else if (IsNdjson(options.Format))
        {
            foreach (var item in list)
                WriteNdjsonLine(item, itemTypeInfo);
        }
        else
            WriteJson(list, listTypeInfo, options.Pretty);
    }

    public static async Task ExecuteCollectionAsync<TItem, TContinuation>(
        GlobalOptions options,
        PaginationOptions pagination,
        Func<CancellationToken, Task<Page<TItem, TContinuation>>> fetchFirstPage,
        Func<TContinuation, CancellationToken, Task<Page<TItem, TContinuation>>> fetchNextPage,
        TContinuation? initialContinuation,
        JsonTypeInfo<PageEnvelope<TItem>> pageTypeInfo,
        JsonTypeInfo<TItem> itemTypeInfo,
        Action<IReadOnlyList<TItem>, string?, TextWriter> renderTable,
        Func<TContinuation, string> exportContinuation,
        CancellationToken cancellationToken)
        where TContinuation : class
    {
        var maxPages = pagination.Limit.HasValue || pagination.All ? int.MaxValue : pagination.Pages;
        var isNdjson = IsNdjson(options.Format);
        var isText = IsText(options.Format);
        var allItems = isNdjson ? null : new List<TItem>();
        var pagesFetched = 0;
        var remaining = pagination.Limit;
        var hitMidPage = false;
        var currentPage = initialContinuation is not null
            ? await fetchNextPage(initialContinuation, cancellationToken)
            : await fetchFirstPage(cancellationToken);
        pagesFetched++;

        while (true)
        {
            var count = remaining is int limit
                ? Math.Min(currentPage.Items.Count, limit)
                : currentPage.Items.Count;
            if (count < currentPage.Items.Count)
                hitMidPage = true;

            if (isNdjson)
            {
                for (var i = 0; i < count; i++)
                    WriteNdjsonLine(currentPage.Items[i], itemTypeInfo);
                await Console.Out.FlushAsync(cancellationToken);
            }
            else
            {
                for (var i = 0; i < count; i++)
                    allItems!.Add(currentPage.Items[i]);
            }

            if (remaining is int remainingCount)
                remaining = remainingCount - count;
            if (hitMidPage || remaining == 0 ||
                currentPage.Next is null || pagesFetched >= maxPages)
                break;

            cancellationToken.ThrowIfCancellationRequested();
            currentPage = await fetchNextPage(currentPage.Next, cancellationToken);
            pagesFetched++;
        }

        var continuation = !hitMidPage && currentPage.Next is not null
            ? exportContinuation(currentPage.Next)
            : null;

        if (isNdjson)
        {
            if (continuation is not null)
                WriteNdjsonLine(new NdjsonContinuationControl(continuation), CliJsonContext.Default.NdjsonContinuationControl);
        }
        else if (isText)
        {
            CommandRuntime.WriteText(writer => renderTable(allItems!, continuation, writer));
        }
        else
        {
            WriteJson(new PageEnvelope<TItem>(allItems!, continuation), pageTypeInfo, options.Pretty);
        }
    }
}