using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using Microsoft.Win32.SafeHandles;
using CenterStage.Core.Services;

namespace CenterStage.Core.Tests;

public sealed class SingleInstanceApcTests
{
    private readonly ITestOutputHelper _output;
    public SingleInstanceApcTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData(false, ApartmentState.MTA)]
    [InlineData(true, ApartmentState.MTA)]
    [InlineData(false, ApartmentState.STA)]
    [InlineData(true, ApartmentState.STA)]
    public void QueuedApc_DoesNotHideAvailableOrAbandonedMutex(bool abandoned, ApartmentState apartment)
        => OnThread(apartment, () => Probe(abandoned));

    [Theory]
    [InlineData(ApartmentState.MTA)]
    [InlineData(ApartmentState.STA)]
    public void QueuedApc_DoesNotAllowAnotherLiveOwner(ApartmentState apartment)
    {
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var owner = new SingleInstanceGuard(name);
        Assert.True(owner.IsOwner);
        OnThread(apartment, () => ProbeWithApc(name, expectedOwner: false));
    }

    private static void OnThread(ApartmentState apartment, Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(apartment);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private void Probe(bool abandoned)
    {
        var name = @"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N");
        using var lifetime = new Mutex(false, name);
        if (abandoned)
        {
            SafeWaitHandle? native = null;
            Exception? failure = null;
            var owner = new Thread(() =>
            {
                try
                {
                    native = OpenThread(0x100000, false, GetCurrentThreadId());
                    Assert.False(native.IsInvalid);
                    Assert.True(lifetime.WaitOne(0));
                }
                catch (Exception ex) { failure = ex; }
            }) { IsBackground = true };
            owner.Start(); Assert.True(owner.Join(TimeSpan.FromSeconds(5)));
            using (native)
            {
                if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
                Assert.Equal(0u, WaitForSingleObject(native!, 5000));
            }
        }
        ProbeWithApc(name, expectedOwner: true);
    }

    private void ProbeWithApc(string name, bool expectedOwner)
    {
        using (var warmup = new SingleInstanceGuard(@"Local\CenterStage.Tests." + Guid.NewGuid().ToString("N")))
            Assert.True(warmup.IsOwner);
        var apc = new PendingApc();
        using (apc)
        {
            using var guard = new SingleInstanceGuard(name);
            var callbacksDuringProbe = apc.Calls;
            Assert.Equal(expectedOwner, guard.IsOwner);
            Assert.Equal(0, callbacksDuringProbe); // Acquisition must not pump callbacks before App startup.
            _output.WriteLine($"expected owner={expectedOwner}, IsOwner={guard.IsOwner}, callbacks during probe={callbacksDuringProbe}");
        }
        Assert.Equal(1, apc.Calls); // The callback was genuinely queued, then drained by this fixture.
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeWaitHandle OpenThread(uint access, bool inherit, uint threadId);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle handle, uint milliseconds);
}
