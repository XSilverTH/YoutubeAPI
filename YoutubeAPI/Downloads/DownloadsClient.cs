using YoutubeAPI.Downloads;
using YoutubeAPI.Infrastructure;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI;

public interface IDownloadsClient
{
    DownloadJob CreateJob(VideoId videoId, DownloadOptions? options = null);
    DownloadJob CreateJob(string videoId, DownloadOptions? options = null);
    DownloadBatch CreateBatch(IEnumerable<VideoId> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreateBatch(IAsyncEnumerable<VideoId> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreateBatch(IEnumerable<string> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreateBatch(IAsyncEnumerable<string> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreateBatch(IEnumerable<DownloadSource> sources, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreatePlaylist(PlaylistId playlistId, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    DownloadBatch CreatePlaylist(string playlistId, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null);
    Task<DownloadResult> DownloadAsync(VideoId videoId, DownloadOptions? options = null, CancellationToken cancellationToken = default);
    Task<DownloadResult> DownloadAsync(string videoId, DownloadOptions? options = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<VideoId> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadBatchAsync(IAsyncEnumerable<VideoId> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<string> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadBatchAsync(IAsyncEnumerable<string> videoIds, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<DownloadSource> sources, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadPlaylistAsync(PlaylistId playlistId, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
    Task<DownloadBatchResult> DownloadPlaylistAsync(string playlistId, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default);
}

public sealed record DownloadSource
{
    public VideoId? VideoId { get; }
    public PlaylistId? PlaylistId { get; }
    public DownloadSource(VideoId videoId) => VideoId = videoId;
    public DownloadSource(PlaylistId playlistId) => PlaylistId = playlistId;
}

internal sealed class YouTubeDownloadsClient(YouTubeClient owner, InnerTubeSession session) : IDownloadsClient
{
    public DownloadJob CreateJob(VideoId videoId, DownloadOptions? options = null)
    {
        owner.ThrowIfDisposed();
        options ??= new DownloadOptions();
        return new DownloadJob(videoId, (job, token) => Pipeline().RunAsync(job, options, token));
    }
    public DownloadJob CreateJob(string videoId, DownloadOptions? options = null) => CreateJob(VideoId.Parse(videoId), options);

    public DownloadBatch CreateBatch(IEnumerable<VideoId> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreateBatch(ToAsync(ids), options, batchOptions);
    public DownloadBatch CreateBatch(IAsyncEnumerable<VideoId> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null)
    {
        owner.ThrowIfDisposed(); ArgumentNullException.ThrowIfNull(ids);
        return new DownloadBatch(ids, id => CreateJob(id, options), batchOptions ?? new DownloadBatchOptions());
    }
    public DownloadBatch CreateBatch(IEnumerable<string> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreateBatch(ToAsync(ids), options, batchOptions);
    public DownloadBatch CreateBatch(IAsyncEnumerable<string> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreateBatch(ParseAsync(ids), options, batchOptions);
    public DownloadBatch CreateBatch(IEnumerable<DownloadSource> sources, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreateBatch(Expand(ToAsync(sources)), options, batchOptions);
    public DownloadBatch CreatePlaylist(PlaylistId id, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreateBatch(PlaylistVideos(id), options, batchOptions);
    public DownloadBatch CreatePlaylist(string id, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null) => CreatePlaylist(PlaylistId.Parse(id), options, batchOptions);

    public async Task<DownloadResult> DownloadAsync(VideoId id, DownloadOptions? options = null, CancellationToken cancellationToken = default)
    {
        var job = CreateJob(id, options);
        await job.StartAsync(cancellationToken).ConfigureAwait(false);
        return await job.Completion.ConfigureAwait(false);
    }
    public Task<DownloadResult> DownloadAsync(string id, DownloadOptions? options = null, CancellationToken cancellationToken = default) => DownloadAsync(VideoId.Parse(id), options, cancellationToken);
    public Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<VideoId> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreateBatch(ids, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadBatchAsync(IAsyncEnumerable<VideoId> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreateBatch(ids, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<string> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreateBatch(ids, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadBatchAsync(IAsyncEnumerable<string> ids, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreateBatch(ids, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadBatchAsync(IEnumerable<DownloadSource> sources, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreateBatch(sources, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadPlaylistAsync(PlaylistId id, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => Run(CreatePlaylist(id, options, batchOptions), cancellationToken);
    public Task<DownloadBatchResult> DownloadPlaylistAsync(string id, DownloadOptions? options = null, DownloadBatchOptions? batchOptions = null, CancellationToken cancellationToken = default) => DownloadPlaylistAsync(PlaylistId.Parse(id), options, batchOptions, cancellationToken);

    private static async Task<DownloadBatchResult> Run(DownloadBatch batch, CancellationToken token)
    {
        await batch.StartAsync(token).ConfigureAwait(false);
        return await batch.Completion.ConfigureAwait(false);
    }
    private DownloadPipeline Pipeline()
    {
        owner.ThrowIfDisposed();
        return new DownloadPipeline(session.HttpClient, owner.Videos.GetAsync, owner.Videos.GetStreamManifestAsync,
            session.Options.TimeProvider, (id, token) => owner.Videos.GetStreamManifestAsync(id, false, token),
            owner.Videos.GetStoryboardManifestAsync);
    }
    private async IAsyncEnumerable<VideoId> PlaylistVideos(PlaylistId id, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        owner.ThrowIfDisposed();
        await foreach (var item in owner.Playlists.GetItemsAsync(id, token).ConfigureAwait(false))
            if (item.IsAvailable && item.Video is not null) yield return item.Video.Id;
    }
    private async IAsyncEnumerable<VideoId> Expand(IAsyncEnumerable<DownloadSource> sources, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        await foreach (var source in sources.WithCancellation(token).ConfigureAwait(false))
        {
            if (source.VideoId is { } video) yield return video;
            else if (source.PlaylistId is { } playlist)
                await foreach (var playlistVideo in PlaylistVideos(playlist, token).ConfigureAwait(false)) yield return playlistVideo;
            else throw new ArgumentException("A download source must identify a video or playlist.", nameof(sources));
        }
    }
    private static async IAsyncEnumerable<VideoId> ToAsync(IEnumerable<VideoId> ids, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        foreach (var id in ids) { token.ThrowIfCancellationRequested(); yield return id; }
        await Task.CompletedTask.ConfigureAwait(false);
    }
    private static async IAsyncEnumerable<string> ToAsync(IEnumerable<string> ids, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        foreach (var id in ids) { token.ThrowIfCancellationRequested(); yield return id; }
        await Task.CompletedTask.ConfigureAwait(false);
    }
    private static async IAsyncEnumerable<DownloadSource> ToAsync(IEnumerable<DownloadSource> ids, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        foreach (var id in ids) { token.ThrowIfCancellationRequested(); yield return id; }
        await Task.CompletedTask.ConfigureAwait(false);
    }
    private static async IAsyncEnumerable<VideoId> ParseAsync(IAsyncEnumerable<string> ids, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        await foreach (var id in ids.WithCancellation(token).ConfigureAwait(false)) yield return VideoId.Parse(id);
    }
}
