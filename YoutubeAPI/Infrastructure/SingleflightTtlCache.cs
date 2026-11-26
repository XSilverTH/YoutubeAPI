using System.Diagnostics.CodeAnalysis;

namespace YoutubeAPI.Infrastructure;

/// <summary>
///     Thread-safe bounded LRU cache with TTL expiration and singleflight in-flight request deduplication.
/// </summary>
internal sealed class SingleflightTtlCache<TKey, TValue>(
    int maxEntries,
    TimeSpan ttl,
    IEqualityComparer<TKey>? comparer = null)
    where TKey : notnull
{
    private readonly int _maxEntries = maxEntries > 0 ? maxEntries : throw new ArgumentOutOfRangeException(nameof(maxEntries));
    private readonly TimeSpan _ttl = ttl > TimeSpan.Zero ? ttl : throw new ArgumentOutOfRangeException(nameof(ttl));
    private readonly Lock _sync = new();
    private readonly Dictionary<TKey, LinkedListNode<CacheEntry>> _entries = new(comparer);
    private readonly LinkedList<CacheEntry> _lru = new();
    private readonly Dictionary<TKey, Task<TValue>> _inFlight = new(comparer);

    public bool TryGet(TKey key, TimeProvider timeProvider, [MaybeNullWhen(false)] out TValue value)
    {
        var now = timeProvider.GetUtcNow();
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                if (now < node.Value.ExpiresAt)
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    value = node.Value.Value;
                    return true;
                }

                _lru.Remove(node);
                _entries.Remove(key);
            }
        }

        value = default;
        return false;
    }

    public void Set(TKey key, TValue value, TimeProvider timeProvider)
    {
        var expiresAt = timeProvider.GetUtcNow() + _ttl;
        lock (_sync)
        {
            SetCore(key, value, expiresAt);
        }
    }

    public void Invalidate(TKey key)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _entries.Remove(key);
            }

            _inFlight.Remove(key);
        }
    }

    public async Task<TValue> GetOrAddAsync(
        TKey key,
        TimeProvider timeProvider,
        Func<Task<(TValue Value, bool ShouldCache)>> factory,
        CancellationToken cancellationToken)
    {
        Task<TValue> task;
        TaskCompletionSource<TValue>? tcsToRun = null;

        lock (_sync)
        {
            var now = timeProvider.GetUtcNow();
            if (_entries.TryGetValue(key, out var node))
            {
                if (now < node.Value.ExpiresAt)
                {
                    _lru.Remove(node);
                    _lru.AddFirst(node);
                    return node.Value.Value;
                }

                _lru.Remove(node);
                _entries.Remove(key);
            }

            if (_inFlight.TryGetValue(key, out var existingTask) &&
                !existingTask.IsFaulted &&
                !existingTask.IsCanceled)
            {
                task = existingTask;
            }
            else
            {
                tcsToRun = new TaskCompletionSource<TValue>(TaskCreationOptions.RunContinuationsAsynchronously);
                task = tcsToRun.Task;
                _inFlight[key] = task;
            }
        }

        if (tcsToRun != null)
            _ = ExecuteAndPublishAsync(key, timeProvider, factory, tcsToRun);

        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteAndPublishAsync(
        TKey key,
        TimeProvider timeProvider,
        Func<Task<(TValue Value, bool ShouldCache)>> factory,
        TaskCompletionSource<TValue> tcs)
    {
        try
        {
            var (value, shouldCache) = await factory().ConfigureAwait(false);
            lock (_sync)
            {
                if (_inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, tcs.Task))
                {
                    _inFlight.Remove(key);
                    if (shouldCache)
                        SetCore(key, value, timeProvider.GetUtcNow() + _ttl);
                }
            }

            tcs.TrySetResult(value);
        }
        catch (OperationCanceledException oce)
        {
            lock (_sync)
            {
                if (_inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, tcs.Task))
                    _inFlight.Remove(key);
            }

            tcs.TrySetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (_inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, tcs.Task))
                    _inFlight.Remove(key);
            }

            tcs.TrySetException(ex);
        }
    }

    private void SetCore(TKey key, TValue value, DateTimeOffset expiresAt)
    {
        if (_entries.TryGetValue(key, out var existing))
        {
            existing.Value = new CacheEntry(key, value, expiresAt);
            _lru.Remove(existing);
            _lru.AddFirst(existing);
            return;
        }

        var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, value, expiresAt));
        _lru.AddFirst(node);
        _entries[key] = node;

        while (_entries.Count > _maxEntries && _lru.Last is { } oldest)
        {
            _lru.RemoveLast();
            _entries.Remove(oldest.Value.Key);
        }
    }

    private sealed record CacheEntry(TKey Key, TValue Value, DateTimeOffset ExpiresAt);
}
