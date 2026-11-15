using CenterStage.Core.Monitoring;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class WindowMonitorLifecycleTests
{
    [Fact]
    public async Task Stop_DrainsBlockedScan_AndSuppressesItsPendingNotification()
    {
        var token = TestContext.Current.CancellationToken;
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scans = 0;
        var notifications = 0;
        var source = new WindowTestSource { OnCapture = () =>
        {
            if (Interlocked.Increment(ref scans) == 1) return new(true, Array.Empty<WindowObservation>());
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5), token)) throw new TimeoutException();
            return new(true, new[] { WindowTestSource.Window() });
        } };
        using var monitor = new WindowMonitor(source, new WindowTestSignals(), () => new AppSettings(), TimeSpan.FromMilliseconds(5));
        monitor.NewWindowsDetected += (_, _) => Interlocked.Increment(ref notifications);
        monitor.StartMonitoring();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            monitor.StopMonitoring();
            var drained = Task.Run(monitor.WaitForIdle, token);
            Assert.NotSame(drained, await Task.WhenAny(drained, Task.Delay(40, token)));
            release.Set();
            await drained.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.False(monitor.IsMonitoring);
            Assert.Equal(0, notifications);
            Assert.Equal(2, scans);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task StopFromCallback_DoesNotWaitOnItself_AndCanRestart()
    {
        var token = TestContext.Current.CancellationToken;
        var scans = 0;
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new WindowTestSource { OnCapture = () => Interlocked.Increment(ref scans) == 1
            ? new(true, Array.Empty<WindowObservation>()) : new(true, new[] { WindowTestSource.Window() }) };
        using var monitor = new WindowMonitor(source, new WindowTestSignals(), () => new AppSettings(), TimeSpan.FromMilliseconds(5));
        monitor.NewWindowsDetected += (_, _) =>
        {
            monitor.StopMonitoring();
            monitor.WaitForIdle();
            notified.TrySetResult();
        };
        monitor.StartMonitoring();
        await notified.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        monitor.WaitForIdle();
        Assert.False(monitor.IsMonitoring);
        monitor.StartMonitoring();
        Assert.True(monitor.IsMonitoring);
        monitor.StopMonitoring();
        monitor.WaitForIdle();
    }
}
