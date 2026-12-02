using YoutubeAPI.Cli.Configuration;
using YoutubeAPI.Cli.Options;
using YoutubeAPI.Downloads;

namespace YoutubeAPI.Cli.Commands;

internal static class DownloadRunner
{
    internal static async Task<int> ExecuteAsync(
        YouTubeClient client,
        DownloadSource[] sources,
        DownloadOptions downloadOptions,
        DownloadBatchOptions batchOptions,
        GlobalOptions global,
        bool interactive,
        CancellationToken token)
    {
        var batch = client.Downloads.CreateBatch(sources, downloadOptions, batchOptions);
        int? knownTotal = sources.All(static source => source.VideoId is not null) ? sources.Length : null;
        return await DownloadOutput.RunAsync(batch, global, interactive, token,
            singleVideo: knownTotal == 1, knownTotal: knownTotal);
    }

    internal static string MakeTemplate(string? template, string? directory)
    {
        template ??= "%(title)s [%(id)s].%(ext)s";
        return string.IsNullOrWhiteSpace(directory) ? template : Path.Combine(directory, template);
    }

    internal static string? ResolveFfmpegPath(string? explicitPath, CliConfig config) =>
        explicitPath ?? Environment.GetEnvironmentVariable("YTAPI_FFMPEG_PATH") ?? config.FfmpegPath;
}
