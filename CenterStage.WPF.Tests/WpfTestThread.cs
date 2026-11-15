using System.Windows.Threading;

namespace CenterStage.WPF.Tests;

internal static class WpfTestThread
{
    private static readonly Lazy<Dispatcher> Host = new(StartHost);

    /// <summary>A plain WPF resource host, never the production App or its services/hooks.</summary>
    private static Dispatcher StartHost()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var application = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                WpfTestResources.Populate(application.Resources);
                ready.TrySetResult(dispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex) { ready.TrySetException(ex); }
        }) { IsBackground = true, Name = "CenterStage isolated WPF test host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
    }

    public static async Task Run(Func<Task> body, CancellationToken cancellation)
    {
        var dispatcher = Host.Value;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellation.Register(() => done.TrySetCanceled(cancellation));
        _ = dispatcher.BeginInvoke(new Action(async () =>
        {
            try { await body(); done.TrySetResult(); }
            catch (Exception ex) { done.TrySetException(ex); }
        }));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellation);
    }
}
