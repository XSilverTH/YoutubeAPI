using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Downloads;

public sealed class DownloadJob
{
    private sealed class Attempt : IDisposable
    {
        internal readonly CancellationTokenSource Cancellation = new();
        internal readonly CancellationTokenSource StopRecording = new();
        internal readonly TaskCompletionSource Quiesced = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task? Interruption;

        public void Dispose()
        {
            Cancellation.Dispose();
            StopRecording.Dispose();
        }
    }

    private readonly object _sync = new();
    private readonly Func<DownloadJob, CancellationToken, Task<DownloadResult>> _work;
    private readonly TaskCompletionSource<DownloadResult> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _resume = NewSignal();
    private Attempt? _attempt;
    private CancellationTokenRegistration _lifetimeRegistration;
    private DownloadProgress _progress;
    private bool _started;
    private bool _itemPaused;
    private bool _batchPaused;
    private bool _cancelled;
    private bool _stopRequested;
    private bool _terminal;

    internal DownloadJob(VideoId videoId, Func<DownloadJob, CancellationToken, Task<DownloadResult>> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        VideoId = videoId;
        _work = work;
        _progress = new DownloadProgress(videoId, DownloadState.Pending);
    }

    public VideoId VideoId { get; }
    public DownloadProgress Progress { get { lock (_sync) return _progress; } }
    public event Action<DownloadProgress>? ProgressChanged;
    public Task<DownloadResult> Completion => _completion.Task;
    internal CancellationToken StopRecordingToken
    {
        get
        {
            lock (_sync)
                return _attempt?.StopRecording.Token ?? (_stopRequested ? new CancellationToken(canceled: true) : CancellationToken.None);
        }
    }

    /// <summary>
    ///     Requests a graceful stop on an active live recording so already-recorded segments are finalized into a valid output file.
    ///     Has no effect on non-live or already completed jobs.
    /// </summary>
    public Task StopRecordingAsync()
    {
        Attempt? active;
        lock (_sync)
        {
            if (_terminal || _cancelled || _stopRequested)
                return Task.CompletedTask;
            _stopRequested = true;
            active = _attempt;
        }
        return active is not null ? active.StopRecording.CancelAsync() : Task.CompletedTask;
    }

