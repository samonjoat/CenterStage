using System.Drawing;
using System.Threading.Channels;
using CenterStage.Core.Monitoring;

namespace CenterStage.Core;

internal readonly record struct ManualWindowTarget(WindowIdentity Identity, Rectangle Bounds);
internal sealed record ManualCenteringRequest(ManualWindowTarget Target, int Generation, int EnabledEpoch,
    long Timestamp, TaskCompletionSource Done);

/// <summary>One manual-operation worker with a finite FIFO; producers never wait for placement.</summary>
internal sealed class ManualCenteringQueue : IDisposable
{
    private readonly Channel<ManualCenteringRequest> _queue = Channel.CreateBounded<ManualCenteringRequest>(
        new BoundedChannelOptions(8) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly Action<ManualCenteringRequest> _execute;
    private readonly Action<Exception> _failure;
    private readonly Task _worker;
    [ThreadStatic] private static ManualCenteringQueue? _executing;
    public ManualCenteringQueue(Action<ManualCenteringRequest> execute, Action<Exception> failure)
    { _execute = execute; _failure = failure; _worker = Task.Run(RunAsync); }
    public bool TryWrite(ManualCenteringRequest request) => _queue.Writer.TryWrite(request);
    public bool IsExecuting => _executing == this;
    private async Task RunAsync()
    {
        try
        {
            await foreach (var request in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                var previous = _executing;
                _executing = this;
                try { _execute(request); }
                catch (Exception ex) { _failure(ex); }
                finally { _executing = previous; request.Done.TrySetResult(); }
            }
        }
        finally
        {
            _queue.Writer.TryComplete();
            while (_queue.Reader.TryRead(out var pending)) pending.Done.TrySetResult();
        }
    }
    public void WaitFor(Task acceptedWork) { if (!IsExecuting) acceptedWork.GetAwaiter().GetResult(); }
    public void Dispose()
    {
        _queue.Writer.TryComplete();
        if (!IsExecuting) _worker.GetAwaiter().GetResult();
    }
}
