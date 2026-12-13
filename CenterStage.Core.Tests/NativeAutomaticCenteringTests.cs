using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using static CenterStage.Core.Tests.CoreNativeTestMethods;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class NativeAutomaticCenteringTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeSignalsAndSnapshots_AutomaticallyCenterOnlyTheOwnedFixture_AndDrainOnStop(bool alreadyCentered)
    {
        using var dir = new TempDir();
        using var settings = new SettingsService(dir.File("settings.json"));
        // An ordinary-size fixture can be centered by a separate running desktop utility first.
        // The small-height case is below all built-in automatic thresholds and is opted in only here.
        if (!alreadyCentered)
            settings.UpdateSettings(s => s.PerAppRules.Add(new AppRule
            {
                ProcessName = Path.GetFileName(Environment.ProcessPath!), MinWidth = 50, MinHeight = 30
            }));
        var bounds = new WindowBoundsService();
        var monitors = new MonitorService();
        var exclusions = new ApplicationExclusionService();
        var state = new WindowStateService(new WindowDetectionService(), exclusions, settings, monitors);
        using var centering = new CenteringService(bounds, monitors, state, new NotificationService(), settings,
            statsStore: new StatisticsStore(statsPath: dir.File("statistics.json")));
        using var signals = new NativeWindowLifecycleSignals((uint)Environment.ProcessId, false);
        var native = new NativeWindowSnapshotSource(state, bounds, exclusions, ignoredProcess: 0,
            onlyProcess: (uint)Environment.ProcessId);
        using var monitor = new WindowMonitor(new PhysicalSource(native), signals, settings);
        var completed = new TaskCompletionSource<(IntPtr Window, CenteringOutcome Outcome)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var measured = new PhysicalCentering(centering, (window, outcome) => completed.TrySetResult((window, outcome)));
        using var app = new CenterStageApplication(new StubKeyboardHook(), new StubHotkeyDetector(), measured,
            settings, exclusions, monitor, NullLogger<CenterStageApplication>.Instance);
        Assert.True(app.Start());
        using var fixture = new PumpedWindow(alreadyCentered);
        var (window, outcome) = await completed.Task.WaitAsync(TimeSpan.FromSeconds(8), TestContext.Current.CancellationToken);
        Assert.Equal(fixture.Handle, window);
        Assert.True(outcome.Success, outcome.ToString());
        Assert.Equal(!alreadyCentered, outcome.Attempted);
        app.Stop();
        Assert.False(signals.IsActive);
        Assert.False(monitor.IsMonitoring);
        using (new PhysicalPixels())
        {
            var frame = Assert.IsType<WindowFrameBounds>(bounds.GetWindowFrameBounds(fixture.Handle));
            var workArea = Assert.IsType<MonitorInfo>(monitors.GetMonitorFromWindow(fixture.Handle)).WorkArea;
            var expected = WindowGeometry.CalculateCenter(frame.VisibleBounds.Size, workArea);
            Assert.InRange(Math.Abs(frame.VisibleBounds.X - expected.X), 0, 1);
            Assert.InRange(Math.Abs(frame.VisibleBounds.Y - expected.Y), 0, 1);
        }
        Assert.Equal(alreadyCentered ? 0 : 1, centering.GetStats().SuccessfulCenterings);
        centering.Dispose();
        Assert.Equal(alreadyCentered ? 0 : 1, new StatisticsStore(statsPath: dir.File("statistics.json"))
            .LoadStats().SuccessfulCenterings);
    }

    private sealed class PhysicalSource(IWindowSnapshotSource native) : IWindowSnapshotSource
    {
        public WindowScan Capture() { using var context = new PhysicalPixels(); return native.Capture(); }
        public WindowObservation? Observe(IntPtr window) { using var context = new PhysicalPixels(); return native.Observe(window); }
    }
    internal sealed class PhysicalCentering(ICenteringService native, Action<IntPtr, CenteringOutcome>? observed = null) : ICenteringService
    {
        public CenteringOutcome CenterWindowGuarded(IntPtr window, bool manual, Func<bool> canMove, Func<bool> active)
        {
            using var context = new PhysicalPixels();
            var result = native.CenterWindowGuarded(window, manual, canMove, active);
            observed?.Invoke(window, result);
            return result;
        }
        public bool CenterWindowWhenValid(IntPtr window, Func<bool> canMove)
        { using var context = new PhysicalPixels(); return native.CenterWindowWhenValid(window, canMove); }
        public bool CenterWindow(IntPtr window, bool isManual = false)
        { using var context = new PhysicalPixels(); return native.CenterWindow(window, isManual); }
        public CenteringStatistics GetStats() => native.GetStats();
        public void ResetStats() => native.ResetStats();
        public event EventHandler? StatisticsChanged { add => native.StatisticsChanged += value; remove => native.StatisticsChanged -= value; }
        public void Dispose() { } // The enclosing test owns the wrapped service.
    }

    private sealed class PumpedWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly TaskCompletionSource<IntPtr> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private uint _threadId;
        public IntPtr Handle { get; }
        public PumpedWindow(bool alreadyCentered)
        {
            _thread = new Thread(() => Run(alreadyCentered)) { IsBackground = true };
            _thread.Start();
            Handle = _ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        private void Run(bool alreadyCentered)
        {
            IntPtr window = IntPtr.Zero;
            try
            {
                using var context = new PhysicalPixels();
                _threadId = GetCurrentThreadId();
                PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
                window = CreateWindowExW(0x00040000, "STATIC", "CenterStage automatic fixture", 0x00CF0000,
                    100, 100, 600, alreadyCentered ? 400 : 64, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (window == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                ShowWindow(window, 4); // No activation or user-window manipulation.
                var frame = new WindowBoundsService().GetWindowFrameBounds(window)!.Value;
                var area = new MonitorService().GetMonitorFromWindow(window)!.WorkArea;
                var origin = frame.GetOuterOrigin(WindowGeometry.CalculateCenter(frame.VisibleBounds.Size, area));
                if (alreadyCentered)
                {
                    if (!SetWindowPos(window, IntPtr.Zero, origin.X, origin.Y, 0, 0, 0x15))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                else if (frame.OuterBounds.Location == origin || frame.VisibleBounds.Height >= 80)
                    throw new InvalidOperationException("Fixture must begin off-center and below the desktop utility's default minimum height.");
                _ready.TrySetResult(window);
                while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
                { TranslateMessage(ref message); DispatchMessageW(ref message); }
            }
            catch (Exception ex) { _ready.TrySetException(ex); }
            finally { if (window != IntPtr.Zero) DestroyWindow(window); }
        }
        public void Dispose()
        {
            PostThreadMessageW(_threadId, 0x12, IntPtr.Zero, IntPtr.Zero);
            if (!_thread.Join(TimeSpan.FromSeconds(5))) throw new TimeoutException("The owned fixture did not close.");
        }
    }
}
