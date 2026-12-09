using System.Diagnostics;
using System.Drawing;
using System.IO;
using CenterStage.Core.Services;
using CenterStage.Core.Settings;
using CenterStage.Core.Hooks;
using CenterStage.Core.Hotkeys;
using CenterStage.Core.Monitoring;
using CenterStage.Core.Native;
using Microsoft.Extensions.Logging.Abstractions;

namespace CenterStage.Core.Tests;

[Collection("Native window fixtures")]
public sealed class NativePlacementTests
{
    private static CenteringOutcome Place(PumpedPlacementWindow fixture, Func<bool>? active = null, Func<bool>? guard = null)
    {
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        var frame = Assert.IsType<WindowFrameBounds>(new WindowBoundsService().GetWindowFrameBounds(fixture.Handle));
        return new NativeWindowPlacement(80, 200).Place(fixture.Handle, frame, new Point(333, 222), guard ?? (() => true), active ?? (() => true));
    }

    [Theory]
    [InlineData("responsive", CenteringStatus.Centered)]
    [InlineData("probe", CenteringStatus.Unresponsive)]
    [InlineData("reject", CenteringStatus.TimedOut)]
    [InlineData("move", CenteringStatus.TimedOut)]
    public async Task RealForeignProcess_OnlyConfirmedPlacementSucceeds_AndStallsAreBounded(string mode, CenteringStatus expected)
    {
            using var fixture = await NativeProcessFixture.Start(mode, TestContext.Current.CancellationToken);
            Assert.NotEqual(Environment.ProcessId, fixture.ProcessId);
            var result = await Task.Run(() =>
            {
                using var pixels = new PumpedPlacementWindow.PhysicalPixels();
                var frame = Assert.IsType<WindowFrameBounds>(new WindowBoundsService().GetWindowFrameBounds(fixture.Handle));
                return new NativeWindowPlacement(80, 200).Place(fixture.Handle, frame, new Point(333, 222), () => true, () => true);
            }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task RealDetectorAndManualQueue_CenterTheCapturedForeignFixture_WithConfirmedManualStatistics()
    {
        using var fixture = await NativeProcessFixture.Start("responsive", TestContext.Current.CancellationToken);
        using var settings = new SettingsService(Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json"));
        using var service = new CenteringService(new WindowBoundsService(), new Region(), new Allowed(), new NotificationService(), settings);
        using var hotkeys = new HotkeyDetector();
        using var monitor = new Monitor();
        using var app = new CenterStageApplication(new Keyboard(), hotkeys, new NativeAutomaticCenteringTests.PhysicalCentering(service),
            settings, new ApplicationExclusionService(), monitor, NullLogger<CenterStageApplication>.Instance,
            foreground: () => fixture.Handle, captureManual: window =>
            {
                using var pixels = new PumpedPlacementWindow.PhysicalPixels();
                var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
                return new ManualWindowTarget(new(window, process, thread), NativeMethods.GetOuterBounds(window)!.Value);
            });
        Assert.True(app.Start());
        for (var press = 0; press < 3; press++)
        {
            hotkeys.ProcessKeyEvent(0xA0, new IntPtr(0x0100), IntPtr.Zero);
            hotkeys.ProcessKeyEvent(0xA0, new IntPtr(0x0101), IntPtr.Zero);
        }
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        app.Stop();
        Assert.Equal(1, service.GetStats().SuccessfulCenterings);
        Assert.Equal(1, service.GetStats().ManualCenteredWindows);
        Assert.Equal(0, service.GetStats().AutoCenteredWindows);
    }

    [Fact]
    public async Task RealManualQueue_CentersOwnProcessWindow_AndAutomaticSnapshotStillSuppressesOwnProcess()
    {
        using var fixture = new PumpedPlacementWindow();
        using var settings = new SettingsService(Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json"));
        var bounds = new WindowBoundsService();
        var exclusions = new ApplicationExclusionService();
        var state = new WindowStateService(new WindowDetectionService(), exclusions, settings, new Region(), boundsService: bounds);
        var snapshot = new NativeWindowSnapshotSource(state, bounds, exclusions);
        var observed = snapshot.Observe(fixture.Handle);
        Assert.NotNull(observed);
        Assert.True(observed.SuppressAutomatic);
        Assert.False(observed.Eligible);

        using var service = new CenteringService(bounds, new Region(), new Allowed(), new NotificationService(), settings);
        using var hotkeys = new HotkeyDetector();
        using var monitor = new Monitor();
        using var app = new CenterStageApplication(new Keyboard(), hotkeys, new NativeAutomaticCenteringTests.PhysicalCentering(service),
            settings, exclusions, monitor, NullLogger<CenterStageApplication>.Instance,
            foreground: () => fixture.Handle, captureManual: window =>
            {
                using var pixels = new PumpedPlacementWindow.PhysicalPixels();
                var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
                Assert.Equal((uint)Environment.ProcessId, process);
                return new ManualWindowTarget(new(window, process, thread), NativeMethods.GetOuterBounds(window)!.Value);
            });
        Assert.True(app.Start());
        for (var press = 0; press < 3; press++)
        {
            hotkeys.ProcessKeyEvent(0xA0, new IntPtr(0x0100), IntPtr.Zero);
            hotkeys.ProcessKeyEvent(0xA0, new IntPtr(0x0101), IntPtr.Zero);
        }
        await app.ManualIdle.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        app.Stop();
        Assert.Equal(1, service.GetStats().SuccessfulCenterings);
        Assert.Equal(1, service.GetStats().ManualCenteredWindows);
        Assert.Equal(0, service.GetStats().AutoCenteredWindows);
    }

    [Theory]
    [InlineData(1460, "Windows timed out waiting for the window")]
    [InlineData(5, "Access denied")]
    [InlineData(1400, "Window is no longer available")]
    [InlineData(156, "Windows error 156")]
    public void PlacementFailureMessages_IdentifyTheExactNativeCode(int error, string expected) =>
        Assert.Equal(expected, new CenteringOutcome(CenteringStatus.Failed, true, error).FailureDescription);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnePixelMoveMustActuallyChangeTheOrigin(bool reject)
    {
        using var fixture = new PumpedPlacementWindow();
        if (reject) fixture.RejectMove();
        var result = await Task.Run(() =>
        {
            using var pixels = new PumpedPlacementWindow.PhysicalPixels();
            var frame = new WindowBoundsService().GetWindowFrameBounds(fixture.Handle)!.Value;
            var target = new Point(frame.OuterBounds.Left + 1, frame.OuterBounds.Top);
            return new NativeWindowPlacement().Place(fixture.Handle, frame, target, () => true, () => true);
        }, TestContext.Current.CancellationToken);
        Assert.Equal(!reject, result.Success);
        Assert.True(result.Attempted);
    }

    [Fact]
    public async Task ResponsiveOwner_ConfirmsActualPositionWithoutResizing()
    {
        using var fixture = new PumpedPlacementWindow();
        var result = await Task.Run(() => Place(fixture), TestContext.Current.CancellationToken);
        Assert.True(result.Success);
        Assert.True(result.Attempted);
        using var pixels = new PumpedPlacementWindow.PhysicalPixels();
        var frame = Assert.IsType<WindowFrameBounds>(new WindowBoundsService().GetWindowFrameBounds(fixture.Handle));
        Assert.Equal(new Point(333, 222), frame.OuterBounds.Location);
        Assert.Equal(new Size(500, 400), frame.OuterBounds.Size);
    }

    [Fact]
    public async Task StalledProbe_ReturnsWithoutPostingAMove()
    {
        using var fixture = new PumpedPlacementWindow();
        fixture.BlockProbe();
        var timer = Stopwatch.StartNew();
        var result = await Task.Run(() => Place(fixture), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(CenteringStatus.Unresponsive, result.Status);
        Assert.True(result.Attempted);
        Assert.Equal(0, fixture.MoveMessages);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task AcceptedButRejectedPosition_IsNotSuccessfulCentering()
    {
        using var fixture = new PumpedPlacementWindow();
        fixture.RejectMove();
        var result = await Task.Run(() => Place(fixture), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(CenteringStatus.TimedOut, result.Status);
        Assert.True(result.Attempted);
        Assert.False(result.Success);
        Assert.Equal(1, fixture.MoveMessages);
    }

    [Fact]
    public async Task CancellationDuringConfirmation_ReturnsBeforeStalledOwnerIsReleased()
    {
        using var fixture = new PumpedPlacementWindow();
        fixture.BlockMove();
        var active = 1;
        var work = Task.Run(() => Place(fixture, () => Volatile.Read(ref active) != 0), TestContext.Current.CancellationToken);
        await fixture.MoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Volatile.Write(ref active, 0);
        var result = await work.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(CenteringStatus.Canceled, result.Status);
        Assert.True(result.Attempted);
        // The accepted OS request cannot be revoked; disposal releases only this owned fixture.
    }

    [Fact]
    public async Task FinalGuardRevocation_DoesNotIssueMovementOrConsumeMoveAttempt()
    {
        using var fixture = new PumpedPlacementWindow();
        var checks = 0;
        var result = await Task.Run(() => Place(fixture, guard: () => Interlocked.Increment(ref checks) == 1),
            TestContext.Current.CancellationToken);
        Assert.Equal(CenteringStatus.Canceled, result.Status);
        Assert.False(result.Attempted);
    }

    [Fact]
    public async Task ControllerStop_DrainsConfirmationWithoutWaitingForTheStalledOwner_AndAbandonsTheBatch()
    {
        using var fixture = new PumpedPlacementWindow();
        fixture.BlockMove();
        using var settings = new SettingsService(Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json"));
        using var service = new CenteringService(new WindowBoundsService(), new Region(), new Allowed(),
            new NotificationService(), settings, placement: new NativeWindowPlacement(80, 1000));
        using var monitor = new Monitor();
        using var app = new CenterStageApplication(new Keyboard(), new Hotkeys(), service, settings,
            new ApplicationExclusionService(), monitor, NullLogger<CenterStageApplication>.Instance);
        Assert.True(app.Start());
        var batch = Task.Run(() =>
        {
            using var pixels = new PumpedPlacementWindow.PhysicalPixels();
            monitor.Emit(fixture.Handle, new IntPtr(2));
        }, TestContext.Current.CancellationToken);
        await fixture.MoveEntered.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        await Task.Run(app.Stop, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        await batch.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.False(app.IsRunning);
        Assert.Equal(1, monitor.Reservations);
        Assert.Equal(0, service.GetStats().SuccessfulCenterings);
        Assert.Equal(0, service.GetStats().FailedCenterings);
    }

    [Fact]
    public async Task ServiceCountsConfirmationFailure_AndKeepsSuccessTimestampUnset()
    {
        using var fixture = new PumpedPlacementWindow();
        fixture.RejectMove();
        var path = Path.Combine(Path.GetTempPath(), "CenterStage.Tests", Guid.NewGuid().ToString("N"), "settings.json");
        using var settings = new SettingsService(path);
        using var service = new CenteringService(new WindowBoundsService(), new MonitorService(), new Allowed(),
            new NotificationService(), settings, placement: new NativeWindowPlacement(80, 150));
        var result = await Task.Run(() =>
        {
            using var pixels = new PumpedPlacementWindow.PhysicalPixels();
            return service.CenterWindowGuarded(fixture.Handle, true, () => true, () => true);
        }, TestContext.Current.CancellationToken);
        Assert.Equal(CenteringStatus.TimedOut, result.Status);
        Assert.Equal(1, service.GetStats().FailedCenterings);
        Assert.Equal(0, service.GetStats().SuccessfulCenterings);
        Assert.Equal(default, service.GetStats().LastCenteringTime);
    }

    private sealed class Allowed : IWindowStateService
    {
        public WindowState GetWindowState(IntPtr window) => WindowState.Normal;
        public bool CanCenterWindow(IntPtr window, bool manual = false) => true;
        public bool IsFullscreen(IntPtr window) => false;
    }

    private sealed class Region : IMonitorService
    {
        public MonitorInfo? GetMonitorFromWindow(IntPtr window) => GetPrimaryMonitor();
        public MonitorInfo GetPrimaryMonitor() => new() { Bounds = new Rectangle(0, 0, 1000, 800), WorkArea = new Rectangle(0, 0, 1000, 800) };
        public IEnumerable<MonitorInfo> GetAllMonitors() => new[] { GetPrimaryMonitor() };
    }
    private sealed class Monitor : IWindowMonitor
    {
        public int Reservations;
        public bool IsMonitoring { get; private set; }
        public string? DetectionError => null;
        public event Action? DetectionStateChanged { add { } remove { } }
        public event EventHandler<List<IntPtr>>? NewWindowsDetected;
        public void Emit(params IntPtr[] windows) => NewWindowsDetected?.Invoke(this, windows.ToList());
        public void StartMonitoring() => IsMonitoring = true;
        public void StopMonitoring() => IsMonitoring = false;
        public void WaitForIdle() { }
        public CenteringReservation? TryReserve(IntPtr window)
        {
            Reservations++;
            var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
            return new(1, 1, new(window, process, thread));
        }
        public bool IsReservationCurrent(CenteringReservation reservation) => IsMonitoring;
        public bool IsReservationActive(CenteringReservation reservation) => IsMonitoring;
        public void SuppressAutomatic(WindowIdentity identity) { }
        public void Complete(CenteringReservation reservation, bool success, bool attempted) { }
        public void Dispose() { }
    }
    private sealed class Keyboard : IKeyboardHook
    {
        public bool IsHookInstalled { get; private set; }
        public bool InstallHook() => IsHookInstalled = true;
        public bool UninstallHook() { IsHookInstalled = false; return true; }
        public event Action<int, IntPtr, IntPtr> KeyboardEvent { add { } remove { } }
        public void Dispose() { }
    }
    private sealed class Hotkeys : IHotkeyDetector
    {
        public TimeSpan Timeout => TimeSpan.FromSeconds(1);
        public event Action HotkeyDetected { add { } remove { } }
        public void SetTimeout(TimeSpan timeout) { }
        public void SetHotkey(string key) { }
        public void SetPressCount(int count) { }
        public void ProcessKeyEvent(int key, IntPtr message, IntPtr data) { }
        public void Dispose() { }
    }
}
