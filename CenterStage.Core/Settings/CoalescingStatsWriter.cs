using System.Threading.Channels;

namespace CenterStage.Core.Settings;

/// <summary>
/// One background writer retains only the latest pending complete snapshot.
/// A reset barrier completes only after that revision, or a later snapshot containing it, is saved.
/// </summary>
internal sealed class CoalescingStatsWriter : IDisposable
{
    private readonly object _gate = new();
    private readonly Action<CenteringStatistics> _save;
    private readonly Channel<SaveRequest> _queue = Channel.CreateBounded<SaveRequest>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly List<(long Revision, TaskCompletionSource Completion)> _barriers = new();
    private readonly Task _worker;
    private long _revision;
    private bool _disposed;
    private string? _lastError;

    public CoalescingStatsWriter(Action<CenteringStatistics> save)
    {
        _save = save;
        _worker = Task.Run(WriteAsync);
    }

    public string? LastError { get { lock (_gate) return _lastError; } }
    public event Action? ErrorChanged;

    public Task Enqueue(CenteringStatistics snapshot, bool waitForSave = false)
    {
        var owned = snapshot.Clone();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var completion = waitForSave
                ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
            var revision = ++_revision;
            if (completion != null) _barriers.Add((revision, completion));
            if (!_queue.Writer.TryWrite(new SaveRequest(revision, owned)))
                throw new InvalidOperationException("Statistics writer is closed.");
            return completion?.Task ?? Task.CompletedTask;
        }
    }

    private async Task WriteAsync()
    {
        await foreach (var request in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            Exception? error = null;
            try { _save(request.Snapshot); }
            catch (Exception ex) { error = ex; }

            bool errorChanged;
            lock (_gate)
            {
                errorChanged = _lastError != error?.Message;
                _lastError = error?.Message;
                foreach (var barrier in _barriers.Where(item => item.Revision <= request.Revision).ToArray())
                {
                    if (error == null) barrier.Completion.TrySetResult();
                    else barrier.Completion.TrySetException(error);
                    _barriers.Remove(barrier);
                }
            }
            if (errorChanged) ErrorChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _queue.Writer.TryComplete();
        }
        _worker.GetAwaiter().GetResult();
    }

    private sealed record SaveRequest(long Revision, CenteringStatistics Snapshot);
}
