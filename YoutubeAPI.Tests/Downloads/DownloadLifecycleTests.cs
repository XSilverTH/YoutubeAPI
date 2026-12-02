using YoutubeAPI.Downloads;
using YoutubeAPI.Models.ValueTypes;
using Xunit;

namespace YoutubeAPI.Tests.Downloads;

public sealed class DownloadLifecycleTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task StartAsyncIsNonblockingAndCompletesAfterWorker()
    {
        var entered = Signal();
        var finish = Signal();
        var job = NewJob(async (_, token) =>
        {
            entered.TrySetResult();
            await finish.Task.WaitAsync(token);
            return Result();
        });

        await job.StartAsync().WaitAsync(Bound);
        await entered.Task.WaitAsync(Bound);
        Assert.False(job.Completion.IsCompleted);
        finish.TrySetResult();
        Assert.Equal("output", (await job.Completion.WaitAsync(Bound)).Path);
    }

    [Fact]
    public async Task PendingPauseAndResumeDoNotRunMoreThanOnce()
    {
        var entered = Signal();
        var finish = Signal();
        var calls = 0;
        var job = NewJob(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await finish.Task.WaitAsync(token);
            return Result();
        });

        await job.PauseAsync().WaitAsync(Bound);
        await job.StartAsync().WaitAsync(Bound);
        Assert.Equal(DownloadState.Paused, job.Progress.State);
        await job.ResumeAsync().WaitAsync(Bound);
        await entered.Task.WaitAsync(Bound);
        finish.TrySetResult();
        await job.Completion.WaitAsync(Bound);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task PauseCancelsAttemptAndAwaitsFlushBeforeResume()
    {
        var entered = Signal();
        var flushStarted = Signal();
        var allowFlush = Signal();
        var resumedAttempt = Signal();
        var attempts = 0;
        var job = NewJob(async (_, token) =>
        {
            var attempt = Interlocked.Increment(ref attempts);
            if (attempt == 1)
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException)
                {
                    flushStarted.TrySetResult();
                    await allowFlush.Task;
                    throw;
                }
            }
            resumedAttempt.TrySetResult();
            return Result();
        });

        await job.StartAsync().WaitAsync(Bound);
        await entered.Task.WaitAsync(Bound);
        var pause = job.PauseAsync();
        await flushStarted.Task.WaitAsync(Bound);
        Assert.False(pause.IsCompleted);
        await job.ResumeAsync().WaitAsync(Bound);
        Assert.False(resumedAttempt.Task.IsCompleted);
        allowFlush.TrySetResult();
        await pause.WaitAsync(Bound);
        await resumedAttempt.Task.WaitAsync(Bound);
        await job.Completion.WaitAsync(Bound);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task CancellingPausedJobCompletesAsCancelledWithoutInvokingWorkerAgain()
    {
        var entered = Signal();
        var calls = 0;
        var job = NewJob(async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Result();
        });
        await job.StartAsync().WaitAsync(Bound);
        await entered.Task.WaitAsync(Bound);
        await job.PauseAsync().WaitAsync(Bound);
        await job.CancelAsync().WaitAsync(Bound);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await job.Completion.WaitAsync(Bound));
        Assert.Equal(DownloadState.Cancelled, job.Progress.State);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task WorkerFailureIsReflectedInCompletionAndState()
    {
        var expected = new InvalidOperationException("transfer failed");
        var job = NewJob((_, _) => Task.FromException<DownloadResult>(expected));
        await job.StartAsync().WaitAsync(Bound);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(async () => await job.Completion.WaitAsync(Bound));
        Assert.Same(expected, actual);
        Assert.Equal(DownloadState.Failed, job.Progress.State);
    }

    [Fact]
    public async Task BatchPausesItemsAndResumeRestartsThem()
    {
        var firstStarted = Signal();
        var firstCanceled = Signal();
        var proceed = Signal();
        var ids = new[] { Id("dQw4w9WgXcQ"), Id("M7lc1UVf-VE") };
        var firstAttempts = 0;
        var batch = NewBatch(ids, id => NewJob(id, async (_, token) =>
        {
            if (id == ids[0] && Interlocked.Increment(ref firstAttempts) == 1)
            {
                firstStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { firstCanceled.TrySetResult(); throw; }
            }
            await proceed.Task.WaitAsync(token);
            return Result();
        }), new DownloadBatchOptions { Concurrency = 2 });

        await batch.StartAsync().WaitAsync(Bound);
        await firstStarted.Task.WaitAsync(Bound);
        await batch.PauseAsync().WaitAsync(Bound);
        await firstCanceled.Task.WaitAsync(Bound);
        Assert.Equal(DownloadState.Paused, batch.Progress.State);
        Assert.All(batch.Items, item => Assert.Equal(DownloadState.Paused, item.Progress.State));
        await batch.ResumeAsync().WaitAsync(Bound);
        proceed.TrySetResult();
        var result = await batch.Completion.WaitAsync(Bound);
        Assert.Equal(2, result.Completed);
        Assert.Equal(2, batch.Progress.Completed);
    }
    [Fact]
    public async Task PausingOneBatchItemLeavesOtherItemsRunning()
    {
        var firstStarted = Signal();
        var firstPaused = Signal();
        var secondStarted = Signal();
        var finishSecond = Signal();
        var ids = new[] { Id("dQw4w9WgXcQ"), Id("M7lc1UVf-VE") };
        var firstAttempts = 0;
        var batch = NewBatch(ids, id => NewJob(id, async (job, token) =>
        {
            if (id == ids[0] && Interlocked.Increment(ref firstAttempts) == 1)
            {
                firstStarted.TrySetResult();
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                catch (OperationCanceledException) { firstPaused.TrySetResult(); throw; }
            }
            job.Report(new DownloadProgress(job.VideoId, DownloadState.Downloading));
            secondStarted.TrySetResult();
            await finishSecond.Task.WaitAsync(token);
            return Result();
        }), new DownloadBatchOptions { Concurrency = 2 });

        await batch.StartAsync().WaitAsync(Bound);
        await firstStarted.Task.WaitAsync(Bound);
        await secondStarted.Task.WaitAsync(Bound);
        await batch.Items[0].PauseAsync().WaitAsync(Bound);
        await firstPaused.Task.WaitAsync(Bound);
        Assert.Equal(DownloadState.Paused, batch.Items[0].Progress.State);
        Assert.Equal(DownloadState.Downloading, batch.Items[1].Progress.State);
        await batch.Items[0].ResumeAsync().WaitAsync(Bound);
        finishSecond.TrySetResult();
        await Task.WhenAll(batch.Items.Select(Observe)).WaitAsync(Bound);
    }


    [Fact]
    public async Task BatchLimitsConcurrencyAndEnumeratesInputLazily()
    {
        var entered = Signal();
        var release = Signal();
        var yielded = 0;
        var active = 0;
        var maximum = 0;
        async IAsyncEnumerable<VideoId> Source()
        {
            await Task.CompletedTask;
            for (var i = 0; i < 4; i++)
            {
                Interlocked.Increment(ref yielded);
                yield return Id(i switch { 0 => "dQw4w9WgXcQ", 1 => "M7lc1UVf-VE", 2 => "kJQP7kiw5Fk", _ => "9bZkp7q19f0" });
            }
        }
        var batch = new DownloadBatch(Source(), id => NewJob(id, async (_, token) =>
        {
            var now = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximum, now);
            if (now == 2) entered.TrySetResult();
            try { await release.Task.WaitAsync(token); return Result(); }
            finally { Interlocked.Decrement(ref active); }
        }), new DownloadBatchOptions { Concurrency = 2 });

        Assert.Empty(batch.Items);
        await batch.StartAsync().WaitAsync(Bound);
        await entered.Task.WaitAsync(Bound);
        Assert.Equal(2, Volatile.Read(ref yielded));
        Assert.Equal(2, Volatile.Read(ref maximum));
        release.TrySetResult();
        var result = await batch.Completion.WaitAsync(Bound);
        Assert.Equal(4, result.Completed);
        Assert.Equal(4, batch.Progress.Completed);
        Assert.Equal(4, batch.Progress.Total);
        Assert.Equal(4, batch.Items.Count);
        Assert.Equal(4, Volatile.Read(ref yielded));
    }

    [Fact]
    public async Task BatchContinuesFailuresWhenFailFastDisabledAndAccountsForEachItem()
    {
        var ids = new[] { Id("dQw4w9WgXcQ"), Id("M7lc1UVf-VE"), Id("kJQP7kiw5Fk") };
        var batch = NewBatch(ids, id => NewJob(id, (_, _) => id == ids[1]
            ? Task.FromException<DownloadResult>(new InvalidOperationException("failed"))
            : Task.FromResult(Result())), new DownloadBatchOptions { Concurrency = 1, FailFast = false });

        await batch.StartAsync().WaitAsync(Bound);
        var result = await batch.Completion.WaitAsync(Bound);
        Assert.Equal(2, result.Completed);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, batch.Progress.Active);
        Assert.Equal(3, batch.Progress.Total);
        Assert.Equal(DownloadState.Failed, batch.Progress.State);
        Assert.Equal(new[] { DownloadState.Completed, DownloadState.Failed, DownloadState.Completed }, batch.Items.Select(item => item.Progress.State));
    }

    [Fact]
    public async Task BatchFailFastStopsSchedulingRemainingItems()
    {
        var ids = new[] { Id("dQw4w9WgXcQ"), Id("M7lc1UVf-VE"), Id("kJQP7kiw5Fk") };
        var invocations = 0;
        var batch = NewBatch(ids, _ => NewJob(ids[0], (_, _) =>
        {
            Interlocked.Increment(ref invocations);
            return Task.FromException<DownloadResult>(new InvalidOperationException("failed"));
        }), new DownloadBatchOptions { Concurrency = 1, FailFast = true });

        await batch.StartAsync().WaitAsync(Bound);
        var result = await batch.Completion.WaitAsync(Bound);
        Assert.Equal(0, result.Completed);
        Assert.Equal(1, result.Failed);
        Assert.Equal(0, batch.Progress.Active);
        Assert.Null(batch.Progress.Total);
        Assert.Single(batch.Items);
        Assert.Equal(DownloadState.Failed, batch.Items[0].Progress.State);
    }

    private static async Task Observe(DownloadJob job)
    {
        try { await job.Completion.WaitAsync(Bound); }
        catch (Exception) { }
    }

    private static DownloadJob NewJob(Func<DownloadJob, CancellationToken, Task<DownloadResult>> worker) => new(Id("dQw4w9WgXcQ"), worker);
    private static DownloadJob NewJob(VideoId id, Func<DownloadJob, CancellationToken, Task<DownloadResult>> worker) => new(id, worker);

    private static DownloadBatch NewBatch(IEnumerable<VideoId> ids, Func<VideoId, DownloadJob> factory, DownloadBatchOptions options)
    {
        async IAsyncEnumerable<VideoId> Source()
        {
            await Task.CompletedTask;
            foreach (var id in ids) yield return id;
        }
        return new DownloadBatch(Source(), factory, options);
    }

    private static VideoId Id(string value) => VideoId.Parse(value);
    private static DownloadResult Result() => new(Id("dQw4w9WgXcQ"), "output", false, Array.Empty<string>());
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void UpdateMaximum(ref int maximum, int value)
    {
        int current;
        while ((current = Volatile.Read(ref maximum)) < value && Interlocked.CompareExchange(ref maximum, value, current) != current) { }
    }
}
