using CenterStage.Core.Monitoring;
using CenterStage.Core.Settings;

namespace CenterStage.Core.Tests;

public sealed class WindowMonitorCandidateTests
{
    private static WindowMonitor Create(WindowTestSource source, WindowTestSignals signals) =>
        new(source, signals, () => new AppSettings(), TimeSpan.FromMilliseconds(10));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedScan_RemembersUserMoveAndAcceptsLaterFreshWindow(bool throws)
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        var clock = new ManualWindowClock();
        using var monitor = new WindowMonitor(source, signals, () => new AppSettings(), TimeSpan.FromMinutes(1), clock);
        var failure = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reserved = new System.Collections.Concurrent.ConcurrentQueue<IntPtr>();
        var moved = WindowTestSource.Window();
        var next = WindowTestSource.Window(handle: 2);
        var fail = 0;
        source.OnCapture = () =>
        {
            if (Interlocked.Exchange(ref fail, 0) != 0)
            {
                if (throws) throw new System.IO.IOException("capture interrupted");
                return new(false, []);
            }
            clock.Advance(350);
            return Volatile.Read(ref source.Current);
        };
        monitor.DetectionStateChanged += () =>
        {
            if (monitor.DetectionError != null) failure.TrySetResult();
            else recovered.TrySetResult();
        };
        monitor.NewWindowsDetected += (_, handles) =>
        {
            foreach (var handle in handles)
                if (monitor.TryReserve(handle) is { } reservation)
                {
                    reserved.Enqueue(handle);
                    monitor.Complete(reservation, true, true);
                    if (handle == next.Identity.Handle) fresh.TrySetResult();
                }
        };
        monitor.StartMonitoring();
        source.Set(moved);
        Volatile.Write(ref fail, 1);
        signals.Emit(new(moved.Identity.Handle, WindowSignalKind.MoveStarted, moved.Identity.ThreadId));
        await failure.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        signals.Emit(new(moved.Identity.Handle, WindowSignalKind.MoveEnded, moved.Identity.ThreadId));
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.Set(moved, next);
        signals.Emit(new(next.Identity.Handle, WindowSignalKind.Created));
        await fresh.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(new[] { next.Identity.Handle }, reserved.ToArray());
    }

    [Fact]
    public async Task MoveSignal_InvalidatesReadyCandidateBeforeTheWorkerProcessesAnotherScan()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try
            {
                var window = Assert.Single(handles);
                signals.Emit(new(window, WindowSignalKind.MoveStarted, 20));
                signals.Emit(new(window, WindowSignalKind.MoveEnded, 20));
                Assert.Null(monitor.TryReserve(window));
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task ActualWorker_RetriesOnlyThreeFailedMoves()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try
            {
                var reservation = Assert.IsType<CenteringReservation>(monitor.TryReserve(Assert.Single(handles)));
                Assert.True(monitor.IsReservationCurrent(reservation));
                monitor.Complete(reservation, false, attempted: true);
                if (++attempts == 3) { monitor.StopMonitoring(); done.TrySetResult(); }
            }
            catch (Exception ex) { monitor.StopMonitoring(); done.TrySetException(ex); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task OldSessionCompletion_CannotCompleteTheSameIdentityInANewSession()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var first = new TaskCompletionSource<CenteringReservation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CenteringReservation? old = null;
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try
            {
                var current = Assert.IsType<CenteringReservation>(monitor.TryReserve(Assert.Single(handles)));
                if (old == null)
                {
                    old = current;
                    monitor.StopMonitoring();
                    first.TrySetResult(current);
                }
                else
                {
                    Assert.NotEqual(old.Value.Session, current.Session);
                    monitor.Complete(old.Value, true, true);
                    Assert.True(monitor.IsReservationCurrent(current));
                    monitor.Complete(current, true, true);
                    monitor.StopMonitoring();
                    second.TrySetResult();
                }
            }
            catch (Exception ex) { first.TrySetException(ex); second.TrySetException(ex); monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await first.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
        monitor.StartMonitoring();
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Destroyed));
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await second.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task FailedInitialScan_RecoversABaseline_WithoutMovingExistingWindows()
    {
        var recoveredRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new WindowTestSource();
        source.Set(WindowTestSource.Window());
        var calls = 0;
        source.OnCapture = () =>
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 1) return new(false, Array.Empty<WindowObservation>());
            if (call == 2)
            {
                recoveredRead.TrySetResult();
                return new(true, new[] { WindowTestSource.Window() });
            }
            return Volatile.Read(ref source.Current);
        };
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try { Assert.Equal(new IntPtr(2), Assert.Single(handles)); done.TrySetResult(); }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        Assert.NotNull(monitor.DetectionError);
        await recoveredRead.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        source.Set(WindowTestSource.Window(), WindowTestSource.Window(2));
        signals.Emit(new(new IntPtr(2), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task ManualIntent_InvalidatesAnAutomaticReservationImmediately()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.NewWindowsDetected += (_, windows) =>
        {
            try
            {
                var reservation = Assert.IsType<CenteringReservation>(monitor.TryReserve(Assert.Single(windows)));
                monitor.SuppressAutomatic(reservation.Identity);
                Assert.False(monitor.IsReservationCurrent(reservation));
                Assert.False(monitor.IsReservationActive(reservation));
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task ConfirmationLifetime_AllowsOurGeometryChange_ButRejectsUserMovement()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.NewWindowsDetected += (_, windows) =>
        {
            try
            {
                var reservation = Assert.IsType<CenteringReservation>(monitor.TryReserve(Assert.Single(windows)));
                source.Set(WindowTestSource.Window(bounds: new System.Drawing.Rectangle(300, 200, 800, 600)));
                Assert.True(monitor.IsReservationActive(reservation));
                signals.Emit(new(reservation.Identity.Handle, WindowSignalKind.MoveStarted, reservation.Identity.ThreadId));
                Assert.False(monitor.IsReservationActive(reservation));
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task SettingsChangeAfterReservation_IsReadByTheFinalGateBeforeAnotherScan()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        var settings = new AppSettings();
        using var monitor = new WindowMonitor(source, signals, settings.Clone, TimeSpan.FromMilliseconds(10));
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try
            {
                var reservation = Assert.IsType<CenteringReservation>(monitor.TryReserve(Assert.Single(handles)));
                settings.PerAppRules.Add(new AppRule { ProcessName = "FIXTURE", IsEnabled = false });
                Assert.False(monitor.IsReservationCurrent(reservation));
                done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
            finally { monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        monitor.WaitForIdle();
    }

    [Fact]
    public async Task EventOverflow_SuppressesAffectedWindows_AndRecoversOnlyFreshCandidates()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals();
        using var monitor = Create(source, signals);
        using var releaseScan = new ManualResetEventSlim();
        var overflowScan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed = 0;
        var callbacks = 0;
        source.OnCapture = () =>
        {
            var snapshot = Volatile.Read(ref source.Current);
            if (Interlocked.CompareExchange(ref armed, 2, 1) == 1)
            {
                overflowScan.TrySetResult();
                if (!releaseScan.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("Overflow scan was not released.");
            }
            return snapshot;
        };
        monitor.NewWindowsDetected += (_, handles) =>
        {
            try
            {
                if (++callbacks == 1)
                {
                    Assert.Equal(new IntPtr(1), Assert.Single(handles));
                    for (var handle = 2; handle < 5002; handle++)
                        signals.Emit(new(new IntPtr(handle), WindowSignalKind.MoveStarted, 20));
                    Assert.Null(monitor.TryReserve(new IntPtr(1)));
                    source.Set(WindowTestSource.Window(), WindowTestSource.Window(6000));
                    Volatile.Write(ref armed, 1);
                }
                else
                {
                    Assert.Equal(new IntPtr(9000), Assert.Single(handles));
                    var reservation = Assert.IsType<CenteringReservation>(monitor.TryReserve(new IntPtr(9000)));
                    Assert.True(monitor.IsReservationCurrent(reservation));
                    monitor.Complete(reservation, true, true);
                    monitor.StopMonitoring();
                    done.TrySetResult();
                }
            }
            catch (Exception ex) { done.TrySetException(ex); monitor.StopMonitoring(); }
        };
        monitor.StartMonitoring();
        source.Set(WindowTestSource.Window());
        signals.Emit(new(new IntPtr(1), WindowSignalKind.Created));
        try
        {
            await overflowScan.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            // The queue's overflow flag has been consumed, but reconciliation is still in progress.
            Assert.Null(monitor.TryReserve(new IntPtr(1)));
            source.Set(WindowTestSource.Window(), WindowTestSource.Window(6000), WindowTestSource.Window(9000));
            signals.Emit(new(new IntPtr(9000), WindowSignalKind.Created));
            releaseScan.Set();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            monitor.WaitForIdle();
            Assert.Equal(2, callbacks);
        }
        finally { releaseScan.Set(); }
    }

    [Fact]
    public void MissingNativeSignals_ReportUnavailability_AndNeverReserveMovement()
    {
        var source = new WindowTestSource();
        using var signals = new WindowTestSignals { FailStart = true };
        using var monitor = Create(source, signals);
        monitor.StartMonitoring();
        Assert.NotNull(monitor.DetectionError);
        source.Set(WindowTestSource.Window());
        Assert.Null(monitor.TryReserve(new IntPtr(1)));
        monitor.StopMonitoring();
        monitor.WaitForIdle();
    }
}
