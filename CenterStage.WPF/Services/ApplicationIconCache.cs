using System.Threading.Channels;
using System.Windows.Media;
using CenterStage.Core.Settings;

namespace CenterStage.WPF.Services;

internal interface IApplicationIconLoader
{
    Task<ImageSource?> LoadAsync(string name, CancellationToken cancellation);
}

/// <summary>Bounded shared extraction, in-flight coalescing, and an LRU of frozen results.</summary>
internal sealed class ApplicationIconCache : IApplicationIconLoader, IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TaskCompletionSource<ImageSource?>> _pending = new();
    private readonly Dictionary<string, CacheEntry> _cache = new();
    private readonly LinkedList<string> _lru = new();
    private readonly Channel<Work> _queue;
    private readonly Func<string, ImageSource?> _extract;
    private readonly TimeProvider _clock;
    private readonly int _capacity;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _workers;
    private bool _disposed;

    public ApplicationIconCache(Func<string, ImageSource?> extract, int capacity = 256, int workers = 2,
        int queueCapacity = 64, TimeProvider? clock = null)
    {
        if (capacity <= 0 || workers <= 0 || queueCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _extract = extract; _capacity = capacity; _clock = clock ?? TimeProvider.System;
        _queue = Channel.CreateBounded<Work>(new BoundedChannelOptions(queueCapacity) { FullMode = BoundedChannelFullMode.Wait });
        _workers = Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(WorkerAsync)));
    }

    public Task<ImageSource?> LoadAsync(string name, CancellationToken cancellation)
    {
        if (!ApplicationName.IsValid(name)) return Task.FromResult<ImageSource?>(null);
        cancellation.ThrowIfCancellationRequested();
        name = ApplicationName.Normalize(name);
        Task<ImageSource?> task;
        lock (_gate)
        {
            if (_disposed) return Task.FromResult<ImageSource?>(null);
            if (_cache.TryGetValue(name, out var entry))
            {
                if (entry.Image != null || _clock.GetElapsedTime(entry.Timestamp, _clock.GetTimestamp()) < TimeSpan.FromMinutes(1))
                {
                    _lru.Remove(entry.Node); _lru.AddFirst(entry.Node);
                    return Task.FromResult(entry.Image);
                }
                _lru.Remove(entry.Node); _cache.Remove(name);
            }
            if (!_pending.TryGetValue(name, out var pending))
            {
                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _pending.Add(name, pending);
                if (!_queue.Writer.TryWrite(new(name, pending)))
                {
                    _pending.Remove(name);
                    return Task.FromResult<ImageSource?>(null); // Overload is a temporary fallback, not a negative cache result.
                }
            }
            task = pending.Task;
        }
        return task.WaitAsync(cancellation); // One recycled item cannot cancel a shared extraction for other items.
    }

    public Task Completion => _workers;
    private async Task WorkerAsync()
    {
        var token = _stop.Token;
        try
        {
            await foreach (var work in _queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                ImageSource? image = null;
                lock (_gate) { if (_disposed) break; }
                try
                {
                    image = _extract(work.Name);
                    if (image != null && !image.IsFrozen) image.Freeze();
                }
                catch (Exception) { image = null; /* Optional decoration uses the existing application fallback. */ }
                lock (_gate)
                {
                    _pending.Remove(work.Name);
                    if (!_disposed)
                    {
                        var node = _lru.AddFirst(work.Name);
                        _cache[work.Name] = new(image, _clock.GetTimestamp(), node);
                        if (_cache.Count > _capacity)
                        {
                            var oldest = _lru.Last!;
                            _cache.Remove(oldest.Value); _lru.RemoveLast();
                        }
                    }
                }
                work.Done.TrySetResult(image);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _queue.Writer.TryComplete();
            foreach (var pending in _pending.Values) pending.TrySetResult(null);
            _pending.Clear(); _cache.Clear(); _lru.Clear();
        }
        _stop.Cancel();
        _ = _workers.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }

    private sealed record CacheEntry(ImageSource? Image, long Timestamp, LinkedListNode<string> Node);
    private sealed record Work(string Name, TaskCompletionSource<ImageSource?> Done);
}
