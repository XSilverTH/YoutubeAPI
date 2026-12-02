using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Downloads;

public sealed record DownloadBatchItemResult(VideoId VideoId, DownloadState State, DownloadResult? Result, Exception? Error);

public sealed record DownloadBatchResult(IReadOnlyList<DownloadBatchItemResult> Items, Exception? SourceError = null)
{
    public int Completed => Items.Count(static item => item.State == DownloadState.Completed);
    public int Failed => Items.Count(static item => item.State == DownloadState.Failed) + (SourceError is null ? 0 : 1);
    public int Cancelled => Items.Count(static item => item.State == DownloadState.Cancelled);
}

public sealed record DownloadBatchProgress(DownloadState State, long BytesDownloaded, long? TotalBytes, int Completed, int Failed, int Active, int? Total, IReadOnlyList<DownloadProgress> Items);

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001",
    Justification = "The scheduler owns and disposes the stop source before completing the batch.")]
public sealed class DownloadBatch
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _pauseSync = new(1, 1);
    private readonly IAsyncEnumerable<VideoId> _source;
    private readonly Func<VideoId, DownloadJob> _createJob;
    private readonly DownloadBatchOptions _options;
    private readonly List<DownloadJob> _jobs = [];
    private readonly List<DownloadBatchItemResult?> _results = [];
    private CancellationTokenSource? _stop;
    private CancellationTokenRegistration _startRegistration;
    private TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<DownloadBatchResult> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _started;
    private bool _paused;
    private bool _cancelledBeforeStart;
    private Exception? _sourceError;
    private bool _enumerationFinished;
    private DownloadState _state = DownloadState.Pending;

    internal DownloadBatch(IAsyncEnumerable<VideoId> source, Func<VideoId, DownloadJob> createJob, DownloadBatchOptions options)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _createJob = createJob ?? throw new ArgumentNullException(nameof(createJob));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.Concurrency < 1) throw new ArgumentOutOfRangeException(nameof(options), "Concurrency must be positive.");
    }

    public IReadOnlyList<DownloadJob> Items { get { lock (_sync) return _jobs.ToArray(); } }
    public DownloadBatchProgress Progress
    {
        get
        {
            lock (_sync)
            {
                var items = new DownloadProgress[_jobs.Count];
                long bytes = 0, totalBytes = 0;
                bool totalKnown = _enumerationFinished;
                int completed = 0, failed = _sourceError is null ? 0 : 1, active = 0;
                var activeStage = DownloadState.Pending;
                for (var i = 0; i < items.Length; i++)
                {
                    var item = items[i] = _jobs[i].Progress;
                    bytes += item.BytesDownloaded;
                    if (item.TotalBytes is long length) totalBytes += length; else totalKnown = false;
                    switch (item.State)
                    {
                        case DownloadState.Completed: completed++; break;
                        case DownloadState.Failed: failed++; break;
                        case DownloadState.Resolving or DownloadState.Downloading or DownloadState.Muxing or DownloadState.PostProcessing:
                            active++;
                            if (item.State > activeStage) activeStage = item.State;
                            break;
                    }
                }
                var state = IsTerminal(_state) ? _state : _paused ? DownloadState.Paused :
                    active > 0 ? activeStage : _state;
                return new(state, bytes, totalKnown ? totalBytes : null, completed, failed, active,
                    _enumerationFinished ? items.Length : null, items);
            }
        }
    }
    public event Action<DownloadBatchProgress>? ProgressChanged;
    public Task<DownloadBatchResult> Completion => _completion.Task;
    public Task<DownloadBatchResult> WaitAsync(CancellationToken cancellationToken = default) => Completion.WaitAsync(cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_started || _cancelledBeforeStart) return Task.CompletedTask;
            _started = true;
            _state = DownloadState.Resolving;
            _stop = new();
            if (cancellationToken.CanBeCanceled)
                _startRegistration = cancellationToken.Register(static state => ((DownloadBatch)state!).CancelCore(), this);
        }
        _ = Task.Run(RunAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task PauseAsync()
    {
        lock (_sync)
        {
            if (IsTerminal(_state) || _completion.Task.IsCompleted || _paused) return;
            _paused = true;
            _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        await ReconcileItemPausesAsync().ConfigureAwait(false);
        Publish();
    }

    public async Task ResumeAsync()
    {
        lock (_sync)
        {
            if (IsTerminal(_state) || _completion.Task.IsCompleted || !_paused) return;
            _paused = false;
            _resume.TrySetResult();
        }
        await ReconcileItemPausesAsync().ConfigureAwait(false);
        Publish();
    }

    public async Task CancelAsync()
    {
        lock (_sync) if (!_started) _cancelledBeforeStart = true;
        CancelCore();
        DownloadJob[] jobs;
        lock (_sync) jobs = _jobs.ToArray();
        foreach (var job in jobs) await job.CancelAsync().ConfigureAwait(false);
        if (!_started) Finish(DownloadState.Cancelled, null);
    }

    private void CancelCore()
    {
        CancellationTokenSource? stop;
        lock (_sync) stop = _stop;
        try { stop?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async Task RunAsync()
    {
        CancellationTokenSource stop;
        lock (_sync) stop = _stop!;
        var token = stop.Token;
        Exception? sourceError = null;
        var active = new List<Task>();
        Publish();
        try
        {
            await using var enumerator = _source.GetAsyncEnumerator(token);
            while (!token.IsCancellationRequested)
            {
                await WaitForResumeAsync(token).ConfigureAwait(false);
                if (active.Count >= _options.Concurrency)
                {
                    var done = await Task.WhenAny(active).ConfigureAwait(false);
                    active.Remove(done);
                    await done.ConfigureAwait(false);
                    continue;
                }
                bool hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
                if (!hasNext) { lock (_sync) _enumerationFinished = true; break; }
                await WaitForResumeAsync(token).ConfigureAwait(false);
                var job = _createJob(enumerator.Current);
                int index;
                lock (_sync) { index = _jobs.Count; _jobs.Add(job); _results.Add(null); }
                job.ProgressChanged += OnItemProgress;
                await ReconcileItemPausesAsync(job).ConfigureAwait(false);
                active.Add(TrackAsync(index, job, token));
                Publish();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { sourceError = ex; }
        if (token.IsCancellationRequested)
        {
            DownloadJob[] children;
            lock (_sync) children = _jobs.Where(j => !IsTerminal(j.Progress.State)).ToArray();
            foreach (var child in children) await child.CancelAsync().ConfigureAwait(false);
        }
        foreach (var task in active) await task.ConfigureAwait(false);
        var finalState = sourceError is not null || HasFailure() ? DownloadState.Failed : token.IsCancellationRequested ? DownloadState.Cancelled : DownloadState.Completed;

        _startRegistration.Dispose();
        lock (_sync) { if (ReferenceEquals(_stop, stop)) _stop = null; }
        stop.Dispose();
        Finish(finalState, sourceError);
    }

    private async Task TrackAsync(int index, DownloadJob job, CancellationToken token)
    {
        try
        {
            await job.StartAsync(token).ConfigureAwait(false);
            var result = await job.Completion.ConfigureAwait(false);
            AddResult(index, new(job.VideoId, job.Progress.State, result, null));
        }
        catch (Exception ex) { AddResult(index, new(job.VideoId, job.Progress.State, null, ex)); }
    }

    private void AddResult(int index, DownloadBatchItemResult item)
    {
        lock (_sync) _results[index] = item;
        if (_options.FailFast && item.State == DownloadState.Failed) CancelCore();
        Publish();
    }

    private void OnItemProgress(DownloadProgress _) => Publish();

    private async Task WaitForResumeAsync(CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Task resume;
            lock (_sync)
            {
                if (!_paused) return;
                resume = _resume.Task;
            }
            await resume.WaitAsync(token).ConfigureAwait(false);
        }
    }

    private async Task ReconcileItemPausesAsync(DownloadJob? admitted = null)
    {
        await _pauseSync.WaitAsync().ConfigureAwait(false);
        try
        {
            DownloadJob[]? jobs;
            bool paused;
            lock (_sync) { jobs = admitted is null ? _jobs.ToArray() : null; paused = _paused; }
            if (admitted is not null)
                await admitted.SetBatchPausedAsync(paused).ConfigureAwait(false);
            else
                foreach (var job in jobs!) await job.SetBatchPausedAsync(paused).ConfigureAwait(false);
        }
        finally { _pauseSync.Release(); }
    }

    private bool HasFailure() { lock (_sync) return _results.Any(static x => x?.State == DownloadState.Failed); }
    private static bool IsTerminal(DownloadState state) => state is DownloadState.Completed or DownloadState.Failed or DownloadState.Cancelled;

    private void Publish()
    {
        var handler = ProgressChanged;
        if (handler is null) return;
        var progress = Progress;
        foreach (Action<DownloadBatchProgress> observer in handler.GetInvocationList())
        {
            try { observer(progress); }
            catch { /* Progress observers do not own batch execution. */ }
        }
    }

    private void Finish(DownloadState state, Exception? sourceError)
    {
        DownloadBatchResult result;
        lock (_sync)
        {
            _sourceError = sourceError;
            _state = state;
            foreach (var job in _jobs) job.ProgressChanged -= OnItemProgress;
            var completedResults = new DownloadBatchItemResult[_jobs.Count];
            for (int index = 0; index < _jobs.Count; index++)
                completedResults[index] = _results[index] ?? new(_jobs[index].VideoId, _jobs[index].Progress.State, null, null);
            result = new(completedResults, sourceError);
        }
        Publish();
        _completion.TrySetResult(result);
    }
}
