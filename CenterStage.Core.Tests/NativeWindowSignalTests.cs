using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using CenterStage.Core.Monitoring;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class NativeWindowSignalTests
{
    [Fact]
    public async Task DedicatedMessagePump_DeliversOwnedCreateMoveDestroy_AndStops()
    {
        using var signals = new NativeWindowLifecycleSignals((uint)Environment.ProcessId, skipOwnProcess: false);
        using var wake = new SemaphoreSlim(0);
        var events = new ConcurrentQueue<WindowSignal>();
        signals.Received += signal => { events.Enqueue(signal); wake.Release(); };
        signals.Start();
        Assert.True(signals.IsActive);
        IntPtr window = IntPtr.Zero;
        Exception? failure = null;
        var owner = new Thread(() =>
        {
            try
            {
                window = CreateWindowExW(0x08000080, "STATIC", "CenterStage event fixture", 0x00CF0000,
                    0, 0, 400, 300, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (window == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                NotifyWinEvent(0x000A, window, 0, 0);
                NotifyWinEvent(0x000B, window, 0, 0);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (window != IntPtr.Zero) DestroyWindow(window); }
        }) { IsBackground = true };
        owner.Start();
        Assert.True(owner.Join(TimeSpan.FromSeconds(5)));
        if (failure != null) throw failure;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var required = new[] { WindowSignalKind.Created, WindowSignalKind.MoveStarted, WindowSignalKind.MoveEnded, WindowSignalKind.Destroyed };
        while (!required.All(kind => events.Any(signal => signal.Handle == window && signal.Kind == kind)))
            await wake.WaitAsync(timeout.Token);
        signals.Stop();
        Assert.False(signals.IsActive);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr data);
    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern void NotifyWinEvent(uint type, IntPtr window, int objectId, int childId);
}
