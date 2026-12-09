using System.Threading.Channels;

namespace CenterStage.Core.Settings;

/// <summary>One writer saves the current changes. Signals that arrive during a save share one pending pass.</summary>
internal sealed class CoalescingStatsWriter : IDisposable
{
    private readonly Action _save;
    private readonly Channel<bool> _requests = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task _worker;
    private string? _lastError;

    public CoalescingStatsWriter(Action save)
    {
        _save = save;
        _worker = Task.Run(WriteAsync);
    }

    public string? LastError => Volatile.Read(ref _lastError);
    public event Action? ErrorChanged;

    public void RequestSave()
    {
        if (!_requests.Writer.TryWrite(true)) throw new ObjectDisposedException(nameof(CoalescingStatsWriter));
    }

    private async Task WriteAsync()
    {
        await foreach (var unused in _requests.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            string? error = null;
            try { _save(); }
            catch (Exception ex) { error = ex.Message; }
            if (Interlocked.Exchange(ref _lastError, error) != error) ErrorChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        _requests.Writer.TryComplete();
        _worker.GetAwaiter().GetResult();
    }
}
