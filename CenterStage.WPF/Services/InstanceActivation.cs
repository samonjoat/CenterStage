using System.Windows.Threading;
using CenterStage.Core.Services;

namespace CenterStage.WPF.Services;

/// <summary>One coalesced open-window signal scoped to this Windows user/session.</summary>
internal sealed class InstanceActivation : IDisposable
{
    private readonly EventWaitHandle _request;
    private RegisteredWaitHandle? _listener;
    private int _disposed, _queued;

    public InstanceActivation(string? name = null) =>
        _request = new EventWaitHandle(false, EventResetMode.AutoReset, name ?? SingleInstanceGuard.DefaultName + ".OpenSettings");

    public void RequestOpen() => _request.Set();

    public void Listen(Dispatcher dispatcher, Action open)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_listener != null) throw new InvalidOperationException("Already listening for activation.");
        _listener = ThreadPool.RegisterWaitForSingleObject(_request, (_, _) =>
        {
            if (Volatile.Read(ref _disposed) != 0 || dispatcher.HasShutdownStarted ||
                Interlocked.CompareExchange(ref _queued, 1, 0) != 0) return;
            try
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    Volatile.Write(ref _queued, 0);
                    if (Volatile.Read(ref _disposed) == 0) open();
                }));
            }
            catch (InvalidOperationException ex) { System.Diagnostics.Debug.WriteLine(ex); }
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _listener?.Unregister(null);
        _request.Dispose();
    }
}