    public Task<DownloadResult> WaitAsync(CancellationToken cancellationToken = default) =>
        Completion.WaitAsync(cancellationToken);

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (_terminal || _started)
                return Task.CompletedTask;
            _started = true;
            if (cancellationToken.CanBeCanceled)
                _lifetimeRegistration = cancellationToken.Register(static state => _ = ((DownloadJob)state!).CancelAsync(), this);
            _ = Task.Run(RunAsync, CancellationToken.None);
        }
        return Task.CompletedTask;
    }

    public Task PauseAsync() => SetPausedAsync(item: true, paused: true);
    internal Task SetBatchPausedAsync(bool paused) => SetPausedAsync(item: false, paused);
    public Task ResumeAsync() => SetPausedAsync(item: true, paused: false);

    private Task SetPausedAsync(bool item, bool paused)
    {
        DownloadProgress? changed = null;
        Task? settled = null;
        lock (_sync)
        {
            if (_terminal || _cancelled)
                return Task.CompletedTask;
            bool wasPaused = IsPausedLocked();
            if (item) _itemPaused = paused; else _batchPaused = paused;
            bool isPaused = IsPausedLocked();
            if (!wasPaused && isPaused)
            {
                _resume = NewSignal();
                if (_attempt is { } attempt)
                {
                    attempt.Interruption ??= attempt.Cancellation.CancelAsync();
                    settled = attempt.Quiesced.Task;
                }
                else
                    changed = SetProgressLocked(DownloadState.Paused);
            }
            else if (wasPaused && !isPaused)
            {
                _resume.TrySetResult();
                if (!_started)
                    changed = SetProgressLocked(DownloadState.Pending);
            }
            else if (isPaused && _attempt is { } active)
                settled = active.Quiesced.Task;
        }
        Publish(changed);
        return settled ?? Task.CompletedTask;
    }

    public Task CancelAsync()
    {
        DownloadProgress? changed = null;
        lock (_sync)
        {
            if (_terminal || _cancelled)
                return Task.CompletedTask;
            _cancelled = true;
            _itemPaused = _batchPaused = false;
            _resume.TrySetResult();
            if (_attempt is { } attempt && attempt.Interruption is null)
                attempt.Interruption = attempt.Cancellation.CancelAsync();
            if (!_started)
            {
                _terminal = true;
                changed = SetProgressLocked(DownloadState.Cancelled);
                _completion.TrySetCanceled();
            }
        }
        Publish(changed);
        return Task.CompletedTask;
    }

    internal void Report(DownloadProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        DownloadProgress snapshot;
        lock (_sync)
        {
            if (_terminal || IsPausedLocked() || _cancelled)
                return;
            snapshot = progress with { VideoId = VideoId };
            _progress = snapshot;
        }
        Publish(snapshot);
    }

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                Task resumeTask;
                lock (_sync)
                {
                    if (_cancelled) throw new OperationCanceledException();
                    resumeTask = IsPausedLocked() ? _resume.Task : Task.CompletedTask;
                }
                await resumeTask.ConfigureAwait(false);

                Attempt attempt;
                lock (_sync)
                {
                    if (_cancelled) throw new OperationCanceledException();
                    if (IsPausedLocked()) continue;
                    attempt = new Attempt();
                    if (_stopRequested)
                        attempt.StopRecording.Cancel();
                    _attempt = attempt;
                }

                DownloadResult? result = null;
                bool retry = false;
                bool success = false;
                try
                {
                    Report(new DownloadProgress(VideoId, DownloadState.Resolving));
                    result = await _work(this, attempt.Cancellation.Token).ConfigureAwait(false);
                    success = true;
                }
                catch (OperationCanceledException)
                {
                    lock (_sync)
                    {
                        if (_cancelled) throw;
                        retry = attempt.Interruption is not null;
                        if (!retry) throw;
                    }
                }
                finally
                {
                    Task? interruption;
                    lock (_sync)
                        interruption = attempt.Interruption;
                    if (interruption is not null)
                    {
                        try { await interruption.ConfigureAwait(false); }
                        catch { }
                    }

                    DownloadProgress? paused = null;
                    lock (_sync)
                    {
                        if (retry && !_cancelled && IsPausedLocked())
                            paused = SetProgressLocked(DownloadState.Paused);
                        if (ReferenceEquals(_attempt, attempt))
                            _attempt = null;
                    }
                    attempt.Dispose();
                    attempt.Quiesced.TrySetResult();
                    Publish(paused);
                }

                if (success)
                {
                    Complete(DownloadState.Completed, result!);
                    return;
                }
                continue;
            }
        }
        catch (OperationCanceledException) when (IsCancelled())
        {
            Complete(DownloadState.Cancelled, null);
        }
        catch (Exception ex)
        {
            Complete(DownloadState.Failed, null, ex);
        }
    }

    private bool IsPausedLocked() => _itemPaused || _batchPaused;
    private bool IsCancelled() { lock (_sync) return _cancelled; }


    private void Complete(DownloadState state, DownloadResult? result, Exception? error = null)
    {
        DownloadProgress? changed;
        lock (_sync)
        {
            if (_terminal) return;
            _terminal = true;
            _itemPaused = _batchPaused = false;
            changed = SetProgressLocked(state);
            if (state == DownloadState.Completed)
                _completion.TrySetResult(result!);
            else if (state == DownloadState.Cancelled)
                _completion.TrySetCanceled();
            else
                _completion.TrySetException(error!);
        }
        _lifetimeRegistration.Dispose();
        Publish(changed);
    }

    private DownloadProgress SetProgressLocked(DownloadState state)
    {
        _progress = _progress with { State = state, BytesPerSecond = 0, Eta = null };
        return _progress;
    }

    private void Publish(DownloadProgress? progress)
    {
        if (progress is null) return;
        var handlers = ProgressChanged;
        if (handlers is null) return;
        foreach (Action<DownloadProgress> handler in handlers.GetInvocationList())
        {
            try { handler(progress); }
            catch { }
        }
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
